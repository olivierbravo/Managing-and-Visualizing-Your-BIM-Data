using System;

namespace LidarScope.Geo
{
    /// <summary>
    /// Conversion WGS84/RGF93 (lat, lon en degrés) vers Lambert-93 (EPSG:2154) et retour.
    /// Formules IGN (notes ALG0001, ALG0002, ALG0003, ALG0004) sur l'ellipsoïde GRS80.
    /// WGS84 et RGF93 diffèrent de moins d'un mètre : on les confond, ce qui suffit ici.
    /// </summary>
    public static class Lambert93
    {
        const double E = 0.0818191910428158;          // excentricité GRS80
        const double N = 0.7256077650532670;          // exposant de projection
        const double C = 11754255.426096;              // constante de projection (m)
        const double Xs = 700000.0;
        const double Ys = 12655612.049876;
        const double Lon0 = 3.0 * Math.PI / 180.0;    // méridien central 3° E

        static double LatIso(double phi)
        {
            double s = E * Math.Sin(phi);
            return Math.Log(Math.Tan(Math.PI / 4 + phi / 2) * Math.Pow((1 - s) / (1 + s), E / 2));
        }

        public static void FromWgs84(double latDeg, double lonDeg, out double x, out double y)
        {
            double phi = latDeg * Math.PI / 180.0;
            double lam = lonDeg * Math.PI / 180.0;
            double r = C * Math.Exp(-N * LatIso(phi));
            double g = N * (lam - Lon0);
            x = Xs + r * Math.Sin(g);
            y = Ys - r * Math.Cos(g);
        }

        public static void ToWgs84(double x, double y, out double latDeg, out double lonDeg)
        {
            double dx = x - Xs, dy = y - Ys;
            double r = Math.Sqrt(dx * dx + dy * dy);
            double gamma = Math.Atan2(dx, -dy);
            double lam = Lon0 + gamma / N;
            double l = -Math.Log(Math.Abs(r / C)) / N;
            double phi = 2 * Math.Atan(Math.Exp(l)) - Math.PI / 2;
            for (int i = 0; i < 20; i++)
            {
                double s = E * Math.Sin(phi);
                double next = 2 * Math.Atan(Math.Pow((1 + s) / (1 - s), E / 2) * Math.Exp(l)) - Math.PI / 2;
                if (Math.Abs(next - phi) < 1e-12) { phi = next; break; }
                phi = next;
            }
            latDeg = phi * 180.0 / Math.PI;
            lonDeg = lam * 180.0 / Math.PI;
        }

        /// <summary>
        /// Convergence des méridiens (degrés) : angle entre le nord géographique et le nord
        /// de la grille Lambert-93. Utile pour passer de l'azimut boussole à l'azimut grille.
        /// </summary>
        public static double MeridianConvergenceDeg(double lonDeg)
        {
            return N * (lonDeg - 3.0);
        }
    }
}
