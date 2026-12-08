using System;
using LidarScope.Terrain;

namespace LidarScope.XRay
{
    /// <summary>
    /// Mode « rayons X » : rendus du sol nu (MNT LiDAR) qui font ressortir les micro-reliefs
    /// cachés par la forêt (chemins creux, murets, charbonnières, dolines, talus, fossés).
    /// Toutes les sorties sont des images 8 bits de la taille de la grille, ligne 0 = sud.
    /// </summary>
    public static class ReliefVisualizer
    {
        /// <summary>Ombrage classique (lumière azimut/hauteur, en degrés).</summary>
        public static byte[] Hillshade(HeightGrid g, double sunAzDeg = 315, double sunAltDeg = 35, double zFactor = 1.0)
        {
            var output = new byte[g.Cols * g.Rows];
            double az = sunAzDeg * Math.PI / 180, alt = sunAltDeg * Math.PI / 180;
            // Direction du soleil dans le repère (x Est, y Nord, z Haut)
            double lx = Math.Sin(az) * Math.Cos(alt), ly = Math.Cos(az) * Math.Cos(alt), lz = Math.Sin(alt);
            for (int r = 0; r < g.Rows; r++)
            for (int c = 0; c < g.Cols; c++)
            {
                double dzdx, dzdy;
                Gradient(g, c, r, out dzdx, out dzdy);
                dzdx *= zFactor; dzdy *= zFactor;
                // normale = (-dz/dx, -dz/dy, 1) normalisée
                double nlen = Math.Sqrt(dzdx * dzdx + dzdy * dzdy + 1);
                double shade = (-dzdx * lx - dzdy * ly + lz) / nlen;
                output[r * g.Cols + c] = (byte)Math.Max(0, Math.Min(255, shade * 255));
            }
            return output;
        }

        /// <summary>
        /// Ombrage multidirectionnel (6 azimuts) : il ne masque aucune orientation de structure.
        /// C'est la base visuelle recommandée sur le terrain.
        /// </summary>
        public static byte[] MultiHillshade(HeightGrid g, double zFactor = 2.0)
        {
            var acc = new int[g.Cols * g.Rows];
            double[] az = { 0, 60, 120, 180, 240, 300 };
            foreach (var a in az)
            {
                var h = Hillshade(g, a, 35, zFactor);
                for (int i = 0; i < acc.Length; i++) acc[i] += h[i];
            }
            var output = new byte[acc.Length];
            for (int i = 0; i < acc.Length; i++) output[i] = (byte)(acc[i] / az.Length);
            return output;
        }

        /// <summary>
        /// Modèle de relief local (LRM) : MNT moins sa version lissée sur <paramref name="radiusM"/>.
        /// On retire ainsi le relief général pour ne garder que les petites bosses et les creux.
        /// La sortie est centrée sur 128 ; <paramref name="rangeM"/> mètres donnent ±127.
        /// Une charbonnière (plateforme de 8 à 12 m) ressort nettement avec un rayon de 10 à 15 m.
        /// Près des bords, la moyenne tronquée est biaisée par la pente générale : la bande de
        /// largeur 2 × rayon est rendue neutre (128). Fournir une grille avec cette marge.
        /// </summary>
        public static byte[] LocalReliefModel(HeightGrid g, double radiusM = 12, double rangeM = 1.0)
        {
            int rad = Math.Max(1, (int)Math.Round(radiusM / g.CellSize));
            var smooth = BoxBlur(g, rad);
            smooth = BoxBlurArray(smooth, g.Cols, g.Rows, rad); // 2 passes ≈ gaussienne
            var output = new byte[g.Cols * g.Rows];
            int margin = 2 * rad;
            for (int i = 0; i < output.Length; i++)
            {
                int c = i % g.Cols, r = i / g.Cols;
                bool edge = c < margin || r < margin || c >= g.Cols - margin || r >= g.Rows - margin;
                float v = g.Values[i];
                if (edge || float.IsNaN(v) || float.IsNaN(smooth[i])) { output[i] = 128; continue; }
                double d = (v - smooth[i]) / rangeM * 127;
                output[i] = (byte)Math.Max(0, Math.Min(255, 128 + d));
            }
            return output;
        }

        /// <summary>
        /// Rendu combiné du mode rayons X : ombrage multidirectionnel × relief local.
        /// RGBA32 : les creux sont teintés de bleu, les bosses d'orange, et l'alpha suit
        /// l'intensité du micro-relief (le sol « plat » reste transparent).
        /// </summary>
        public static byte[] XRayComposite(HeightGrid g, double radiusM = 12, double rangeM = 0.8)
        {
            var hs = MultiHillshade(g, 2.0);
            var lrm = LocalReliefModel(g, radiusM, rangeM);
            var rgba = new byte[g.Cols * g.Rows * 4];
            for (int i = 0; i < hs.Length; i++)
            {
                double t = (lrm[i] - 128) / 127.0;            // -1 creux … +1 bosse
                double shade = hs[i] / 255.0;
                double r = shade * (0.85 + 0.45 * Math.Max(0, t));
                double gr = shade * (0.85 + 0.15 * Math.Max(0, t) + 0.05 * Math.Max(0, -t));
                double b = shade * (0.85 + 0.45 * Math.Max(0, -t));
                double a = 0.35 + 0.65 * Math.Min(1, Math.Abs(t) * 1.5);
                rgba[4 * i] = (byte)Math.Min(255, r * 255);
                rgba[4 * i + 1] = (byte)Math.Min(255, gr * 255);
                rgba[4 * i + 2] = (byte)Math.Min(255, b * 255);
                rgba[4 * i + 3] = (byte)(a * 255);
            }
            return rgba;
        }

        static void Gradient(HeightGrid g, int c, int r, out double dzdx, out double dzdy)
        {
            int c0 = Math.Max(0, c - 1), c1 = Math.Min(g.Cols - 1, c + 1);
            int r0 = Math.Max(0, r - 1), r1 = Math.Min(g.Rows - 1, r + 1);
            float zl = g[c0, r], zr = g[c1, r], zs = g[c, r0], zn = g[c, r1];
            dzdx = (c1 > c0 && !float.IsNaN(zl) && !float.IsNaN(zr)) ? (zr - zl) / ((c1 - c0) * g.CellSize) : 0;
            dzdy = (r1 > r0 && !float.IsNaN(zs) && !float.IsNaN(zn)) ? (zn - zs) / ((r1 - r0) * g.CellSize) : 0;
        }

        static float[] BoxBlur(HeightGrid g, int rad) { return BoxBlurArray(g.Values, g.Cols, g.Rows, rad); }

        /// <summary>Moyenne glissante carrée par image intégrale. Les NaN sont ignorés.</summary>
        static float[] BoxBlurArray(float[] src, int cols, int rows, int rad)
        {
            var sum = new double[(cols + 1) * (rows + 1)];
            var cnt = new int[(cols + 1) * (rows + 1)];
            int W = cols + 1;
            for (int r = 0; r < rows; r++)
            {
                double rs = 0; int rc = 0;
                for (int c = 0; c < cols; c++)
                {
                    float v = src[r * cols + c];
                    if (!float.IsNaN(v)) { rs += v; rc++; }
                    sum[(r + 1) * W + c + 1] = sum[r * W + c + 1] + rs;
                    cnt[(r + 1) * W + c + 1] = cnt[r * W + c + 1] + rc;
                }
            }
            var dst = new float[cols * rows];
            for (int r = 0; r < rows; r++)
            {
                int ra = Math.Max(0, r - rad), rb = Math.Min(rows, r + rad + 1);
                for (int c = 0; c < cols; c++)
                {
                    int ca = Math.Max(0, c - rad), cb = Math.Min(cols, c + rad + 1);
                    double s = sum[rb * W + cb] - sum[ra * W + cb] - sum[rb * W + ca] + sum[ra * W + ca];
                    int n = cnt[rb * W + cb] - cnt[ra * W + cb] - cnt[rb * W + ca] + cnt[ra * W + ca];
                    dst[r * cols + c] = n > 0 ? (float)(s / n) : float.NaN;
                }
            }
            return dst;
        }
    }
}
