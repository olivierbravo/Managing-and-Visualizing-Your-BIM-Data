// Compilé seulement quand AR Foundation est installé (symbole défini dans LidarScope.Unity.asmdef).
#if LIDARSCOPE_AR
using System;
using System.Threading.Tasks;
using LidarScope.Alignment;
using LidarScope.Horizon;
using Unity.Collections;
using UnityEngine;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

namespace LidarScope.UnityApp
{
    /// <summary>
    /// Étape 2 : la réalité augmentée et le calage du cap sur la ligne d'horizon.
    ///
    /// Le suivi AR (ARCore/ARKit) donne une orientation très stable, mais son lacet de départ
    /// est arbitraire. Le tangage et le roulis, eux, sont calés sur la gravité.
    /// On estime donc UNE grandeur, l'écart entre le lacet AR et le nord grille :
    ///   1. le compas l'initialise (± 10°) ;
    ///   2. deux fois par seconde, on réduit l'image caméra à 320 × 240, on y détecte
    ///      l'horizon, on le cale sur l'horizon calculé (HorizonAligner), et un filtre de
    ///      Kalman (HeadingFilter) fusionne le résultat ;
    ///   3. geoRoot est tourné de −écart : étiquettes et relief tombent à leur place.
    /// Le traitement d'image et le calage tournent hors du thread principal.
    /// </summary>
    public sealed class ArHorizonCalibrator : MonoBehaviour
    {
        public ARCameraManager cameraManager;
        public Camera arCamera;
        public LandscapeSession session;
        public GeoLocationService location;

        public int workWidth = 320, workHeight = 240;
        public float alignEverySeconds = 0.5f;
        [Tooltip("Ne caler que si la caméra regarde à peu près l'horizon (degrés de tangage).")]
        public float maxPitchForAlign = 25f;

        public readonly HeadingFilter Filter = new HeadingFilter();
        public AlignmentResult LastFix { get; private set; }
        public string Status { get; private set; }

        readonly ImageHorizonDetector _detector = new ImageHorizonDetector();
        readonly HorizonAligner _aligner = new HorizonAligner();
        Task<AlignmentResult> _job;
        float _nextAlign;
        byte[] _rgb;

        void OnEnable() { cameraManager.frameReceived += OnFrame; }
        void OnDisable() { cameraManager.frameReceived -= OnFrame; }

        void Update()
        {
            Filter.Predict(Time.deltaTime);
            float arYaw = ArYaw(arCamera.transform);
            if (location.HasFix && location.HeadingAccuracy >= 0)
                Filter.AddCompass(location.TrueHeading, arYaw, location.Longitude);

            if (_job != null && _job.IsCompleted)
            {
                if (_job.Exception == null)
                {
                    LastFix = _job.Result;
                    Filter.AddHorizonFix(LastFix);
                    Status = LastFix.ToString();
                }
                _job = null;
            }

            if (Filter.Initialized)
            {
                // azimut grille = lacet AR + écart → geoRoot tourné de −écart autour de Y
                session.geoRoot.rotation = Quaternion.Euler(0, -(float)Filter.OffsetDeg, 0);
                // geoRoot suit l'observateur : origine au sol sous la caméra
                session.geoRoot.position = arCamera.transform.position - Vector3.up * session.eyeHeight;
            }
        }

        void OnFrame(ARCameraFrameEventArgs args)
        {
            if (_job != null || Time.time < _nextAlign || session.Profile == null || !Filter.Initialized) return;
            var t = arCamera.transform;
            float pitch = Pitch(t);
            if (Mathf.Abs(pitch) > maxPitchForAlign) { Status = "Visez l'horizon pour caler la boussole"; return; }
            if (!cameraManager.TryAcquireLatestCpuImage(out XRCpuImage image)) return;
            _nextAlign = Time.time + alignEverySeconds;

            XRCameraIntrinsics intr;
            bool hasIntr = cameraManager.TryGetIntrinsics(out intr);
            using (image)
            {
                var conv = new XRCpuImage.ConversionParams(image, TextureFormat.RGB24, XRCpuImage.Transformation.None)
                { outputDimensions = new Vector2Int(workWidth, workHeight) };
                int size = image.GetConvertedDataSize(conv);
                if (_rgb == null || _rgb.Length != size) _rgb = new byte[size];
                var buffer = new NativeArray<byte>(size, Allocator.Temp);
                image.Convert(conv, buffer);
                buffer.CopyTo(_rgb);
                buffer.Dispose();

                // Caméra de travail : intrinsèques du capteur mis à l'échelle de l'image réduite
                var cam = new CameraModel { Width = workWidth, Height = workHeight };
                // Les intrinsèques sont exprimées pour intr.resolution (pas forcément la taille de l'image CPU)
                Vector2Int res = hasIntr && intr.resolution.x > 0 ? intr.resolution : new Vector2Int(image.width, image.height);
                float sx = workWidth / (float)res.x, sy = workHeight / (float)res.y;
                if (hasIntr)
                {
                    cam.Fx = intr.focalLength.x * sx; cam.Fy = intr.focalLength.y * sy;
                    cam.Cx = intr.principalPoint.x * sx;
                    cam.Cy = intr.principalPoint.y * sy;
                }
                else
                {
                    var c = CameraModel.FromHorizontalFov(workWidth, workHeight, 62);
                    cam.Fx = c.Fx; cam.Fy = c.Fy; cam.Cx = c.Cx; cam.Cy = c.Cy;
                }
                cam.YawDeg = Filter.GridAzimuthFromArYaw(ArYaw(t));
                cam.PitchDeg = pitch;
                // L'image du capteur est en paysage « natif » : en mode portrait, elle est tournée
                // de 90° par rapport à l'écran. À VÉRIFIER sur appareil (le sens dépend de l'OS).
                cam.RollDeg = Roll(t) + SensorRollOffset();
                // Ordonnée : ARCore fournit l'image avec la ligne 0 en haut, ARKit aussi après conversion.

                var rgb = _rgb; var profile = session.Profile;
                _job = Task.Run(() =>
                {
                    var det = _detector.Detect(rgb, workWidth, workHeight);
                    return _aligner.Align(det, cam, profile);
                });
            }
        }

        static float SensorRollOffset()
        {
            switch (Screen.orientation)
            {
                case ScreenOrientation.Portrait: return -90f;
                case ScreenOrientation.PortraitUpsideDown: return 90f;
                case ScreenOrientation.LandscapeRight: return 180f;
                default: return 0f; // LandscapeLeft = orientation native du capteur
            }
        }

        /// <summary>Lacet (degrés, sens horaire vu du dessus, 0 = +Z du repère AR).</summary>
        public static float ArYaw(Transform t)
        {
            Vector3 f = t.forward;
            return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg;
        }

        static float Pitch(Transform t) { return Mathf.Asin(Mathf.Clamp(t.forward.y, -1, 1)) * Mathf.Rad2Deg; }

        /// <summary>Roulis au sens de CameraModel : positif si le bord droit de l'image penche vers le bas.</summary>
        static float Roll(Transform t) { return Mathf.Atan2(-t.right.y, t.up.y) * Mathf.Rad2Deg; }
    }
}
#endif
