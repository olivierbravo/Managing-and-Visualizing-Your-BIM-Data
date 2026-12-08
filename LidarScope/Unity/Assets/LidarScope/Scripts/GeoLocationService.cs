using System.Collections;
using LidarScope.Geo;
using UnityEngine;

namespace LidarScope.UnityApp
{
    /// <summary>
    /// GNSS + boussole du téléphone, convertis en Lambert-93.
    /// Dans l'éditeur, la position simulée (Inspector) remplace le GPS.
    /// </summary>
    public sealed class GeoLocationService : MonoBehaviour
    {
        [Header("Simulation (éditeur ou appareil sans GPS)")]
        public bool simulate;
        public bool simulateInEditor = true;
        public double simLatitude = 46.3631;   // Crêt de la Neige (Jura)
        public double simLongitude = 5.9381;
        public float simHeadingDeg = 140f;

        public bool HasFix { get; private set; }
        public double Latitude { get; private set; }
        public double Longitude { get; private set; }
        public double X { get; private set; }          // Lambert-93
        public double Y { get; private set; }
        public float HorizontalAccuracy { get; private set; }
        /// <summary>Cap vrai (déclinaison corrigée par l'OS), en degrés.</summary>
        public float TrueHeading { get; private set; }
        public float HeadingAccuracy { get; private set; }
        public double LastFixTime { get; private set; }

        IEnumerator Start()
        {
            if (Application.isEditor && simulateInEditor) simulate = true;
            if (simulate) { ApplySimulation(); yield break; }
#if UNITY_ANDROID
            if (!UnityEngine.Android.Permission.HasUserAuthorizedPermission(UnityEngine.Android.Permission.FineLocation))
                UnityEngine.Android.Permission.RequestUserPermission(UnityEngine.Android.Permission.FineLocation);
#endif
            Input.compass.enabled = true;
            if (!Input.location.isEnabledByUser) { Debug.LogWarning("Localisation désactivée : simulation."); ApplySimulation(); yield break; }
            Input.location.Start(1f, 1f);
            float timeout = 20f;
            while (Input.location.status == LocationServiceStatus.Initializing && timeout > 0) { timeout -= Time.deltaTime; yield return null; }
            if (Input.location.status != LocationServiceStatus.Running) { Debug.LogWarning("GPS indisponible : simulation."); ApplySimulation(); }
        }

        void ApplySimulation()
        {
            simulate = true;
            SetPosition(simLatitude, simLongitude, 3f);
            TrueHeading = simHeadingDeg;
            HeadingAccuracy = 10f;
        }

        void Update()
        {
            if (simulate) { TrueHeading = simHeadingDeg; return; }
            if (Input.location.status != LocationServiceStatus.Running) return;
            var d = Input.location.lastData;
            if (d.timestamp != LastFixTime) { SetPosition(d.latitude, d.longitude, d.horizontalAccuracy); LastFixTime = d.timestamp; }
            TrueHeading = Input.compass.trueHeading;
            HeadingAccuracy = Input.compass.headingAccuracy;
        }

        void SetPosition(double lat, double lon, float accuracy)
        {
            Latitude = lat; Longitude = lon; HorizontalAccuracy = accuracy;
            double x, y;
            Lambert93.FromWgs84(lat, lon, out x, out y);
            X = x; Y = y;
            HasFix = true;
        }
    }
}
