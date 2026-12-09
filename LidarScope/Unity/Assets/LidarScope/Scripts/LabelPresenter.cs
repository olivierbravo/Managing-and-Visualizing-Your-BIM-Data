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
        [Tooltip("Écart en azimut (degrés) sous lequel deux étiquettes voisines sont étagées.")]
        public float stackBelowDeg = 12f;
        public int stackRows = 4;
        public float rowStepDeg = 2.6f;

        readonly List<TextMeshPro> _pool = new List<TextMeshPro>();
        readonly List<LineRenderer> _lines = new List<LineRenderer>();

        void OnEnable() { session.Updated += Rebuild; }
        void OnDisable() { session.Updated -= Rebuild; }

        void Rebuild()
        {
            var labels = session.Labels;
            // Rangées : les étiquettes proches en azimut sont décalées vers le haut
            var sorted = new List<VisibleLabel>(labels);
            sorted.Sort((a, b) => a.AzimuthDeg.CompareTo(b.AzimuthDeg));
            double lastAz = -999; int row = 0;
            for (int i = 0; i < sorted.Count; i++)
            {
                var l = sorted[i];
                row = (l.AzimuthDeg - lastAz) < stackBelowDeg ? (row + 1) % stackRows : 0;
                lastAz = l.AzimuthDeg;
                var t = Get(i);
                var line = _lines[i];
                t.text = string.Format("{0}\n<size=60%>{1:0.0} km{2}</size>", l.Place.Name, l.Distance / 1000,
                    float.IsNaN(l.Place.Z) ? "" : string.Format(" · {0:0} m", l.Place.Z));
                t.color = ColorFor(l.Place.Kind);
                Vector3 eye = Vector3.up * session.eyeHeight; // les directions partent de l'œil
                Vector3 target = eye + LandscapeSession.DirectionLocal(l.AzimuthDeg, l.ElevationDeg) * displayRadius;
                Vector3 anchor = eye + LandscapeSession.DirectionLocal(l.AzimuthDeg, l.ElevationDeg + liftDeg + row * rowStepDeg) * displayRadius;
                t.transform.localPosition = anchor;
                line.SetPosition(0, target);
                line.SetPosition(1, anchor - Vector3.up * 0.6f);
                t.gameObject.SetActive(true); line.gameObject.SetActive(true);
            }
            for (int i = sorted.Count; i < _pool.Count; i++) { _pool[i].gameObject.SetActive(false); _lines[i].gameObject.SetActive(false); }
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
                t.isOverlay = true; // toujours devant le relief, même proche
                t.outlineWidth = 0.25f; // liseré (sur le matériau propre à l'instance)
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
