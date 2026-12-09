using LidarScope.Geo;
using LidarScope.Terrain;
using UnityEngine;
using UnityEngine.Rendering;

namespace LidarScope.UnityApp
{
    /// <summary>
    /// Étape 1 (panorama 3D sans AR) : maillage polaire du relief autour de l'observateur.
    /// Les anneaux s'espacent avec la distance (≈ 2 m près de soi, ≈ 600 m à 60 km), ce qui
    /// garde un niveau de détail constant à l'écran avec 360 × 160 sommets. L'abaissement dû à
    /// la courbure terrestre et à la réfraction est appliqué aux sommets : la silhouette à
    /// l'écran correspond alors exactement à l'horizon calculé.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class TerrainMeshBuilder : MonoBehaviour
    {
        public LandscapeSession session;
        public int azimuthSegments = 360;
        public int rings = 160;
        public float firstRing = 2f;
        public Gradient altitudeColors;

        void OnEnable() { session.Updated += Build; }
        void OnDisable() { session.Updated -= Build; }

        void Build()
        {
            ITerrainSampler t = session.Terrain;
            double ox = session.OriginX, oy = session.OriginY, gz = session.GroundZ;
            float maxD = session.DemoMode ? 40000f : session.maxDistance; // la démo couvre ± 40 km autour du sommet
            float growth = Mathf.Pow(maxD / firstRing, 1f / (rings - 1));

            int na = azimuthSegments + 1;
            var verts = new Vector3[na * rings];
            var colors = new Color[verts.Length];
            float minZ = float.MaxValue, maxZ = float.MinValue;
            var heights = new float[verts.Length];
            for (int r = 0; r < rings; r++)
            {
                float d = firstRing * Mathf.Pow(growth, r);
                for (int a = 0; a < na; a++)
                {
                    double az = 2 * System.Math.PI * a / azimuthSegments;
                    double x = ox + System.Math.Sin(az) * d, y = oy + System.Math.Cos(az) * d;
                    float h = t.Height(x, y, d);
                    if (float.IsNaN(h)) h = (float)gz - 50;
                    heights[r * na + a] = h;
                    minZ = Mathf.Min(minZ, h); maxZ = Mathf.Max(maxZ, h);
                    float drop = (float)GeoMath.CurvatureDrop(d);
                    verts[r * na + a] = new Vector3((float)(x - ox), (float)(h - gz) - drop, (float)(y - oy));
                }
            }
            for (int i = 0; i < verts.Length; i++)
                colors[i] = altitudeColors != null ? altitudeColors.Evaluate(Mathf.InverseLerp(minZ, maxZ, heights[i])) : Color.gray;

            var tris = new int[(rings - 1) * azimuthSegments * 6];
            int k = 0;
            for (int r = 0; r < rings - 1; r++)
            for (int a = 0; a < azimuthSegments; a++)
            {
                int i0 = r * na + a, i1 = i0 + 1, i2 = i0 + na, i3 = i2 + 1;
                tris[k++] = i0; tris[k++] = i2; tris[k++] = i1;
                tris[k++] = i1; tris[k++] = i2; tris[k++] = i3;
            }
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32, name = "Relief" };
            mesh.vertices = verts; mesh.colors = colors; mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * maxD * 2.2f);
            GetComponent<MeshFilter>().sharedMesh = mesh;
            transform.SetParent(session.geoRoot, false);
            transform.localPosition = Vector3.zero; transform.localRotation = Quaternion.identity;
        }
    }
}
