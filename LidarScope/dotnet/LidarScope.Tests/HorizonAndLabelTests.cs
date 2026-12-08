using System;
using System.Linq;
using LidarScope.Geo;
using LidarScope.Horizon;
using LidarScope.Labels;
using LidarScope.Terrain;
using Xunit;

public class HorizonAndLabelTests
{
    /// <summary>Plaine à 500 m avec un mur de 600 m d'altitude à 3 km à l'est.</summary>
    static HeightGrid PlainWithEastWall()
    {
        var g = new HeightGrid(0, 0, 10, 1000, 1000);
        for (int r = 0; r < g.Rows; r++) for (int c = 0; c < g.Cols; c++)
            g[c, r] = c >= 800 && c < 810 ? 600f : 500f;
        return g;
    }

    [Fact]
    public void Horizon_SeesWallAtCorrectAngle()
    {
        var g = PlainWithEastWall();
        var hc = new HorizonComputer(new SingleGrid(g)) { MaxDistance = 4500 };
        var p = hc.Compute(5000, 5000, 360, parallel: false);
        double expected = GeoMath.ElevationAngle(501.6, 600, 3000) * GeoMath.Deg; // œil à 1,6 m
        Assert.InRange(p.ElevationAt(90), expected - 0.08, expected + 0.08);
        Assert.InRange(p.Distance[90], 2990, 3110);
        Assert.True(p.ElevationAt(270) < 0); // vers l'ouest : plaine, horizon sous l'œil
    }

    [Fact]
    public void Labels_PeakBehindWallIsHidden_PeakInFrontVisible()
    {
        var g = PlainWithEastWall();
        var solver = new LabelSolver(new SingleGrid(g));
        var hidden = new PlaceName { Kind = PlaceKind.Peak, Name = "Caché", X = 9000, Y = 5000, Z = 620 };
        var visible = new PlaceName { Kind = PlaceKind.Peak, Name = "Visible", X = 9000, Y = 5000, Z = 900 };
        var near = new PlaceName { Kind = PlaceKind.Village, Name = "Village", X = 5000, Y = 7000 };
        var res = solver.Solve(5000, 5000, 501.6, new[] { hidden, visible, near });
        var names = res.Select(r => r.Place.Name).ToList();
        Assert.DoesNotContain("Caché", names);
        Assert.Contains("Visible", names);
        Assert.Contains("Village", names);
        var v = res.First(r => r.Place.Name == "Visible");
        Assert.InRange(v.AzimuthDeg, 89.9, 90.1);
    }

    [Fact]
    public void Declutter_KeepsBestAndSeparates()
    {
        var a = new VisibleLabel { AzimuthDeg = 10, Score = 3, Place = new PlaceName { Name = "a" } };
        var b = new VisibleLabel { AzimuthDeg = 11, Score = 2, Place = new PlaceName { Name = "b" } };
        var c = new VisibleLabel { AzimuthDeg = 359.5, Score = 1, Place = new PlaceName { Name = "c" } };
        var kept = LabelDeclutter.Declutter(new[] { a, b, c }.ToList(), 2.0, 10);
        Assert.Equal(new[] { "a", "c" }, kept.Select(k => k.Place.Name));
    }

    [Fact]
    public void MultiResolution_PrefersFineNearAndFallsBack()
    {
        var fine = new HeightGrid(0, 0, 1, 100, 100); for (int i = 0; i < fine.Values.Length; i++) fine.Values[i] = 10;
        var coarse = new HeightGrid(-1000, -1000, 25, 200, 200); for (int i = 0; i < coarse.Values.Length; i++) coarse.Values[i] = 20;
        var t = new MultiResolutionTerrain();
        t.Add(0, fine); t.Add(2, coarse);
        Assert.Equal(10, t.Height(50, 50, 10));
        Assert.Equal(20, t.Height(50, 50, 20000));       // loin → grossier
        Assert.Equal(20, t.Height(500, 500, 10));        // proche mais hors dalle fine → repli
    }

    sealed class SingleGrid : ITerrainSampler
    {
        readonly HeightGrid _g; public SingleGrid(HeightGrid g) { _g = g; }
        public float Height(double x, double y, double d) { return _g.Sample(x, y); }
    }
}
