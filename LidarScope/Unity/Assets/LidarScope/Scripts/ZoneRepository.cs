using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using LidarScope.Labels;
using LidarScope.Terrain;
using UnityEngine;
using UnityEngine.Networking;

namespace LidarScope.UnityApp
{
    [Serializable] public class ZoneFile { public string path; public long bytes; public string sha256; }
    [Serializable] public class ZoneManifest { public string id; public int format; public double[] bbox; public long total_bytes; public ZoneFile[] files; public string[] attribution; }

    /// <summary>
    /// Paquets hors ligne de 10 × 10 km (produits par pipeline/build_zone.py).
    ///  - Téléchargement fichier par fichier d'après manifest.json, avec vérification SHA-256 :
    ///    une coupure réseau en montagne ne fait reprendre que les fichiers manquants.
    ///  - Chargement : 25 m et 5 m d'un bloc, dalles 1 m en continu autour de l'observateur.
    /// </summary>
    public sealed class ZoneRepository : MonoBehaviour
    {
        public string serverBaseUrl = "https://exemple.invalid/lidarscope/zones/"; // à remplacer
        public float nearTileRadius = 1600f; // m : dalles 1 m gardées en mémoire (≈ 16 dalles, 64 Mo)

        public string Root { get { return Path.Combine(Application.persistentDataPath, "zones"); } }
        /// <summary>Zones livrées avec le projet (Assets/StreamingAssets/Zones), lues directement sur PC.
        /// Sur Android, StreamingAssets est dans l'APK : il faudra les copier dans Root au premier lancement.</summary>
        public string BundledRoot { get { return Path.Combine(Application.streamingAssetsPath, "Zones"); } }

        /// <summary>Dossier d'une zone installée : téléchargée en priorité, sinon livrée avec le projet.</summary>
        public string ZoneDir(string zoneId)
        {
            string d = Path.Combine(Root, zoneId);
            if (File.Exists(Path.Combine(d, "manifest.json"))) return d;
            string b = Path.Combine(BundledRoot, zoneId);
            return File.Exists(Path.Combine(b, "manifest.json")) ? b : d;
        }
        public float DownloadProgress { get; private set; }

        readonly Dictionary<string, HeightGrid> _loadedNear = new Dictionary<string, HeightGrid>();
        readonly Dictionary<string, HeightGrid> _loadedXRay = new Dictionary<string, HeightGrid>();

        public static string ZoneIdFor(double x, double y)
        {
            long zx = (long)Math.Floor(x / 10000) * 10, zy = (long)Math.Floor(y / 10000) * 10;
            return string.Format("zone_{0:0000}_{1:0000}", zx, zy);
        }

        public bool IsInstalled(string zoneId) { return File.Exists(Path.Combine(ZoneDir(zoneId), "manifest.json")); }

        public IEnumerator Download(string zoneId, Action<bool, string> done)
        {
            string dir = Path.Combine(Root, zoneId);
            Directory.CreateDirectory(dir);
            string baseUrl = serverBaseUrl.TrimEnd('/') + "/" + zoneId + "/";
            ZoneManifest manifest = null;
            using (var req = UnityWebRequest.Get(baseUrl + "manifest.json"))
            {
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { done(false, req.error); yield break; }
                manifest = JsonUtility.FromJson<ZoneManifest>(req.downloadHandler.text);
                File.WriteAllText(Path.Combine(dir, "manifest.json.part"), req.downloadHandler.text);
            }
            long received = 0;
            foreach (var f in manifest.files)
            {
                string local = Path.Combine(dir, f.path);
                if (File.Exists(local) && Sha256(local) == f.sha256) { received += f.bytes; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(local));
                using (var req = new UnityWebRequest(baseUrl + f.path, UnityWebRequest.kHttpVerbGET))
                {
                    req.downloadHandler = new DownloadHandlerFile(local + ".part") { removeFileOnAbort = true };
                    var op = req.SendWebRequest();
                    while (!op.isDone) { DownloadProgress = (received + (long)(req.downloadedBytes)) / (float)Math.Max(1, manifest.total_bytes); yield return null; }
                    if (req.result != UnityWebRequest.Result.Success) { done(false, f.path + " : " + req.error); yield break; }
                }
                if (Sha256(local + ".part") != f.sha256) { File.Delete(local + ".part"); done(false, f.path + " : empreinte invalide"); yield break; }
                if (File.Exists(local)) File.Delete(local);
                File.Move(local + ".part", local);
                received += f.bytes;
            }
            // Le manifeste n'est installé qu'en dernier : zone complète = manifeste présent.
            string m = Path.Combine(dir, "manifest.json");
            if (File.Exists(m)) File.Delete(m);
            File.Move(m + ".part", m);
            DownloadProgress = 1;
            done(true, null);
        }

        static string Sha256(string path)
        {
            using (var sha = SHA256.Create())
            using (var fs = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Charge les niveaux 5 m et 25 m et les toponymes d'une zone.</summary>
        public List<PlaceName> LoadZone(string zoneId, MultiResolutionTerrain terrain)
        {
            string dir = ZoneDir(zoneId);
            Debug.Log("LidarScope : zone " + zoneId + " chargée depuis " + dir);
            terrain.Clear(1); terrain.Clear(2); terrain.Clear(0);
            _loadedNear.Clear(); _loadedXRay.Clear();
            string f5 = Path.Combine(dir, "mnt_5m", "zone.ltile"), f25 = Path.Combine(dir, "mnt_25m", "region.ltile");
            if (File.Exists(f5)) terrain.Add(1, TileFile.Read(f5));
            if (File.Exists(f25)) terrain.Add(2, TileFile.Read(f25));
            string names = Path.Combine(dir, "names.tsv");
            if (!File.Exists(names)) return new List<PlaceName>();
            using (var r = new StreamReader(names)) return PlaceName.ReadTsv(r);
        }

        /// <summary>Met à jour les dalles 1 m (MNS) autour de (x, y). Renvoie true si quelque chose a changé.</summary>
        public bool StreamNearTiles(string zoneId, MultiResolutionTerrain terrain, double x, double y)
        {
            return Stream(zoneId, "mns_1m", _loadedNear, x, y, nearTileRadius, g => terrain.Add(0, g), g => terrain.Remove(0, g));
        }

        /// <summary>Dalles « rayons X » (relief local 8 bits) qui recouvrent un rayon donné.</summary>
        public List<HeightGrid> XRayTilesAround(string zoneId, double x, double y, float radius)
        {
            Stream(zoneId, "xray_1m", _loadedXRay, x, y, radius + 1000, null, null);
            var list = new List<HeightGrid>();
            foreach (var g in _loadedXRay.Values)
                if (g.MaxX > x - radius && g.OriginX < x + radius && g.MaxY > y - radius && g.OriginY < y + radius) list.Add(g);
            return list;
        }

        bool Stream(string zoneId, string layer, Dictionary<string, HeightGrid> cache, double x, double y, float radius,
                    Action<HeightGrid> onAdd, Action<HeightGrid> onRemove)
        {
            bool changed = false;
            var wanted = new HashSet<string>();
            for (long ty = (long)Math.Floor((y - radius) / 1000) * 1000; ty < y + radius; ty += 1000)
            for (long tx = (long)Math.Floor((x - radius) / 1000) * 1000; tx < x + radius; tx += 1000)
            {
                // Une dalle peut appartenir à la zone voisine si elle est installée
                string z = ZoneIdFor(tx + 1, ty + 1);
                string file = Path.Combine(ZoneDir(z), layer, string.Format("{0:0000}_{1:0000}.ltile", tx / 1000, ty / 1000));
                wanted.Add(file);
                if (cache.ContainsKey(file) || !File.Exists(file)) continue;
                var g = TileFile.Read(file);
                cache[file] = g;
                if (onAdd != null) onAdd(g);
                changed = true;
            }
            var stale = new List<string>();
            foreach (var k in cache.Keys) if (!wanted.Contains(k)) stale.Add(k);
            foreach (var k in stale) { if (onRemove != null) onRemove(cache[k]); cache.Remove(k); changed = true; }
            return changed;
        }
    }
}
