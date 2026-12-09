using System;

namespace LidarScope.Terrain
{
    /// <summary>
    /// Grille régulière en Lambert-93. La ligne 0 est au sud (y croissant vers le nord) et
    /// la colonne 0 à l'ouest. Chaque valeur correspond au CENTRE de sa cellule.
    /// </summary>
    public sealed class HeightGrid
    {
        public readonly double OriginX;   // coin sud-ouest de la cellule (0,0)
        public readonly double OriginY;
        public readonly double CellSize;
        public readonly int Cols;
        public readonly int Rows;
        public readonly float[] Values;   // NaN = pas de donnée

        public HeightGrid(double originX, double originY, double cellSize, int cols, int rows, float[] values = null)
        {
            if (cols <= 0 || rows <= 0) throw new ArgumentException("Grille vide");
            OriginX = originX; OriginY = originY; CellSize = cellSize; Cols = cols; Rows = rows;
            Values = values ?? new float[cols * rows];
            if (Values.Length != cols * rows) throw new ArgumentException("Taille de tableau incohérente");
        }

        public double MaxX { get { return OriginX + Cols * CellSize; } }
        public double MaxY { get { return OriginY + Rows * CellSize; } }

        public float this[int col, int row]
        {
            get { return Values[row * Cols + col]; }
            set { Values[row * Cols + col] = value; }
        }

        public bool Contains(double x, double y)
        {
            return x >= OriginX && y >= OriginY && x < MaxX && y < MaxY;
        }

        /// <summary>Interpolation bilinéaire. Renvoie NaN hors grille ou sans donnée.</summary>
        public float Sample(double x, double y)
        {
            double fx = (x - OriginX) / CellSize - 0.5;
            double fy = (y - OriginY) / CellSize - 0.5;
            if (fx < -0.5 || fy < -0.5 || fx > Cols - 0.5 || fy > Rows - 0.5) return float.NaN;
            int c0 = (int)Math.Floor(fx), r0 = (int)Math.Floor(fy);
            double tx = fx - c0, ty = fy - r0;
            int c1 = Math.Min(c0 + 1, Cols - 1), r1 = Math.Min(r0 + 1, Rows - 1);
            c0 = Math.Max(c0, 0); r0 = Math.Max(r0, 0);
            float v00 = this[c0, r0], v10 = this[c1, r0], v01 = this[c0, r1], v11 = this[c1, r1];
            double v = (v00 * (1 - tx) + v10 * tx) * (1 - ty) + (v01 * (1 - tx) + v11 * tx) * ty;
            return (float)v; // NaN se propage tout seul
        }

        public void MinMax(out float min, out float max)
        {
            min = float.PositiveInfinity; max = float.NegativeInfinity;
            foreach (var v in Values)
            {
                if (float.IsNaN(v)) continue;
                if (v < min) min = v;
                if (v > max) max = v;
            }
        }
    }
}
