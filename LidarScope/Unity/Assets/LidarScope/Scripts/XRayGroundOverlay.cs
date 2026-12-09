using System.Collections.Generic;
using LidarScope.Terrain;
using UnityEngine;

namespace LidarScope.UnityApp
{
    /// <summary>
    /// Étape 3 : le mode « rayons X ». Le relief local du sol nu (pré-calculé côté serveur,
    /// 8 bits, 1 m) est plaqué sur un maillage qui épouse le terrain (MNT 5 m) jusqu'à
    /// <see cref="radius"/> mètres. Le shader colore les creux en bleu et les bosses en orange,
    /// laisse le sol neutre transparent et s'estompe avec la distance.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public sealed class XRayGroundOverlay : MonoBehaviour
    {
        public LandscapeSession session;
        public ZoneRepository zones;
        public float radius = 200f;
        public int meshResolution = 160;      // sommets par côté
        public float hoverHeight = 0.15f;     // évite le scintillement avec le sol réel
        [Range(0, 1)] public float opacity = 0.85f;

        Texture2D _tex;
        Material _mat;

        void OnEnable() { session.Updated += Rebuild; _mat = GetComponent<MeshRenderer>().material; }
        void OnDisable() { session.Updated -= Rebuild; }

        void Update() { if (_mat != null) _mat.SetFloat("_Opacity", opacity); }

        void Rebuild()
        {
            if (string.IsNullOrEmpty(session.ZoneId)) return;
            double ox = session.OriginX, oy = session.OriginY;
            List<HeightGrid> tiles = zones.XRayTilesAround(session.ZoneId, ox, oy, radius);
            int n = Mathf.RoundToInt(radius * 2); // 1 texel = 1 m
            if (_tex == null || _tex.width != n)
            {
                _tex = new Texture2D(n, n, TextureFormat.R8, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            }
            var px = new byte[n * n];
            for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                double x = ox - radius + c + 0.5, y = oy - radius + r + 0.5;
                float v = float.NaN;
                foreach (var g in tiles) if (g.Contains(x, y)) { v = g.Sample(x, y); break; }
                px[r * n + c] = float.IsNaN(v) ? (byte)128 : (byte)Mathf.Clamp(v, 0, 254);
            }
            _tex.LoadRawTextureData(px); // ligne 0 = sud = v = 0 : rien à retourner
            _tex.Apply();
            _mat.SetTexture("_ReliefTex", _tex);
            _mat.SetFloat("_Radius", radius);

            // Maillage drapé sur le MNT (niveau 5 m : sol nu, sans arbres)
            int m = meshResolution;
            var verts = new Vector3[m * m];
            var uvs = new Vector2[m * m];
            for (int r = 0; r < m; r++)
            for (int c = 0; c < m; c++)
            {
                float u = c / (m - 1f), v = r / (m - 1f);
                double x = ox - radius + u * 2 * radius, y = oy - radius + v * 2 * radius;
                float h = session.Terrain.Height(x, y, 2000); // force le niveau sol nu 5 m
                if (float.IsNaN(h)) h = (float)session.GroundZ;
                verts[r * m + c] = new Vector3((float)(x - ox), h - (float)session.GroundZ + hoverHeight, (float)(y - oy));
                uvs[r * m + c] = new Vector2(u, v);
            }
            var tris = new int[(m - 1) * (m - 1) * 6];
            int k = 0;
            for (int r = 0; r < m - 1; r++)
            for (int c = 0; c < m - 1; c++)
            {
                int i0 = r * m + c, i1 = i0 + 1, i2 = i0 + m, i3 = i2 + 1;
                tris[k++] = i0; tris[k++] = i2; tris[k++] = i1;
                tris[k++] = i1; tris[k++] = i2; tris[k++] = i3;
            }
            var mesh = new Mesh { name = "XRay" };
            mesh.vertices = verts; mesh.uv = uvs; mesh.triangles = tris;
            mesh.RecalculateBounds();
            GetComponent<MeshFilter>().sharedMesh = mesh;
            transform.SetParent(session.geoRoot, false);
            transform.localPosition = Vector3.zero; transform.localRotation = Quaternion.identity;
        }
    }
}
