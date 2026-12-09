using System;

namespace LidarScope.Alignment
{
    /// <summary>Ligne d'horizon détectée : une ligne d'image par colonne (−1 = rejetée).</summary>
    public sealed class DetectedHorizon
    {
        public int[] RowPerColumn;
        public float[] Strength;   // contraste ciel/sol, pour pondérer
    }

    /// <summary>Interface pour brancher OpenCV ou un réseau de segmentation du ciel à la place.</summary>
    public interface IHorizonDetector
    {
        /// <param name="rgb">Image RGB24, ligne 0 en haut.</param>
        DetectedHorizon Detect(byte[] rgb, int width, int height);
    }

    /// <summary>
    /// Détecteur d'horizon sans dépendance, pensé pour une image réduite (≈ 320 × 240) :
    ///  1. score par pixel = transition « ciel au-dessus, terrain en dessous »
    ///     (plus clair et plus bleu au-dessus) ;
    ///  2. programmation dynamique (Viterbi) gauche → droite : on cherche la courbe continue
    ///     de score maximal, avec une pénalité sur les sauts verticaux.
    /// L'approche globale résiste mieux qu'un seuil colonne par colonne aux nuages et aux
    /// branches. Les colonnes peu contrastées sont marquées −1 et ignorées au calage.
    /// </summary>
    public sealed class ImageHorizonDetector : IHorizonDetector
    {
        public int MaxJump = 6;            // pixels par colonne
        public float JumpPenalty = 0.02f;  // pénalité par pixel de saut
        public int Window = 3;             // demi-hauteur de la fenêtre de contraste
        public float MinStrength = 0.06f;  // contraste minimal (0..1) pour garder une colonne

        public DetectedHorizon Detect(byte[] rgb, int width, int height)
        {
            if (rgb.Length < width * height * 3) throw new ArgumentException("Image trop petite");
            // « Ciellité » : luminance + excès de bleu, normalisée 0..1
            var sky = new float[width * height];
            for (int i = 0; i < width * height; i++)
            {
                float r = rgb[3 * i], g = rgb[3 * i + 1], b = rgb[3 * i + 2];
                float lum = (0.299f * r + 0.587f * g + 0.114f * b) / 255f;
                float blue = Math.Max(0f, b - 0.5f * (r + g)) / 255f;
                sky[i] = 0.7f * lum + 0.6f * blue;
            }

            // Moyennes glissantes verticales par colonne → contraste haut − bas
            var score = new float[width * height];
            int w = Window;
            for (int c = 0; c < width; c++)
            {
                for (int r = w; r < height - w; r++)
                {
                    float above = 0, below = 0;
                    for (int k = 1; k <= w; k++)
                    {
                        above += sky[(r - k) * width + c];
                        below += sky[(r + k - 1) * width + c];
                    }
                    score[r * width + c] = Math.Max(0f, (above - below) / w);
                }
            }

            // Viterbi
            var acc = new float[width * height];
            var from = new int[width * height];
            for (int r = 0; r < height; r++) acc[r * width] = score[r * width];
            for (int c = 1; c < width; c++)
            {
                for (int r = 0; r < height; r++)
                {
                    float best = float.NegativeInfinity; int arg = r;
                    int lo = Math.Max(0, r - MaxJump), hi = Math.Min(height - 1, r + MaxJump);
                    for (int pr = lo; pr <= hi; pr++)
                    {
                        float v = acc[pr * width + c - 1] - JumpPenalty * Math.Abs(pr - r);
                        if (v > best) { best = v; arg = pr; }
                    }
                    acc[r * width + c] = best + score[r * width + c];
                    from[r * width + c] = arg;
                }
            }
            int end = 0; float endBest = float.NegativeInfinity;
            for (int r = 0; r < height; r++)
            {
                float v = acc[r * width + width - 1];
                if (v > endBest) { endBest = v; end = r; }
            }

            var result = new DetectedHorizon { RowPerColumn = new int[width], Strength = new float[width] };
            int row = end;
            for (int c = width - 1; c >= 0; c--)
            {
                float s = score[row * width + c];
                result.RowPerColumn[c] = s >= MinStrength ? row : -1;
                result.Strength[c] = s;
                if (c > 0) row = from[row * width + c];
            }
            return result;
        }
    }
}
