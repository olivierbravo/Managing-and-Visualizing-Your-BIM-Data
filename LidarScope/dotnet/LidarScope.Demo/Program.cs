using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using LidarScope.Alignment;
using LidarScope.Horizon;
using LidarScope.Labels;
using LidarScope.Terrain;
using LidarScope.Synthetic;
using LidarScope.Testing;
using LidarScope.XRay;

// Démo de l'étape 1 (panorama et noms) et de l'étape 3 (rayons X), sur relief de synthèse
// ou sur une zone produite par le pipeline :
//   dotnet run -- [dossier_sortie] [--zone dossier_zone --at X Y]
var inv = CultureInfo.InvariantCulture;
string outDir = args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "demo-output";
Directory.CreateDirectory(outDir);

MultiResolutionTerrain terrain;
System.Collections.Generic.List<PlaceName> places;
double x, y;
int zi = Array.IndexOf(args, "--zone");
if (zi >= 0)
{
    var zone = args[zi + 1];
    int ai = Array.IndexOf(args, "--at");
    x = double.Parse(args[ai + 1], inv); y = double.Parse(args[ai + 2], inv);
    terrain = new MultiResolutionTerrain();
    foreach (var (dir, level) in new[] { ("mns_1m", 0), ("mnt_5m", 1), ("mnt_25m", 2) })
    {
        var p = Path.Combine(zone, dir);
        if (!Directory.Exists(p)) continue;
        foreach (var f in Directory.GetFiles(p, "*.ltile")) terrain.Add(level, TileFile.Read(f));
    }
    using var r = new StreamReader(Path.Combine(zone, "names.tsv"));
    places = PlaceName.ReadTsv(r);
}
else
{
    Console.WriteLine("Relief de synthèse « façon Jura » (aucun téléchargement)…");
    x = SyntheticTerrain.SummitX; y = SyntheticTerrain.SummitY;
    terrain = new MultiResolutionTerrain();
    terrain.Add(1, SyntheticTerrain.Grid(x, y, 4000, 10));
    terrain.Add(2, SyntheticTerrain.Grid(SyntheticTerrain.CenterX, SyntheticTerrain.CenterY, 50000, 50));
    places = SyntheticTerrain.Places();
}

var sw = System.Diagnostics.Stopwatch.StartNew();
var hc = new HorizonComputer(terrain) { MaxDistance = 45000 };
double eyeZ = hc.EyeAltitude(terrain, x, y);
var profile = hc.Compute(x, y, 3600);
Console.WriteLine($"Horizon (3600 azimuts) calculé en {sw.ElapsedMilliseconds} ms, œil à {eyeZ:F1} m");

sw.Restart();
var labels = new LabelSolver(terrain).Solve(x, y, eyeZ, places);
var shown = LabelDeclutter.Declutter(labels, 2.5, 25);
Console.WriteLine($"{labels.Count}/{places.Count} toponymes visibles ({sw.ElapsedMilliseconds} ms) :");
foreach (var l in shown)
    Console.WriteLine($"  {l.Place.Name,-22} az {l.AzimuthDeg,6:F1}°  site {l.ElevationDeg,5:F2}°  {l.Distance / 1000,5:F1} km");

File.WriteAllText(Path.Combine(outDir, "panorama.svg"), PanoramaSvg(profile, shown));
Console.WriteLine($"→ {Path.Combine(outDir, "panorama.svg")}");

// Calage : photo simulée, compas faux de 9°
var truth = CameraModel.FromHorizontalFov(320, 240, 60);
truth.YawDeg = 140; truth.PitchDeg = 0;
var img = SyntheticCamera.Render(truth, profile, 3, 0.3);
var det = new ImageHorizonDetector().Detect(img, 320, 240);
var believed = truth; believed.YawDeg += 9;
var fix = new HorizonAligner().Align(det, believed, profile);
Console.WriteLine($"Calage horizon (compas faux de +9°) : {fix}");

// Rayons X : 200 × 200 m au 1 m avec vestiges de synthèse
var ground = SyntheticTerrain.GridWithRemains(SyntheticTerrain.CenterX, SyntheticTerrain.CenterY, 100);
Png.WriteGray(Path.Combine(outDir, "xray_hillshade_classique.png"), ground.Cols, ground.Rows, ReliefVisualizer.Hillshade(ground));
Png.WriteGray(Path.Combine(outDir, "xray_relief_local.png"), ground.Cols, ground.Rows, ReliefVisualizer.LocalReliefModel(ground, 12, 0.8));
Png.WriteRgba(Path.Combine(outDir, "xray_composite.png"), ground.Cols, ground.Rows, ReliefVisualizer.XRayComposite(ground));
Console.WriteLine($"→ images rayons X dans {outDir}/");

static string PanoramaSvg(HorizonProfile p, System.Collections.Generic.List<VisibleLabel> labels)
{
    var inv = CultureInfo.InvariantCulture;
    const double W = 3600, H = 560, pxPerDeg = 10, horizonY = 370, vScale = 40; // 4× d'exagération verticale
    double Y(double el) => horizonY - el * vScale;
    var sb = new StringBuilder();
    sb.Append($"<svg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 {W} {H}' font-family='sans-serif'>");
    sb.Append("<defs><linearGradient id='s' x1='0' y1='0' x2='0' y2='1'><stop offset='0' stop-color='#7fb2e5'/><stop offset='1' stop-color='#dceaf7'/></linearGradient></defs>");
    sb.Append($"<rect width='{W}' height='{H}' fill='url(#s)'/>");
    sb.Append("<path fill='#4a5d3a' stroke='#2b3622' stroke-width='2' d='M0," + H.ToString(inv));
    for (int i = 0; i <= p.Count; i++)
        sb.Append(string.Format(inv, " L{0:F1},{1:F1}", i * p.StepDeg * pxPerDeg, Y(p.ElevationDeg[i % p.Count])));
    sb.Append($" L{W},{H} Z'/>");
    string[] card = { "N", "NE", "E", "SE", "S", "SO", "O", "NO" };
    for (int k = 0; k < 8; k++)
        sb.Append(string.Format(inv, "<text x='{0}' y='{1}' fill='#fff' font-size='26' text-anchor='middle'>{2}</text>", k * 45 * pxPerDeg + (k == 0 ? 20 : 0), H - 15, card[k]));
    // Placement en rangées : chaque étiquette prend la première rangée libre (de gauche à droite)
    var rowEnd = new double[8];
    for (int k = 0; k < rowEnd.Length; k++) rowEnd[k] = double.MinValue;
    foreach (var l in labels.OrderBy(v => v.AzimuthDeg))
    {
        double lx = l.AzimuthDeg * pxPerDeg, ly = Y(l.ElevationDeg);
        double half = (l.Place.Name.Length * 10 + 60) / 2.0;
        int row = 0;
        while (row < rowEnd.Length - 1 && rowEnd[row] > lx - half) row++;
        rowEnd[row] = lx + half + 8;
        double ty = Math.Min(ly - 40, 60 + row * 26);
        sb.Append(string.Format(inv, "<line x1='{0:F1}' y1='{1:F1}' x2='{0:F1}' y2='{2:F1}' stroke='#222' stroke-width='1.5'/>", lx, ly, ty + 6));
        sb.Append(string.Format(inv, "<text x='{0:F1}' y='{1:F1}' font-size='20' text-anchor='middle' fill='#111'>{2} <tspan font-size='15' fill='#444'>{3:F1} km</tspan></text>",
            lx, ty, System.Security.SecurityElement.Escape(l.Place.Name), l.Distance / 1000));
    }
    sb.Append("<text x='10' y='28' font-size='20' fill='#123'>Horizon calculé, exagération verticale ×4</text></svg>");
    return sb.ToString();
}

static class Png
{
    public static void WriteGray(string path, int w, int h, byte[] px) => Write(path, w, h, px, 0, 1);
    public static void WriteRgba(string path, int w, int h, byte[] px) => Write(path, w, h, px, 6, 4);

    // Les grilles ont la ligne 0 au sud : on les retourne pour que le nord soit en haut.
    static void Write(string path, int w, int h, byte[] px, byte colorType, int bpp)
    {
        using var fs = File.Create(path);
        fs.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        var ihdr = new byte[13];
        BE(ihdr, 0, w); BE(ihdr, 4, h); ihdr[8] = 8; ihdr[9] = colorType;
        Chunk(fs, "IHDR", ihdr);
        var raw = new MemoryStream();
        for (int r = h - 1; r >= 0; r--) { raw.WriteByte(0); raw.Write(px, r * w * bpp, w * bpp); }
        var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Optimal, true)) { raw.Position = 0; raw.CopyTo(zs); }
        Chunk(fs, "IDAT", z.ToArray());
        Chunk(fs, "IEND", Array.Empty<byte>());
    }
    static void BE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
    static void Chunk(Stream s, string type, byte[] data)
    {
        var len = new byte[4]; BE(len, 0, data.Length); s.Write(len);
        var td = Encoding.ASCII.GetBytes(type).Concat(data).ToArray(); s.Write(td);
        var crc = new byte[4]; BE(crc, 0, (int)Crc(td)); s.Write(crc);
    }
    static uint Crc(byte[] d)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
        return ~c;
    }
}
