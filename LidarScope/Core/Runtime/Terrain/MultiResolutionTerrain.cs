using System;
using System.Collections.Generic;

namespace LidarScope.Terrain
{
    /// <summary>
    /// Terrain à résolution variable :
    ///   niveau 0 = LiDAR HD 1 m (dalles de 1 km), pour le proche (≤ NearRange) ;
    ///   niveau 1 = RGE ALTI 5 m (zone de 10 × 10 km et ses marges) ;
    ///   niveau 2 = RGE ALTI 25 m (région), pour le lointain.
    /// On prend la grille la plus fine adaptée à la distance, puis on descend en résolution
    /// tant qu'il n'y a pas de donnée.
    /// Pas de sécurité multi-thread : utiliser CloneForThread() pour chaque thread de calcul.
    /// </summary>
    public sealed class MultiResolutionTerrain : ITerrainSampler
    {
        public double NearRange = 1500;   // au-delà, le 1 m n'apporte rien à l'horizon
        public double MidRange = 12000;

        readonly List<HeightGrid>[] _levels = { new List<HeightGrid>(), new List<HeightGrid>(), new List<HeightGrid>() };
        // Cache de la dernière grille trouvée par niveau : les rayons sont très cohérents.
        readonly HeightGrid[] _last = new HeightGrid[3];

        public void Add(int level, HeightGrid grid)
        {
            if (level < 0 || level > 2) throw new ArgumentOutOfRangeException("level");
            _levels[level].Add(grid);
        }

        public int Count(int level) { return _levels[level].Count; }

        /// <summary>Retire les grilles d'un niveau (chargement en continu des dalles 1 m autour de soi).</summary>
        public void Clear(int level)
        {
            _levels[level].Clear();
            _last[level] = null;
        }

        public bool Remove(int level, HeightGrid grid)
        {
            if (_last[level] == grid) _last[level] = null;
            return _levels[level].Remove(grid);
        }

        /// <summary>
        /// Copie superficielle qui partage les grilles mais possède son propre cache : une par
        /// thread de calcul (le cache n'est pas protégé contre les accès concurrents).
        /// </summary>
        public MultiResolutionTerrain CloneForThread()
        {
            var t = new MultiResolutionTerrain { NearRange = NearRange, MidRange = MidRange };
            for (int l = 0; l < 3; l++) t._levels[l].AddRange(_levels[l]);
            return t;
        }

        public float Height(double x, double y, double distanceFromViewer)
        {
            int start = distanceFromViewer <= NearRange ? 0 : distanceFromViewer <= MidRange ? 1 : 2;
            for (int level = start; level < 3; level++)
            {
                float h = SampleLevel(level, x, y);
                if (!float.IsNaN(h)) return h;
            }
            // Le lointain peut aussi tomber dans une grille fine si c'est tout ce qu'on a.
            for (int level = start - 1; level >= 0; level--)
            {
                float h = SampleLevel(level, x, y);
                if (!float.IsNaN(h)) return h;
            }
            return float.NaN;
        }

        float SampleLevel(int level, double x, double y)
        {
            var last = _last[level];
            if (last != null && last.Contains(x, y))
            {
                float h = last.Sample(x, y);
                if (!float.IsNaN(h)) return h;
            }
            var list = _levels[level];
            for (int i = 0; i < list.Count; i++)
            {
                var g = list[i];
                if (g == last || !g.Contains(x, y)) continue;
                float h = g.Sample(x, y);
                if (float.IsNaN(h)) continue;
                _last[level] = g;
                return h;
            }
            return float.NaN;
        }
    }
}
