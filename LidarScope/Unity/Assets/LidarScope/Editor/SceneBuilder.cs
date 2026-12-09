using LidarScope.UnityApp;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LidarScope.EditorTools
{
    /// <summary>
    /// Menu « LidarScope » : construit les scènes et les ressources de l'appli en un clic,
    /// pour ne pas avoir à câbler les composants à la main.
    /// </summary>
    public static class SceneBuilder
    {
        const string Root = "Assets/LidarScope";

        [MenuItem("LidarScope/Créer la scène Panorama (étape 1)")]
        public static void BuildPanoramaScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // Services
            var services = new GameObject("LidarScope");
            var location = services.AddComponent<GeoLocationService>();
            var zones = services.AddComponent<ZoneRepository>();
            var geoRoot = new GameObject("GeoRoot").transform;
            var session = services.AddComponent<LandscapeSession>();
            session.location = location;
            session.zones = zones;
            session.geoRoot = geoRoot;

            // Relief
            var terrain = new GameObject("Relief");
            terrain.AddComponent<MeshFilter>();
            terrain.AddComponent<MeshRenderer>().sharedMaterial = TerrainMaterial();
            var builder = terrain.AddComponent<TerrainMeshBuilder>();
            builder.session = session;
            builder.altitudeColors = AltitudeGradient();

            // Caméra et étiquettes
            var cam = Camera.main;
            cam.clearFlags = CameraClearFlags.Skybox;
            var view = cam.gameObject.AddComponent<PanoramaView>();
            view.session = session;
            view.cam = cam;
            view.location = location;

            var labels = new GameObject("Etiquettes").AddComponent<LabelPresenter>();
            labels.session = session;
            labels.viewCamera = cam;
            labels.labelPrefab = LabelPrefab();

            // Soleil rasant de fin d'après-midi : le relief ressort mieux
            var sun = Object.FindFirstObjectByType<Light>();
            if (sun != null) sun.transform.rotation = Quaternion.Euler(25, 230, 0);

            EnsureFolder("Scenes");
            string path = Root + "/Scenes/Panorama.unity";
            EditorSceneManager.SaveScene(scene, path);
            AddToBuildSettings(path);
            Selection.activeGameObject = services;
            EditorUtility.DisplayDialog("LidarScope",
                "Scène Panorama créée.\n\nCliquez sur Lecture (▶). Après quelques secondes de calcul, le relief de démo " +
                "et les noms des sommets apparaissent. Faites glisser la souris pour tourner, et utilisez la molette pour zoomer.", "OK");
        }

        static void EnsureFolder(string name)
        {
            if (!AssetDatabase.IsValidFolder(Root + "/" + name)) AssetDatabase.CreateFolder(Root, name);
        }

        static Material TerrainMaterial()
        {
            string path = Root + "/Materials/Relief.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            EnsureFolder("Materials");
            mat = new Material(Shader.Find("LidarScope/TerrainVertexColor"));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static TextMeshPro LabelPrefab()
        {
            string path = Root + "/Prefabs/Etiquette.prefab";
            var existing = AssetDatabase.LoadAssetAtPath<TextMeshPro>(path);
            if (existing != null) return existing;
            EnsureFolder("Prefabs");
            var go = new GameObject("Etiquette");
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = "Sommet";
            tmp.fontSize = 18;
            tmp.alignment = TextAlignmentOptions.Bottom;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.outlineWidth = 0.2f;
            tmp.outlineColor = new Color32(0, 0, 0, 200);
            tmp.rectTransform.sizeDelta = new Vector2(40, 6);
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab.GetComponent<TextMeshPro>();
        }

        static Gradient AltitudeGradient()
        {
            var g = new Gradient();
            g.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(0.30f, 0.45f, 0.25f), 0.00f), // prairies, forêts
                    new GradientColorKey(new Color(0.35f, 0.42f, 0.24f), 0.45f),
                    new GradientColorKey(new Color(0.55f, 0.50f, 0.38f), 0.75f), // pâturages d'altitude
                    new GradientColorKey(new Color(0.85f, 0.85f, 0.82f), 1.00f), // calcaire, sommets
                },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 1) });
            return g;
        }

        static void AddToBuildSettings(string path)
        {
            var scenes = new System.Collections.Generic.List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (scenes.Exists(s => s.path == path)) return;
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
