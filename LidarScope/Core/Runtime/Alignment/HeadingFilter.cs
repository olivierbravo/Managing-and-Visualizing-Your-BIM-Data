using System;
using LidarScope.Geo;

namespace LidarScope.Alignment
{
    /// <summary>
    /// Estime UNE seule grandeur : l'écart de lacet entre le repère du suivi AR
    /// (ARCore/ARKit, très stable à court terme mais d'orientation arbitraire) et le nord
    /// de la grille Lambert-93.
    ///     azimut grille d'une direction = lacet AR de cette direction + Offset
    /// Filtre de Kalman scalaire, sur une grandeur circulaire :
    ///  - compas : mesure bruitée (σ ≈ 8°), toujours disponible ;
    ///  - calage sur l'horizon : mesure précise (σ ≈ 0,1 à 0,3°) quand elle est fiable ;
    ///  - bruit de processus : lente dérive du suivi AR.
    /// </summary>
    public sealed class HeadingFilter
    {
        public double CompassSigmaDeg = 8;
        public double HorizonSigmaDeg = 0.2;
        public double DriftDegPerSqrtSec = 0.05;
        /// <summary>Au-delà de cet écart (en sigmas), une mesure de compas est ignorée (aimant, voiture…).</summary>
        public double CompassGateSigma = 4;
        /// <summary>
        /// L'erreur du compas est surtout un BIAIS (5 à 10°, selon le téléphone et le lieu) : la
        /// moyenner sur des milliers de mesures ne la fait pas disparaître. On ignore donc le
        /// compas dès que l'incertitude est passée sous ce seuil. Il ne peut plus « tirer »
        /// l'estimation qu'après une longue dérive sans calage sur l'horizon.
        /// </summary>
        public double CompassFloorSigmaDeg = 3;

        public double OffsetDeg { get; private set; }
        public double VarianceDeg2 { get; private set; }
        public bool Initialized { get; private set; }
        public int HorizonFixes { get; private set; }

        public double SigmaDeg { get { return Math.Sqrt(VarianceDeg2); } }

        public void Predict(double dtSeconds)
        {
            if (!Initialized) return;
            VarianceDeg2 += DriftDegPerSqrtSec * DriftDegPerSqrtSec * Math.Max(0, dtSeconds);
        }

        /// <param name="compassTrueHeadingDeg">Cap vrai du téléphone (Unity : Input.compass.trueHeading).</param>
        /// <param name="arYawDeg">Lacet de la caméra dans le repère AR, même sens (horaire).</param>
        /// <param name="lonDeg">Longitude, pour la convergence des méridiens.</param>
        public void AddCompass(double compassTrueHeadingDeg, double arYawDeg, double lonDeg)
        {
            if (Initialized && VarianceDeg2 < CompassFloorSigmaDeg * CompassFloorSigmaDeg) return;
            double gridHeading = compassTrueHeadingDeg - Lambert93.MeridianConvergenceDeg(lonDeg);
            Update(gridHeading - arYawDeg, CompassSigmaDeg, true);
        }

        /// <summary>Applique un calage sur l'horizon calculé avec l'Offset courant.</summary>
        public void AddHorizonFix(AlignmentResult fix)
        {
            if (!fix.IsReliable || !Initialized) return;
            double sigma = HorizonSigmaDeg * (1.0 + 2.0 * (1.0 - fix.InlierRatio));
            Update(OffsetDeg + fix.YawOffsetDeg, sigma, false);
            HorizonFixes++;
        }

        void Update(double measuredOffsetDeg, double sigmaDeg, bool gate)
        {
            double r = sigmaDeg * sigmaDeg;
            if (!Initialized)
            {
                OffsetDeg = GeoMath.WrapDeg360(measuredOffsetDeg);
                VarianceDeg2 = r;
                Initialized = true;
                return;
            }
            double innov = GeoMath.WrapDeg180(measuredOffsetDeg - OffsetDeg);
            if (gate && Math.Abs(innov) > CompassGateSigma * Math.Sqrt(VarianceDeg2 + r)) return;
            double k = VarianceDeg2 / (VarianceDeg2 + r);
            OffsetDeg = GeoMath.WrapDeg360(OffsetDeg + k * innov);
            VarianceDeg2 = (1 - k) * VarianceDeg2;
        }

        public double GridAzimuthFromArYaw(double arYawDeg) { return GeoMath.WrapDeg360(arYawDeg + OffsetDeg); }
    }
}
