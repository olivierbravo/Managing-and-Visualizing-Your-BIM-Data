using System;
using System.Collections.Generic;
using LidarScope.Labels;
using LidarScope.Terrain;

namespace LidarScope.Synthetic
{
    /// <summary>
    /// Relief de synthèse « façon Jura » : plis orientés SO-NE, quelques sommets, du bruit
    /// fractal, et des micro-reliefs (charbonnières, chemin creux) pour le mode rayons X.
    /// Il sert aux tests, à la démo en ligne de commande et au mode démo de l'appli (sans aucun téléchargement).
    /// </summary>
    public static class SyntheticTerrain
    {
        public const double CenterX = 925000, CenterY = 6595000; // vers Saint-Claude (Lambert-93)
        /// <summary>Point culminant de la synthèse : un belvédère au panorama découpé.</summary>
        public const double SummitX = CenterX - 8780, SummitY = CenterY + 11800;

        public static readonly (string name, double dx, double dy, double h, double sigma)[] Peaks =
        {
            ("Crêt de la Neige", 9000, 6000, 900, 1200),
            ("Mont Fier", -7000, 9000, 650, 900),
            ("Roche Brune", 12000, -8000, 700, 1000),
            ("Le Grand Molard", -11000, -5000, 550, 800),
            ("Pointe Sèche", 3000, 15000, 750, 1100),
        };

        /// <summary>Chaînons lointains (8 à 38 km) : ils donnent un horizon découpé, comme en vrai.</summary>
        static readonly double[,] Massifs = BuildMassifs();

        static double[,] BuildMassifs()
        {
            var rng = new Random(42);
            var m = new double[60, 4];
            for (int i = 0; i < 60; i++)
            {
                double ang = rng.NextDouble() * 2 * Math.PI, r = 8000 + rng.NextDouble() * 30000;
                m[i, 0] = r * Math.Sin(ang); m[i, 1] = r * Math.Cos(ang);
                m[i, 2] = 250 + rng.NextDouble() * 1100;      // hauteur
                m[i, 3] = 500 + rng.NextDouble() * 1500;      // étalement
            }
            return m;
        }

        public static double HeightAt(double x, double y)
        {
            double dx = x - CenterX, dy = y - CenterY;
            // plis : coordonnée perpendiculaire à l'axe N35°E
            double a = 35 * Math.PI / 180;
            double u = dx * Math.Cos(a) - dy * Math.Sin(a);
            double h = 700 + 180 * Math.Sin(2 * Math.PI * u / 5200) + 60 * Math.Sin(2 * Math.PI * u / 1700 + 1.3);
            foreach (var p in Peaks)
            {
                double ex = dx - p.dx, ey = dy - p.dy;
                h += p.h * Math.Exp(-(ex * ex + ey * ey) / (2 * p.sigma * p.sigma));
            }
            for (int i = 0; i < Massifs.GetLength(0); i++)
            {
                double ex = dx - Massifs[i, 0], ey = dy - Massifs[i, 1], sg = Massifs[i, 3];
                double q = (ex * ex + ey * ey) / (2 * sg * sg);
                if (q < 12) h += Massifs[i, 2] * Math.Exp(-q);
            }
            h += 25 * Noise(dx / 900, dy / 900) + 8 * Noise(dx / 230 + 17, dy / 230 - 5);
            return h;
        }

        /// <summary>Grille de synthèse centrée sur (cx, cy).</summary>
        public static HeightGrid Grid(double cx, double cy, double halfSize, double cell)
        {
            int n = (int)Math.Round(2 * halfSize / cell);
            var g = new HeightGrid(cx - halfSize, cy - halfSize, cell, n, n);
            for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
                g[c, r] = (float)HeightAt(g.OriginX + (c + 0.5) * cell, g.OriginY + (r + 0.5) * cell);
            return g;
        }

        /// <summary>
        /// Grille fine (1 m) avec des vestiges : 3 charbonnières (plateformes de 10 m de
        /// diamètre, ourlet de 30 cm), un chemin creux (−60 cm) et un muret (+50 cm).
        /// </summary>
        public static HeightGrid GridWithRemains(double cx, double cy, double halfSize)
        {
            var g = Grid(cx, cy, halfSize, 1.0);
            var kilns = new[] { (-60.0, 40.0), (35.0, -20.0), (70.0, 75.0) };
            for (int r = 0; r < g.Rows; r++)
            for (int c = 0; c < g.Cols; c++)
            {
                double lx = g.OriginX + c + 0.5 - cx, ly = g.OriginY + r + 0.5 - cy;
                double add = 0;
                foreach (var k in kilns)
                {
                    double d = Math.Sqrt((lx - k.Item1) * (lx - k.Item1) + (ly - k.Item2) * (ly - k.Item2));
                    if (d < 5) add += 0.25;                                  // plateforme
                    else if (d < 7) add += 0.3 * Math.Sin((d - 5) / 2 * Math.PI); // ourlet
                }
                double road = Math.Abs(ly - 0.35 * lx - 10);                   // chemin creux
                if (road < 2.5) add -= 0.6 * Math.Cos(road / 2.5 * Math.PI / 2);
                if (Math.Abs(lx + 20) < 0.6 && ly > -80 && ly < 60) add += 0.5;  // muret N-S
                g[c, r] += (float)add;
            }
            return g;
        }

        static readonly string[] MassifNames =
        {
            "Mont d'Or", "Crêt Pela", "Le Reculet", "Mont Rond", "La Dôle", "Le Suchet", "Mont Tendre", "Le Chasseron",
            "Crêt de Chalam", "Le Colomby", "Mont Poupet", "Roche Fauconnière", "Crêt du Merle", "La Faucille",
            "Mont Sâla", "Le Turet", "Crêt des Roches", "Mont Bayard", "Roche Blanche", "Le Grand Taureau",
            "Crêt Monniot", "Mont Chaumont", "Le Mont Noir", "Roche Bernard", "Crêt de la Goutte", "Mont Fourchu",
        };

        /// <summary>Toponymes de synthèse, placés sur les vrais maxima locaux du relief.</summary>
        public static List<PlaceName> Places()
        {
            var list = new List<PlaceName>();
            foreach (var p in Peaks)
                list.Add(Peak(p.name, CenterX + p.dx, CenterY + p.dy, (float)(p.h / 900)));
            for (int i = 0; i < MassifNames.Length; i++)
                list.Add(Peak(MassifNames[i], CenterX + Massifs[i, 0], CenterY + Massifs[i, 1], (float)(Massifs[i, 2] / 1350)));
            list.Add(new PlaceName { Kind = PlaceKind.Village, Name = "Les Bouchoux", X = CenterX - 2500, Y = CenterY + 1800, Importance = 0.3f });
            list.Add(new PlaceName { Kind = PlaceKind.Town, Name = "Saint-Lupicin", X = CenterX + 6000, Y = CenterY - 2000, Importance = 0.6f });
            list.Add(new PlaceName { Kind = PlaceKind.Lake, Name = "Lac de l'Abbaye", X = CenterX - 4000, Y = CenterY - 6000, Importance = 0.5f });
            return list;
        }

        static PlaceName Peak(string name, double x, double y, float importance)
        {
            // Montée de gradient grossière vers le sommet réel
            double bx = x, by = y, bh = HeightAt(x, y);
            for (double step = 400; step >= 25; step /= 2)
            {
                bool moved = true;
                while (moved)
                {
                    moved = false;
                    for (int k = 0; k < 8; k++)
                    {
                        double a = k * Math.PI / 4, nx = bx + step * Math.Cos(a), ny = by + step * Math.Sin(a);
                        double h = HeightAt(nx, ny);
                        if (h > bh) { bh = h; bx = nx; by = ny; moved = true; }
                    }
                }
            }
            return new PlaceName { Kind = PlaceKind.Peak, Name = name, X = bx, Y = by, Z = (float)bh, Importance = importance, Source = "synthèse" };
        }

        // Bruit de valeur lissé, déterministe
        static double Noise(double x, double y)
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            double tx = x - xi, ty = y - yi;
            tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
            double a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
            return (a * (1 - tx) + b * tx) * (1 - ty) + (c * (1 - tx) + d * tx) * ty;
        }

        static double Hash(int x, int y)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263);
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / (double)0xFFFFFF * 2 - 1;
            }
        }
    }
}
