using UnityEngine;

namespace LidarScope.UnityApp
{
    /// <summary>
    /// Étape 1 : caméra virtuelle placée à l'œil de l'observateur, orientée au doigt
    /// (glisser = tourner, pincer = zoomer) ou, en option, par le gyroscope et la boussole.
    /// geoRoot reste fixe (nord grille = +Z).
    /// </summary>
    public sealed class PanoramaView : MonoBehaviour
    {
        public LandscapeSession session;
        public Camera cam;
        public bool useDeviceOrientation;
        public GeoLocationService location;
        public float minFov = 8, maxFov = 75;
        [Tooltip("Cap de départ (degrés, 0 = nord).")]
        public float startYaw = 120;

        float _yaw, _pitch;

        void Start()
        {
            cam.farClipPlane = session.maxDistance * 1.2f;
            cam.nearClipPlane = 1f;
            _yaw = startYaw;
            if (useDeviceOrientation) Input.gyro.enabled = true;
            session.geoRoot.position = Vector3.zero;
            session.geoRoot.rotation = Quaternion.identity;
        }

        void Update()
        {
            cam.transform.position = session.geoRoot.position + Vector3.up * session.eyeHeight;
            if (useDeviceOrientation && location != null)
            {
                // Boussole pour le cap (cap grille = cap vrai − convergence), gyro pour le tangage
                Quaternion g = Input.gyro.attitude; // repère droitier du capteur → repère Unity
                Quaternion att = Quaternion.Euler(90, 0, 0) * new Quaternion(g.x, g.y, -g.z, -g.w);
                Vector3 fwd = att * Vector3.forward;
                float pitch = Mathf.Asin(Mathf.Clamp(fwd.y, -1, 1)) * Mathf.Rad2Deg;
                float heading = location.TrueHeading - (float)Geo.Lambert93.MeridianConvergenceDeg(location.Longitude);
                cam.transform.rotation = Quaternion.Euler(-pitch, heading, 0);
                return;
            }
            if (Input.touchCount == 1 && Input.GetTouch(0).phase == TouchPhase.Moved)
            {
                var d = Input.GetTouch(0).deltaPosition;
                float k = cam.fieldOfView / Screen.height;
                _yaw -= d.x * k; _pitch = Mathf.Clamp(_pitch - d.y * k, -60, 60);
            }
            else if (Input.touchCount == 2)
            {
                Touch a = Input.GetTouch(0), b = Input.GetTouch(1);
                float prev = ((a.position - a.deltaPosition) - (b.position - b.deltaPosition)).magnitude;
                float now = (a.position - b.position).magnitude;
                cam.fieldOfView = Mathf.Clamp(cam.fieldOfView * prev / Mathf.Max(1, now), minFov, maxFov);
            }
            else if (Input.GetMouseButton(0))
            {
                _yaw += Input.GetAxis("Mouse X") * 2; _pitch = Mathf.Clamp(_pitch - Input.GetAxis("Mouse Y") * 2, -60, 60);
            }
            cam.fieldOfView = Mathf.Clamp(cam.fieldOfView - Input.mouseScrollDelta.y * 2, minFov, maxFov);
            cam.transform.rotation = Quaternion.Euler(-_pitch, _yaw, 0); // Euler x > 0 = regarder vers le bas
        }
    }
}
