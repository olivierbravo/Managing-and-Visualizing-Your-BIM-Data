using System;
using System.Collections.Generic;
using LidarScope.Geo;
using LidarScope.Horizon;
using LidarScope.Terrain;

namespace LidarScope.Labels
{
    /// <summary>Étiquette visible, prête à afficher.</summary>
    public struct VisibleLabel
    {
        public PlaceName Place;
        public double AzimuthDeg;      // azimut grille
        public double ElevationDeg;    // site apparent (courbure + réfraction comprises)
        public double Distance;        // m
        public float Score;            // priorité d'affichage
    }

    /// <summary>
    /// Décide quels toponymes sont visibles depuis l'observateur et où les placer.
    /// Un toponyme est visible si aucun relief intermédiaire ne dépasse sa ligne de visée.
    /// </summary>
    public sealed class LabelSolver
    {
        public double MaxDistance = 60000;
        public double MinDistance = 30;
        /// <summary>Marge (degrés) : un village juste derrière une crête reste « visible ».</summary>
        public double OcclusionToleranceDeg = 0.05;
        /// <summary>Hauteur visée au-dessus du sol : toits pour un village, 0 pour un sommet.</summary>
        public double VillageTargetHeight = 8;
        public double FirstStep = 5;
        public double StepGrowth = 0.01;

        readonly ITerrainSampler _terrain;

        public LabelSolver(ITerrainSampler terrain) { _terrain = terrain; }

        public List<VisibleLabel> Solve(double eyeX, double eyeY, double eyeZ, IEnumerable<PlaceName> places)
        {
            var result = new List<VisibleLabel>();
            foreach (var p in places)
            {
                double dx = p.X - eyeX, dy = p.Y - eyeY;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                if (dist < MinDistance || dist > MaxDistance) continue;

                double z = float.IsNaN(p.Z) ? _terrain.Height(p.X, p.Y, dist) : p.Z;
                if (double.IsNaN(z)) continue;
                if (p.Kind == PlaceKind.Village || p.Kind == PlaceKind.Town || p.Kind == PlaceKind.Hamlet)
                    z += VillageTargetHeight;

                double target = GeoMath.ElevationAngle(eyeZ, z, dist);
                if (IsOccluded(eyeX, eyeY, eyeZ, dx / dist, dy / dist, dist, target)) continue;

                result.Add(new VisibleLabel
                {
                    Place = p,
                    AzimuthDeg = GeoMath.AzimuthDeg(dx, dy),
                    ElevationDeg = target * GeoMath.Deg,
                    Distance = dist,
                    Score = Score(p, dist)
                });
            }
            result.Sort((a, b) => b.Score.CompareTo(a.Score));
            return result;
        }

        bool IsOccluded(double x, double y, double eyeZ, double ux, double uy, double dist, double target)
        {
            double tol = OcclusionToleranceDeg * GeoMath.Rad;
            double stop = dist * 0.985 - 20; // ne pas se masquer soi-même
            double d = FirstStep;
            while (d < stop)
            {
                float h = _terrain.Height(x + ux * d, y + uy * d, d);
                if (!float.IsNaN(h) && GeoMath.ElevationAngle(eyeZ, h, d) > target + tol) return true;
                d += Math.Max(FirstStep, d * StepGrowth);
            }
            return false;
        }

        static float Score(PlaceName p, double dist)
        {
            float kindWeight;
            switch (p.Kind)
            {
                case PlaceKind.Peak: kindWeight = 1.0f; break;
                case PlaceKind.Town: kindWeight = 0.9f; break;
                case PlaceKind.Lake: kindWeight = 0.8f; break;
                case PlaceKind.Village: kindWeight = 0.7f; break;
                case PlaceKind.Pass: case PlaceKind.Cliff: case PlaceKind.Ridge: kindWeight = 0.6f; break;
                case PlaceKind.Hamlet: kindWeight = 0.4f; break;
                default: kindWeight = 0.3f; break;
            }
            // Le proche prime, mais un grand sommet lointain reste prioritaire sur un hameau.
            float distFactor = (float)(1.0 / (1.0 + dist / 8000.0));
            return kindWeight * (0.5f + p.Importance) * (0.3f + distFactor);
        }
    }

    /// <summary>
    /// Évite les chevauchements à l'écran : on garde les meilleures étiquettes, de façon gloutonne,
    /// avec un écart angulaire minimal entre elles.
    /// </summary>
    public static class LabelDeclutter
    {
        public static List<VisibleLabel> Declutter(List<VisibleLabel> sortedByScore, double minSeparationDeg, int maxLabels)
        {
            var kept = new List<VisibleLabel>();
            foreach (var l in sortedByScore)
            {
                bool clash = false;
                foreach (var k in kept)
                {
                    if (Math.Abs(GeoMath.WrapDeg180(l.AzimuthDeg - k.AzimuthDeg)) < minSeparationDeg) { clash = true; break; }
                }
                if (clash) continue;
                kept.Add(l);
                if (kept.Count >= maxLabels) break;
            }
            return kept;
        }
    }
}
