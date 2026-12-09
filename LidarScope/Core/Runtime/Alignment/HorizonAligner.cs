using System;
using System.Collections.Generic;
using LidarScope.Geo;
using LidarScope.Horizon;

namespace LidarScope.Alignment
{
    public struct AlignmentResult
    {
        /// <summary>Correction à AJOUTER au cap estimé (degrés).</summary>
        public double YawOffsetDeg;
        /// <summary>Correction à AJOUTER au tangage estimé (degrés).</summary>
        public double PitchOffsetDeg;
        /// <summary>Écart résiduel robuste (degrés).</summary>
        public double RmsDeg;
        /// <summary>Part des points à moins de InlierThresholdDeg.</summary>
        public double InlierRatio;
        /// <summary>0..1 : netteté du minimum (il n'y a pas d'autre cap presque aussi bon).</summary>
        public double Distinctness;
        public bool IsReliable;
        public int SampleCount;

        public override string ToString()
        {
            return string.Format("lacet {0:+0.00;-0.00}° tangage {1:+0.00;-0.00}° rms {2:0.000}° inliers {3:P0} netteté {4:0.00} {5}",
                Math.Round(YawOffsetDeg, 2) + 0.0, Math.Round(PitchOffsetDeg, 2) + 0.0, RmsDeg, InlierRatio, Distinctness, IsReliable ? "OK" : "douteux");
        }
    }

    /// <summary>
    /// Cale l'horizon observé (caméra) sur l'horizon calculé (terrain).
    ///
    /// Entrée : des points (azimut, site) de l'horizon vu, obtenus à partir des pixels avec
    /// l'orientation ACTUELLE du téléphone. Le modèle cherche δ (lacet) et p (tangage) tels que
    ///     site_i ≈ H(azimut_i + δ) + p.
    /// La recherche est exhaustive sur ±SearchYawDeg (le compas peut se tromper de 10 à 15°),
    /// avec un coût de Huber pour ignorer arbres, poteaux et nuages, puis un affinage
    /// parabolique. Pour chaque δ, le meilleur p vaut la médiane des résidus.
    /// Avec une ligne détectée et une caméra, on itère (reprojection avec l'orientation
    /// corrigée puis recalage sur une fenêtre étroite), car lacet et tangage ne sont pas
    /// exactement additifs hors de l'axe optique.
    /// </summary>
    public sealed class HorizonAligner
    {
        public double SearchYawDeg = 15;
        public double CoarseStepDeg = 0.1;
        public double HuberDeg = 0.25;
        public double InlierThresholdDeg = 0.3;
        public double MinInlierRatio = 0.5;
        public double MinDistinctness = 0.25;
        /// <summary>Variation totale minimale de l'horizon dans le champ (degrés).</summary>
        public double MinHorizonRoughnessDeg = 1.0;
        public double MaxPitchOffsetDeg = 5;
        /// <summary>
        /// Un horizon trop proche ne sert pas au calage : avec une erreur GPS de 5 m, une crête
        /// à 60 m se décale de 5°. On ne garde que le relief à plus de cette distance.
        /// </summary>
        public double MinHorizonDistance = 300;
        public int MinSamples = 30;
        /// <summary>
        /// Confiance dans le tangage fourni par la gravité (ARCore/ARKit : quelques dixièmes de
        /// degré). Sans cet a priori, un horizon en pente régulière rend lacet et tangage
        /// interchangeables. Mettre une grande valeur (100) pour laisser le tangage libre.
        /// </summary>
        public double PitchPriorSigmaDeg = 0.5;
        /// <summary>Résidu « typique » qui fixe le poids de l'a priori face aux données.</summary>
        public double PitchPriorTauDeg = 0.1;

        /// <param name="pitchPriorResidualDeg">Résidu de tangage attendu par l'a priori (0 = on croit la gravité).</param>
        public AlignmentResult Align(IList<double> azDeg, IList<double> elDeg, HorizonProfile profile, double pitchPriorResidualDeg = 0)
        {
            // On écarte les points dont l'horizon calculé est trop proche (parallaxe GPS)
            var fa = new List<double>(azDeg.Count); var fe = new List<double>(azDeg.Count);
            for (int i = 0; i < azDeg.Count; i++)
            {
                if (profile.DistanceAt(azDeg[i]) < MinHorizonDistance) continue;
                fa.Add(azDeg[i]); fe.Add(elDeg[i]);
            }
            azDeg = fa; elDeg = fe;
            int n = azDeg.Count;
            var res = new AlignmentResult { SampleCount = n };
            if (n < MinSamples) return res;

            int steps = (int)Math.Round(2 * SearchYawDeg / CoarseStepDeg) + 1;
            var costs = new double[steps];
            var pitches = new double[steps];
            var resid = new double[n];

            for (int s = 0; s < steps; s++)
            {
                double d = -SearchYawDeg + s * CoarseStepDeg;
                costs[s] = Cost(azDeg, elDeg, profile, d, resid, pitchPriorResidualDeg, out pitches[s]);
            }

            int bestIdx = 0;
            for (int s = 1; s < steps; s++) if (costs[s] < costs[bestIdx]) bestIdx = s;

            // Affinage parabolique autour du minimum
            double delta = -SearchYawDeg + bestIdx * CoarseStepDeg;
            if (bestIdx > 0 && bestIdx < steps - 1)
            {
                double c0 = costs[bestIdx - 1], c1 = costs[bestIdx], c2 = costs[bestIdx + 1];
                double denom = c0 - 2 * c1 + c2;
                if (denom > 1e-12) delta += 0.5 * (c0 - c2) / denom * CoarseStepDeg;
            }
            double pitch;
            double best = Cost(azDeg, elDeg, profile, delta, resid, pitchPriorResidualDeg, out pitch);

            // Netteté : meilleur coût hors d'un voisinage de ±1,5° comparé au minimum
            double second = double.MaxValue;
            for (int s = 0; s < steps; s++)
            {
                double d = -SearchYawDeg + s * CoarseStepDeg;
                if (Math.Abs(d - delta) > 1.5 && costs[s] < second) second = costs[s];
            }

            int inliers = 0; double sq = 0;
            for (int i = 0; i < n; i++)
            {
                double r = resid[i] - pitch;
                if (Math.Abs(r) < InlierThresholdDeg) { inliers++; sq += r * r; }
            }

            // Rugosité de l'horizon dans le champ observé
            double minAz = double.MaxValue, maxAz = double.MinValue, refAz = azDeg[0];
            for (int i = 0; i < n; i++)
            {
                double a = GeoMath.WrapDeg180(azDeg[i] - refAz);
                if (a < minAz) minAz = a;
                if (a > maxAz) maxAz = a;
            }
            double center = refAz + (minAz + maxAz) / 2 + delta;
            double rough = profile.RoughnessAround(center, Math.Max(1, (maxAz - minAz) / 2));

            res.YawOffsetDeg = delta;
            res.PitchOffsetDeg = -pitch; // résidu positif = la caméra se croit trop haute
            res.InlierRatio = (double)inliers / n;
            res.RmsDeg = inliers > 0 ? Math.Sqrt(sq / inliers) : double.NaN;
            res.Distinctness = second == double.MaxValue ? 0 : Math.Max(0, (second - best) / (second + 1e-9));
            res.IsReliable = res.InlierRatio >= MinInlierRatio
                             && res.Distinctness >= MinDistinctness
                             && rough >= MinHorizonRoughnessDeg
                             && Math.Abs(pitch) <= MaxPitchOffsetDeg
                             && bestIdx > 0 && bestIdx < steps - 1;
            return res;
        }

        double Cost(IList<double> az, IList<double> el, HorizonProfile profile, double delta, double[] resid,
                    double prior, out double pitch)
        {
            int n = az.Count;
            for (int i = 0; i < n; i++) resid[i] = el[i] - profile.ElevationAt(az[i] + delta);
            double h = HuberDeg;
            // λ·(p − prior)² avec λ = ½·τ²/σ² ; p par moindres carrés repondérés (Huber), à partir de la médiane
            double lambda = 0.5 * PitchPriorTauDeg * PitchPriorTauDeg / (PitchPriorSigmaDeg * PitchPriorSigmaDeg);
            pitch = Median(resid, n);
            for (int it = 0; it < 4; it++)
            {
                double sw = 0, swr = 0;
                for (int i = 0; i < n; i++)
                {
                    double e = Math.Abs(resid[i] - pitch);
                    double w = e <= h ? 1 : h / e;
                    sw += w; swr += w * resid[i];
                }
                pitch = (swr + 2 * lambda * n * prior) / (sw + 2 * lambda * n);
            }
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double r = Math.Abs(resid[i] - pitch);
                sum += r <= h ? 0.5 * r * r : h * (r - 0.5 * h);
            }
            return sum / n + lambda * (pitch - prior) * (pitch - prior);
        }

        [ThreadStatic] static double[] _medianScratch;

        static double Median(double[] values, int n)
        {
            if (_medianScratch == null || _medianScratch.Length < n) _medianScratch = new double[n];
            Array.Copy(values, _medianScratch, n);
            Array.Sort(_medianScratch, 0, n);
            return (n & 1) == 1 ? _medianScratch[n / 2] : 0.5 * (_medianScratch[n / 2 - 1] + _medianScratch[n / 2]);
        }

        /// <summary>
        /// Convertit une ligne d'horizon détectée en points (azimut, site) avec la caméra
        /// courante, puis cale ; on recommence avec la caméra corrigée jusqu'à convergence.
        /// Une colonne sur <paramref name="columnStride"/> est utilisée.
        /// </summary>
        public AlignmentResult Align(DetectedHorizon detected, CameraModel cam, HorizonProfile profile,
                                     int columnStride = 2, int iterations = 3)
        {
            double yaw = 0, pitch = 0;
            var res = default(AlignmentResult);
            double savedSearch = SearchYawDeg;
            try
            {
                for (int it = 0; it < iterations; it++)
                {
                    var c = cam;
                    c.YawDeg += yaw;
                    c.PitchDeg += pitch;
                    var az = new List<double>(); var el = new List<double>();
                    for (int col = 0; col < detected.RowPerColumn.Length; col += columnStride)
                    {
                        int r = detected.RowPerColumn[col];
                        if (r < 0) continue;
                        double a, e;
                        c.PixelToAzEl(col + 0.5, r + 0.5, out a, out e);
                        az.Add(a); el.Add(e);
                    }
                    var step = Align(az, el, profile, pitch);
                    if (it == 0) res = step;
                    if (it > 0 && !step.IsReliable) break;
                    yaw += step.YawOffsetDeg;
                    pitch += step.PitchOffsetDeg;
                    res = step;
                    if (Math.Abs(step.YawOffsetDeg) < 0.01 && Math.Abs(step.PitchOffsetDeg) < 0.01) break;
                    SearchYawDeg = 2; // les itérations suivantes ne font qu'affiner
                }
            }
            finally { SearchYawDeg = savedSearch; }
            res.YawOffsetDeg = yaw;
            res.PitchOffsetDeg = pitch;
            return res;
        }
    }
}
