using System;
using System.IO;
using LidarScope.Geo;
using LidarScope.Terrain;
using Xunit;

public class GeoTests
{
    // Valeurs de référence calculées avec pyproj (EPSG:4326 → EPSG:2154)
    [Theory]
    [InlineData(46.5, 6.0, 930013.9113782104, 6604369.954307859)]
    [InlineData(46.5, 3.0, 700000.0, 6600000.0)]
    [InlineData(46.4008, 5.9017, 922885.3187684657, 6593079.109377447)]
    [InlineData(48.8566, 2.3522, 652469.0227091359, 6862035.259420079)]
    public void Lambert93_MatchesPyproj(double lat, double lon, double ex, double ey)
    {
        Lambert93.FromWgs84(lat, lon, out double x, out double y);
        Assert.InRange(x - ex, -0.01, 0.01);
        Assert.InRange(y - ey, -0.01, 0.01);
        Lambert93.ToWgs84(x, y, out double lat2, out double lon2);
        Assert.InRange(lat2 - lat, -1e-9, 1e-9);
        Assert.InRange(lon2 - lon, -1e-9, 1e-9);
    }

    [Fact]
    public void MeridianConvergence_MatchesPyproj()
    {
        // pyproj : le nord vrai à 6° E a un azimut grille de −2,1768°
        Assert.InRange(Lambert93.MeridianConvergenceDeg(6.0), 2.176, 2.178);
    }

    [Fact]
    public void CurvatureDrop_10km_IsAbout6_8m()
    {
        Assert.InRange(GeoMath.CurvatureDrop(10000), 6.7, 6.9);
    }

    [Fact]
    public void Bilinear_IsExactOnPlane()
    {
        var g = new HeightGrid(1000, 2000, 2, 10, 10);
        for (int r = 0; r < 10; r++) for (int c = 0; c < 10; c++)
            g[c, r] = (float)(3 * (1000 + (c + 0.5) * 2) + 0.5 * (2000 + (r + 0.5) * 2) - 3000);
        double x = 1007.3, y = 2011.9;
        Assert.InRange(g.Sample(x, y) - (3 * x + 0.5 * y - 3000), -0.01, 0.01);
        Assert.True(float.IsNaN(g.Sample(999, 2005)));
    }

    [Fact]
    public void TileFile_RoundTrip()
    {
        var g = new HeightGrid(925000, 6595000, 1, 50, 40);
        var rnd = new Random(3);
        for (int i = 0; i < g.Values.Length; i++) g.Values[i] = 600 + (float)rnd.NextDouble() * 800;
        g.Values[17] = float.NaN;
        var ms = new MemoryStream();
        TileFile.WriteInt16(ms, g);
        ms.Position = 0;
        var back = TileFile.Read(ms);
        Assert.Equal(g.Cols, back.Cols);
        Assert.Equal(g.Rows, back.Rows);
        Assert.Equal(g.OriginX, back.OriginX);
        Assert.True(float.IsNaN(back.Values[17]));
        for (int i = 0; i < g.Values.Length; i++)
            if (i != 17) Assert.InRange(back.Values[i] - g.Values[i], -0.051, 0.051);
    }
}

public class CrossLanguageTests
{
    [Fact]
    public void ReadsTileWrittenByPythonPipeline()
    {
        var path = System.IO.Path.Combine(System.AppContext.BaseDirectory, "fixtures", "python_fixture.ltile");
        var g = TileFile.Read(path);
        Assert.Equal(4, g.Cols);
        Assert.Equal(3, g.Rows);
        Assert.Equal(925000.0, g.OriginX);
        Assert.Equal(600.0f, g[0, 0], 3);      // ligne 0 = sud
        Assert.Equal(611.5f, g[3, 1], 3);
        Assert.True(float.IsNaN(g[1, 1]));
        Assert.Equal(1234.5f, g[3, 2], 3);
    }
}
