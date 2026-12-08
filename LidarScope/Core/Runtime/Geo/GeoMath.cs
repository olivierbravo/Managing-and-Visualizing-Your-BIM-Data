using System;

namespace LidarScope.Geo
{
    /// <summary>Angles de visée sur une Terre ronde avec réfraction atmosphérique.</summary>
    public static class GeoMath
    {
        public const double EarthRadius = 6371000.0;
        /// <summary>Coefficient de réfraction standard (géodésie : 0,13).</summary>
        public const double RefractionK = 0.13;

        public const double Deg = 180.0 / Math.PI;
        public const double Rad = Math.PI / 180.0;

        /// <summary>Abaissement apparent d'un point situé à <paramref name="distance"/> m (courbure − réfraction).</summary>
        public static double CurvatureDrop(double distance)
        {
            return distance * distance / (2.0 * EarthRadius) * (1.0 - RefractionK);
        }

        /// <summary>Angle de site (radians) d'un point d'altitude <paramref name="targetZ"/> vu depuis <paramref name="eyeZ"/>.</summary>
        public static double ElevationAngle(double eyeZ, double targetZ, double distance)
        {
            if (distance < 1e-6) return targetZ >= eyeZ ? Math.PI / 2 : -Math.PI / 2;
            return Math.Atan2(targetZ - CurvatureDrop(distance) - eyeZ, distance);
        }

        /// <summary>Azimut grille (degrés, 0 = nord de la grille, sens horaire) de (dx, dy).</summary>
        public static double AzimuthDeg(double dx, double dy)
        {
            double a = Math.Atan2(dx, dy) * Deg;
            return a < 0 ? a + 360.0 : a;
        }

        /// <summary>Ramène un angle en degrés dans ]-180, 180].</summary>
        public static double WrapDeg180(double a)
        {
            a %= 360.0;
            if (a > 180.0) a -= 360.0;
            if (a <= -180.0) a += 360.0;
            return a;
        }

        public static double WrapDeg360(double a)
        {
            a %= 360.0;
            return a < 0 ? a + 360.0 : a;
        }
    }
}
