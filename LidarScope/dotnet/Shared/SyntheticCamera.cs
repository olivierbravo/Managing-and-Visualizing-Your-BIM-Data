using System;
using LidarScope.Alignment;
using LidarScope.Horizon;

namespace LidarScope.Testing
{
    /// <summary>Fabrique une photo de synthèse (ciel bleu, relief sombre et bruité) à partir d'un horizon.</summary>
    public static class SyntheticCamera
    {
        public static byte[] Render(CameraModel cam, HorizonProfile profile, int seed = 1, double treeRatio = 0.0)
        {
            var rng = new Random(seed);
            var rgb = new byte[cam.Width * cam.Height * 3];
            // Quelques « sapins » au premier plan qui dépassent l'horizon : des données aberrantes
            var treeTop = new double[cam.Width];
            for (int c = 0; c < cam.Width; c++) treeTop[c] = double.NaN;
            int col = 0;
            while (col < cam.Width && treeRatio > 0)
            {
                if (rng.NextDouble() < treeRatio * 0.08)
                {
                    int w = rng.Next(3, 10); double h = rng.Next(cam.Height / 6, cam.Height / 3);
                    for (int k = 0; k < w && col + k < cam.Width; k++) treeTop[col + k] = cam.Height / 2.0 - h * (1 - Math.Abs(k - w / 2.0) / w);
                    col += w;
                }
                col++;
            }
            for (int v = 0; v < cam.Height; v++)
            for (int u = 0; u < cam.Width; u++)
            {
                double az, el;
                cam.PixelToAzEl(u + 0.5, v + 0.5, out az, out el);
                bool sky = el > profile.ElevationAt(az) && !(v > treeTop[u]);
                int i = 3 * (v * cam.Width + u);
                double n = rng.NextDouble() * 30 - 15;
                if (sky)
                {
                    double t = Math.Max(0, Math.Min(1, (el + 10) / 40));
                    rgb[i] = Clamp(150 - 60 * t + n); rgb[i + 1] = Clamp(190 - 40 * t + n); rgb[i + 2] = Clamp(245 + n * 0.5);
                }
                else
                {
                    rgb[i] = Clamp(70 + n * 2); rgb[i + 1] = Clamp(90 + n * 2); rgb[i + 2] = Clamp(60 + n * 2);
                }
            }
            return rgb;
        }

        static byte Clamp(double v) { return (byte)Math.Max(0, Math.Min(255, v)); }
    }
}
