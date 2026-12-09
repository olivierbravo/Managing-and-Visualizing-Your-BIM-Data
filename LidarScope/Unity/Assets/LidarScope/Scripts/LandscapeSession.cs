using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using LidarScope.Horizon;
using LidarScope.Labels;
using LidarScope.Synthetic;
using LidarScope.Terrain;
using UnityEngine;

namespace LidarScope.UnityApp
{
    /// <summary>
    /// Chef d'orchestre : position → chargement de la zone → horizon et étiquettes, calculés
    /// en tâche de fond, et recalculés quand on s'est déplacé.
    /// Le repère « géo » de la scène est le Transform <see cref="geoRoot"/> :
    /// x local = Est grille, z local = Nord grille, y = Haut. L'origine est le sol sous
    /// l'observateur au moment du dernier calcul. Le calage du cap ne fait que tourner ce
    /// Transform autour de Y.
    /// </summary>
    public sealed class LandscapeSession : MonoBehaviour
    {
        public GeoLocationService location;
        public ZoneRepository zones;
        public Transform geoRoot;

        [Header("Calcul")]
        public int azimuthCount = 3600;           // 0,1°
        public float maxDistance = 60000;
        public float recomputeAfterMeters = 40;
        public float eyeHeight = 1.6f;
        public int maxLabels = 25;
        public float labelSeparationDeg = 2.5f;

        [Header("Démo sans données")]
        [Tooltip("Sans zone téléchargée, affiche un relief de synthèse « façon Jura » vu depuis son point culminant.")]
        public bool demoIfNoZone = true;
        public bool DemoMode { get; private set; }

        public MultiResolutionTerrain Terrain { get; private set; }
        public HorizonProfile Profile { get; private set; }
        public List<VisibleLabel> Labels { get; private set; }
        public string ZoneId { get; private set; }
        public double OriginX { get; private set; }
        public double OriginY { get; private set; }
        public double GroundZ { get; private set; }
        public double EyeZ { get { return GroundZ + eyeHeight; } }
        public bool Busy { get; private set; }

        /// <summary>Déclenché sur le thread principal quand horizon et étiquettes sont à jour.</summary>
        public event Action Updated;

        List<PlaceName> _places = new List<PlaceName>();
        Task<Result> _job;

        struct Result
        {
            public HorizonProfile profile; public List<VisibleLabel> labels; public double x, y, ground;
            public MultiResolutionTerrain demoTerrain; public List<PlaceName> demoPlaces; // mode démo seulement
        }

        void Awake() { Terrain = new MultiResolutionTerrain(); Labels = new List<VisibleLabel>(); }

        void Update()
        {
            if (_job != null && _job.IsCompleted)
            {
                if (_job.Exception != null) Debug.LogException(_job.Exception);
                else Apply(_job.Result);
                _job = null; Busy = false;
            }
            if (Busy || DemoMode) return;
            if (!location.HasFix)
            {
                if (demoIfNoZone && Time.realtimeSinceStartup > 3f) StartDemo();
                return;
            }

            string zid = ZoneRepository.ZoneIdFor(location.X, location.Y);
            if (zid != ZoneId)
            {
                if (!zones.IsInstalled(zid))
                {
                    if (demoIfNoZone) StartDemo(); // sinon l'UI proposera le téléchargement
                    return;
                }
                _places = zones.LoadZone(zid, Terrain);
                ZoneId = zid;
                OriginX = double.NaN;
            }
            double dx = location.X - OriginX, dy = location.Y - OriginY;
            if (!double.IsNaN(OriginX) && dx * dx + dy * dy < recomputeAfterMeters * recomputeAfterMeters) return;

            zones.StreamNearTiles(ZoneId, Terrain, location.X, location.Y);
            StartCompute(location.X, location.Y);
        }

        /// <summary>
        /// Mode démo : le relief de synthèse est fabriqué en tâche de fond (quelques secondes),
        /// puis l'horizon et les étiquettes sont calculés depuis le point culminant.
        /// </summary>
        public void StartDemo()
        {
            Busy = true; DemoMode = true; ZoneId = "demo";
            int n = azimuthCount; float maxD = Mathf.Min(maxDistance, 48000), eye = eyeHeight, sep = labelSeparationDeg; int maxL = maxLabels;
            Debug.Log("LidarScope : pas de zone téléchargée, mode démo sur relief de synthèse.");
            _job = Task.Run(() =>
            {
                double x = SyntheticTerrain.SummitX, y = SyntheticTerrain.SummitY;
                var t = new MultiResolutionTerrain();
                t.Add(1, SyntheticTerrain.Grid(x, y, 3000, 10));
                t.Add(2, SyntheticTerrain.Grid(SyntheticTerrain.CenterX, SyntheticTerrain.CenterY, 50000, 100));
                var places = SyntheticTerrain.Places();
                float g = t.Height(x, y, 0);
                double ground = float.IsNaN(g) ? 0 : g;
                var profile = new HorizonComputer(t) { MaxDistance = maxD, EyeHeight = eye }.Compute(x, y, n, true, ground + eye);
                var labels = LabelDeclutter.Declutter(new LabelSolver(t) { MaxDistance = maxD }.Solve(x, y, ground + eye, places), sep, maxL);
                return new Result { profile = profile, labels = labels, x = x, y = y, ground = ground, demoTerrain = t, demoPlaces = places };
            });
        }

        public void StartCompute(double x, double y)
        {
            Busy = true;
            var terrain = Terrain.CloneForThread();
            var places = _places;
            int n = azimuthCount; float maxD = maxDistance, eye = eyeHeight, sep = labelSeparationDeg; int maxL = maxLabels;
            OriginX = x; OriginY = y; // évite de relancer en boucle pendant le calcul
            _job = Task.Run(() =>
            {
                var hc = new HorizonComputer(terrain) { MaxDistance = maxD, EyeHeight = eye };
                float g = terrain.Height(x, y, 0);
                double ground = float.IsNaN(g) ? 0 : g;
                var profile = hc.Compute(x, y, n, true, ground + eye);
                var solver = new LabelSolver(terrain) { MaxDistance = maxD };
                var labels = LabelDeclutter.Declutter(solver.Solve(x, y, ground + eye, places), sep, maxL);
                return new Result { profile = profile, labels = labels, x = x, y = y, ground = ground };
            });
        }

        void Apply(Result r)
        {
            if (r.demoTerrain != null) { Terrain = r.demoTerrain; _places = r.demoPlaces; }
            Profile = r.profile; Labels = r.labels; OriginX = r.x; OriginY = r.y; GroundZ = r.ground;
            if (Updated != null) Updated();
        }

        // ---- Conversions repère géo ↔ scène -------------------------------------------------

        /// <summary>Point Lambert-93 (x, y, z) → position locale dans geoRoot (sans courbure).</summary>
        public Vector3 GeoToLocal(double x, double y, double z)
        {
            return new Vector3((float)(x - OriginX), (float)(z - GroundZ), (float)(y - OriginY));
        }

        /// <summary>Direction locale (geoRoot) d'un azimut grille et d'un site en degrés.</summary>
        public static Vector3 DirectionLocal(double azimuthDeg, double elevationDeg)
        {
            float az = (float)(azimuthDeg * Mathf.Deg2Rad), el = (float)(elevationDeg * Mathf.Deg2Rad);
            return new Vector3(Mathf.Sin(az) * Mathf.Cos(el), Mathf.Sin(el), Mathf.Cos(az) * Mathf.Cos(el));
        }
    }
}
