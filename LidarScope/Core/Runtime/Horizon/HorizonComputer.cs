using System;
using System.Threading.Tasks;
using LidarScope.Geo;
using LidarScope.Terrain;

namespace LidarScope.Horizon
{
    /// <summary>
    /// Calcule l'horizon par lancer de rayons sur le terrain. Le pas grandit avec la distance :
    /// fin près de l'observateur (là où le LiDAR 1 m compte), grossier au loin.
    /// </summary>
    public sealed class HorizonComputer
    {
        public double MaxDistance = 60000;   // 60 km : au-delà, le Jura voit les Alpes… à régler
        public double FirstStep = 2.0;
        public double StepGrowth = 0.012;    // pas = max(FirstStep, distance * StepGrowth)
        public double EyeHeight = 1.6;

        readonly Func<ITerrainSampler> _samplerFactory;

        /// <param name="samplerFactory">
        /// Fabrique de lecteurs de terrain. On en crée un par thread, car les lecteurs gardent un cache.
        /// </param>
        public HorizonComputer(Func<ITerrainSampler> samplerFactory)
        {
            _samplerFactory = samplerFactory;
        }

        /// <summary>
        /// Avec un MultiResolutionTerrain, chaque thread reçoit sa copie (cache privé). Pour un
        /// autre lecteur, il doit supporter les lectures concurrentes.
        /// </summary>
        public HorizonComputer(ITerrainSampler sampler)
            : this(sampler is MultiResolutionTerrain m ? (Func<ITerrainSampler>)m.CloneForThread : () => sampler) { }

        /// <summary>Altitude de l'œil : sol + hauteur, ou altitude GNSS fournie.</summary>
        public double EyeAltitude(ITerrainSampler s, double x, double y)
        {
            float g = s.Height(x, y, 0);
            return (float.IsNaN(g) ? 0 : g) + EyeHeight;
        }

        public HorizonProfile Compute(double x, double y, int azimuthCount = 3600, bool parallel = true, double? eyeZ = null)
        {
            var profile = new HorizonProfile(azimuthCount);
            double z = eyeZ ?? EyeAltitude(_samplerFactory(), x, y);
            if (parallel)
            {
                Parallel.For(0, azimuthCount,
                    _samplerFactory,
                    (i, state, sampler) => { CastInto(profile, i, sampler, x, y, z); return sampler; },
                    _ => { });
            }
            else
            {
                var sampler = _samplerFactory();
                for (int i = 0; i < azimuthCount; i++) CastInto(profile, i, sampler, x, y, z);
            }
            return profile;
        }

        void CastInto(HorizonProfile p, int i, ITerrainSampler s, double x, double y, double z)
        {
            double az = p.AzimuthOf(i) * GeoMath.Rad;
            float dist;
            double best = MaxElevation(s, x, y, z, Math.Sin(az), Math.Cos(az), MaxDistance, out dist);
            p.ElevationDeg[i] = (float)(best * GeoMath.Deg);
            p.Distance[i] = dist;
        }

        /// <summary>Site maximal (radians) le long d'un rayon jusqu'à <paramref name="maxDist"/>.</summary>
        public double MaxElevation(ITerrainSampler s, double x, double y, double eyeZ,
                                   double dirX, double dirY, double maxDist, out float atDistance)
        {
            double best = -Math.PI / 2;
            atDistance = 0;
            double d = FirstStep;
            while (d <= maxDist)
            {
                float h = s.Height(x + dirX * d, y + dirY * d, d);
                if (!float.IsNaN(h))
                {
                    double a = GeoMath.ElevationAngle(eyeZ, h, d);
                    if (a > best) { best = a; atDistance = (float)d; }
                }
                d += Math.Max(FirstStep, d * StepGrowth);
            }
            return best;
        }
    }
}
