using System;
using LidarScope.Geo;

namespace LidarScope.Alignment
{
    /// <summary>
    /// Caméra sténopé orientée dans le repère local (x = Est grille, y = Nord grille, z = Haut).
    /// Lacet = azimut grille de l'axe optique (sens horaire), tangage positif vers le haut,
    /// roulis positif = image tournée dans le sens horaire.
    /// Sert aux tests, à la démo et aux plateformes sans AR. Dans Unity, on passe plutôt
    /// par Camera.ScreenPointToRay.
    /// </summary>
    public struct CameraModel
    {
        public int Width, Height;
        public double Fx, Fy, Cx, Cy;
        public double YawDeg, PitchDeg, RollDeg;

        public static CameraModel FromHorizontalFov(int width, int height, double hfovDeg)
        {
            double f = width / 2.0 / Math.Tan(hfovDeg * GeoMath.Rad / 2);
            return new CameraModel { Width = width, Height = height, Fx = f, Fy = f, Cx = width / 2.0, Cy = height / 2.0 };
        }

        /// <summary>Pixel (u vers la droite, v vers le bas) → azimut grille et site, en degrés.</summary>
        public void PixelToAzEl(double u, double v, out double azDeg, out double elDeg)
        {
            double cx = (u - Cx) / Fx;
            double cy = -(v - Cy) / Fy;
            double r = -RollDeg * GeoMath.Rad;
            double x = cx * Math.Cos(r) - cy * Math.Sin(r);
            double y = cx * Math.Sin(r) + cy * Math.Cos(r);

            double p = PitchDeg * GeoMath.Rad;
            // droite = (1,0,0) ; haut = (0,-sin p, cos p) ; avant = (0, cos p, sin p)
            double wx = x;
            double wy = -y * Math.Sin(p) + Math.Cos(p);
            double wz = y * Math.Cos(p) + Math.Sin(p);

            double yaw = YawDeg * GeoMath.Rad;
            double ex = wx * Math.Cos(yaw) + wy * Math.Sin(yaw);
            double ny = -wx * Math.Sin(yaw) + wy * Math.Cos(yaw);

            azDeg = GeoMath.WrapDeg360(Math.Atan2(ex, ny) * GeoMath.Deg);
            elDeg = Math.Atan2(wz, Math.Sqrt(ex * ex + ny * ny)) * GeoMath.Deg;
        }

        /// <summary>Azimut/site → pixel. Renvoie false si le point est derrière la caméra.</summary>
        public bool AzElToPixel(double azDeg, double elDeg, out double u, out double v)
        {
            double az = azDeg * GeoMath.Rad, el = elDeg * GeoMath.Rad;
            double ex = Math.Sin(az) * Math.Cos(el), ny = Math.Cos(az) * Math.Cos(el), wz = Math.Sin(el);

            double yaw = YawDeg * GeoMath.Rad;
            double wx = ex * Math.Cos(yaw) - ny * Math.Sin(yaw);
            double wy = ex * Math.Sin(yaw) + ny * Math.Cos(yaw);

            double p = PitchDeg * GeoMath.Rad;
            double fwd = wy * Math.Cos(p) + wz * Math.Sin(p);
            double up = -wy * Math.Sin(p) + wz * Math.Cos(p);
            u = v = 0;
            if (fwd <= 1e-6) return false;
            double x = wx / fwd, y = up / fwd;

            double r = RollDeg * GeoMath.Rad;
            double cx = x * Math.Cos(r) - y * Math.Sin(r);
            double cy = x * Math.Sin(r) + y * Math.Cos(r);
            u = Cx + cx * Fx;
            v = Cy - cy * Fy;
            return true;
        }
    }
}
