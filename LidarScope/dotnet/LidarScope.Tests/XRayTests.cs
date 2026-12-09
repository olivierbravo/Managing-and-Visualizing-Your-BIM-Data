using LidarScope.Synthetic;
using LidarScope.Testing;
using LidarScope.XRay;
using Xunit;

public class XRayTests
{
    [Fact]
    public void LocalRelief_RevealsKilnRoadAndWall()
    {
        double cx = SyntheticTerrain.CenterX, cy = SyntheticTerrain.CenterY;
        var g = SyntheticTerrain.GridWithRemains(cx, cy, 100); // marge > 2 × 12 m autour des vestiges testés
        var lrm = ReliefVisualizer.LocalReliefModel(g, 12, 1.0);
        int Px(double lx, double ly) => (int)(ly + 100) * g.Cols + (int)(lx + 100);

        Assert.True(lrm[Px(-60, 40)] > 145, "plateforme de charbonnière en bosse");
        Assert.True(lrm[Px(-34, -1.9)] < 100, "chemin creux en creux");          // ly = 0.35*lx + 10
        Assert.True(lrm[Px(-20, 20)] > 150, "muret en bosse");
        Assert.InRange(lrm[Px(80, -80)], 108, 148); // sol sans vestige : proche de 128

        var rgba = ReliefVisualizer.XRayComposite(g);
        Assert.Equal(g.Cols * g.Rows * 4, rgba.Length);
        Assert.True(rgba[4 * Px(-20, 20) + 3] > rgba[4 * Px(80, -80) + 3], "les vestiges sont plus opaques");
    }

    [Fact]
    public void Hillshade_FlatIsSunSine()
    {
        var g = new LidarScope.Terrain.HeightGrid(0, 0, 1, 10, 10);
        var hs = ReliefVisualizer.Hillshade(g, 315, 30);
        Assert.InRange(hs[55], 126, 128); // sin(30°) * 255 = 127,5
    }
}
