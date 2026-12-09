using System.Collections.Generic;
using LidarScope.Labels;
using TMPro;
using UnityEngine;

namespace LidarScope.UnityApp
{
    /// <summary>
    /// Affiche les étiquettes : chacune est posée dans la direction (azimut, site) du lieu, à
    /// une distance fixe de l'œil, pour garder une taille constante. Elle porte un trait
    /// vertical jusqu'au point visé et reste tournée vers la caméra.
    /// Sert aussi bien au panorama 3D (étape 1) qu'à l'AR (étape 2) : seul geoRoot change.
    /// </summary>
    public sealed class LabelPresenter : MonoBehaviour
    {
        public LandscapeSession session;
        public Camera viewCamera;
        public TextMeshPro labelPrefab;
        public float displayRadius = 50f;      // m (virtuels)
        public float liftDeg = 4f;             // le texte flotte au-dessus du point visé
        [Tooltip("Texte sombre et liseré clair : lisible sur le ciel comme sur le relief.")]
        public Color peakColor = new Color(0.08f, 0.12f, 0.20f), villageColor = new Color(0.40f, 0.16f, 0.04f), lakeColor = new Color(0.00f, 0.25f, 0.55f);
        public Color haloColor = new Color(1f, 1f, 1f, 0.85f);
        [Tooltip("Nombre de hauteurs essayées pour placer une étiquette sans chevauchement ; au-delà, elle est masquée.")]
        public int stackRows = 5;
        [Tooltip("Marge minimale entre deux étiquettes (degrés).")]
        public float marginDeg = 0.4f;
        public float outlineWidth = 0.15f;

        readonly List<TextMeshPro> _pool = new List<TextMeshPro>();
        readonly List<LineRenderer> _lines = new List<LineRenderer>();

        void OnEnable() { session.Updated += Rebuild; }
        void OnDisable() { session.Updated -= Rebuild; }

        struct Box { public float az0, az1, el0, el1; }
        readonly List<Box> _boxes = new List<Box>();

        void Rebuild()
        {
            var labels = session.Labels; // déjà triées par priorité
            _boxes.Clear();
            float degPerUnit = Mathf.Rad2Deg / displayRadius;
            int shown = 0;
            foreach (var l in labels)
            {
                var t = Get(shown);
                t.text = string.Format("{0}\n<size=60%>{1:0.0} km{2}</size>", l.Place.Name, l.Distance / 1000,
                    float.IsNaN(l.Place.Z) ? "" : string.Format(" · {0:0} m", l.Place.Z));
                // Taille angulaire réelle du texte
                Vector2 size = t.GetPreferredValues(t.text) * t.transform.lossyScale.x;
                float halfW = 0.5f * size.x * degPerUnit + marginDeg, h = size.y * degPerUnit + marginDeg;
                float az = (float)l.AzimuthDeg, baseEl = (float)l.ElevationDeg + liftDeg;

                // Première hauteur libre, du bas vers le haut
                int row = -1; Box box = default;
                for (int r = 0; r < stackRows && row < 0; r++)
                {
                    box = new Box { az0 = az - halfW, az1 = az + halfW, el0 = baseEl + r * h, el1 = baseEl + (r + 1) * h };
                    if (!Overlaps(box)) row = r;
                }
                if (row < 0) continue; // pas de place : masquée plutôt que superposée
                _boxes.Add(box);

                var line = _lines[shown];
                t.color = ColorFor(l.Place.Kind);
                Vector3 eye = Vector3.up * session.eyeHeight; // les directions partent de l'œil
                Vector3 target = eye + LandscapeSession.DirectionLocal(l.AzimuthDeg, l.ElevationDeg) * displayRadius;
                Vector3 anchor = eye + LandscapeSession.DirectionLocal(l.AzimuthDeg, box.el0) * displayRadius;
                t.transform.localPosition = anchor;
                line.SetPosition(0, target);
                line.SetPosition(1, anchor);
                t.gameObject.SetActive(true); line.gameObject.SetActive(true);
                shown++;
            }
            for (int i = shown; i < _pool.Count; i++) { _pool[i].gameObject.SetActive(false); _lines[i].gameObject.SetActive(false); }
        }

        bool Overlaps(Box b)
        {
            foreach (var o in _boxes)
            {
                float dAz = Mathf.Abs(Mathf.DeltaAngle(0.5f * (b.az0 + b.az1), 0.5f * (o.az0 + o.az1)));
                bool azHit = dAz < 0.5f * ((b.az1 - b.az0) + (o.az1 - o.az0));
                if (azHit && b.el0 < o.el1 && o.el0 < b.el1) return true;
            }
            return false;
        }

        void LateUpdate()
        {
            var cam = viewCamera.transform;
            foreach (var t in _pool)
                if (t.gameObject.activeSelf) t.transform.rotation = Quaternion.LookRotation(t.transform.position - cam.position, Vector3.up);
        }

        TextMeshPro Get(int i)
        {
            while (_pool.Count <= i)
            {
                var t = Instantiate(labelPrefab, session.geoRoot);
                t.rectTransform.pivot = new Vector2(0.5f, 0f); // le bas du texte sur le point d'ancrage
                t.isOverlay = true; // toujours devant le relief, même proche
                t.outlineWidth = outlineWidth; // liseré fin (sur le matériau propre à l'instance)
                t.outlineColor = haloColor;
                var go = new GameObject("trait");
                go.transform.SetParent(session.geoRoot, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.useWorldSpace = false; lr.positionCount = 2; lr.widthMultiplier = 0.05f;
                lr.material = new Material(Shader.Find("Sprites/Default"));
                _pool.Add(t); _lines.Add(lr);
            }
            return _pool[i];
        }

        Color ColorFor(PlaceKind k)
        {
            switch (k)
            {
                case PlaceKind.Village: case PlaceKind.Town: case PlaceKind.Hamlet: return villageColor;
                case PlaceKind.Lake: return lakeColor;
                default: return peakColor;
            }
        }
    }
}
