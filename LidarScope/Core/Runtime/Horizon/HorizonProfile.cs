using System;

namespace LidarScope.Horizon
{
    /// <summary>
    /// Horizon calculé depuis un point de vue : pour chaque azimut grille (pas régulier),
    /// le plus grand angle de site (degrés) atteint par le relief, et sa distance.
    /// </summary>
    public sealed class HorizonProfile
    {
        public readonly double StepDeg;
        public readonly float[] ElevationDeg;
        public readonly float[] Distance;

        public HorizonProfile(int count)
        {
            if (count < 4) throw new ArgumentException("Il faut au moins 4 azimuts");
            StepDeg = 360.0 / count;
            ElevationDeg = new float[count];
            Distance = new float[count];
        }

        public int Count { get { return ElevationDeg.Length; } }

        public double AzimuthOf(int i) { return i * StepDeg; }

        /// <summary>Site de l'horizon à un azimut quelconque (interpolation linéaire circulaire).</summary>
        public double ElevationAt(double azimuthDeg)
        {
            double f = Geo.GeoMath.WrapDeg360(azimuthDeg) / StepDeg;
            int i0 = (int)Math.Floor(f) % Count;
            int i1 = (i0 + 1) % Count;
            double t = f - Math.Floor(f);
            return ElevationDeg[i0] * (1 - t) + ElevationDeg[i1] * t;
        }

        /// <summary>Distance (m) du relief qui forme l'horizon à cet azimut (azimut le plus proche).</summary>
        public double DistanceAt(double azimuthDeg)
        {
            int i = (int)Math.Round(Geo.GeoMath.WrapDeg360(azimuthDeg) / StepDeg) % Count;
            return Distance[i];
        }

        /// <summary>
        /// Indique si l'horizon a assez de « texture » autour d'un cap pour fixer le lacet.
        /// Un horizon plat (mer, plaine) ne permet aucun calage.
        /// </summary>
        public double RoughnessAround(double centerAzDeg, double halfWidthDeg)
        {
            int n = Math.Max(2, (int)(2 * halfWidthDeg / StepDeg));
            double prev = double.NaN, grad = 0;
            for (int k = 0; k <= n; k++)
            {
                double e = ElevationAt(centerAzDeg - halfWidthDeg + k * 2 * halfWidthDeg / n);
                if (!double.IsNaN(prev)) grad += Math.Abs(e - prev);
                prev = e;
            }
            return grad; // variation totale en degrés sur la fenêtre
        }
    }
}
