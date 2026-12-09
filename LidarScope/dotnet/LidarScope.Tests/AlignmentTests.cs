using System;
using LidarScope.Alignment;
using LidarScope.Horizon;
using LidarScope.Terrain;
using LidarScope.Synthetic;
using LidarScope.Testing;
using Xunit;
using Xunit.Abstractions;

public class AlignmentTests
{
    readonly ITestOutputHelper _out;
    public AlignmentTests(ITestOutputHelper o) { _out = o; }

    static MultiResolutionTerrain BuildTerrain()
    {
        var t = new MultiResolutionTerrain();
        t.Add(1, SyntheticTerrain.Grid(SyntheticTerrain.SummitX, SyntheticTerrain.SummitY, 4000, 10));
        t.Add(1, SyntheticTerrain.Grid(SyntheticTerrain.CenterX, SyntheticTerrain.CenterY, 4000, 10));
        t.Add(2, SyntheticTerrain.Grid(SyntheticTerrain.CenterX, SyntheticTerrain.CenterY, 50000, 50));
        return t;
    }
    static readonly Lazy<MultiResolutionTerrain> Terrain = new Lazy<MultiResolutionTerrain>(BuildTerrain);

    /// <summary>Vue depuis le point culminant : le cas d'usage réel (un belvédère).</summary>
    static readonly Lazy<HorizonProfile> Profile = new Lazy<HorizonProfile>(() =>
        new HorizonComputer(Terrain.Value) { MaxDistance = 35000 }
            .Compute(SyntheticTerrain.SummitX, SyntheticTerrain.SummitY, 3600, parallel: false));

    /// <summary>Vue à flanc de coteau : à l'est, l'horizon est la pente à 50 m.</summary>
    static readonly Lazy<HorizonProfile> HillsideProfile = new Lazy<HorizonProfile>(() =>
        new HorizonComputer(Terrain.Value) { MaxDistance = 35000 }
            .Compute(SyntheticTerrain.CenterX, SyntheticTerrain.CenterY, 3600, parallel: false));

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(37.0, 12.0, -7.0)]
    [InlineData(250.0, -20.0, 15.0)]
    public void CameraModel_RoundTrip(double yaw, double pitch, double roll)
    {
        var cam = CameraModel.FromHorizontalFov(640, 480, 65);
        cam.YawDeg = yaw; cam.PitchDeg = pitch; cam.RollDeg = roll;
        foreach (var (u, v) in new[] { (320.0, 240.0), (10.0, 20.0), (600.0, 400.0) })
        {
            cam.PixelToAzEl(u, v, out double az, out double el);
            Assert.True(cam.AzElToPixel(az, el, out double u2, out double v2));
            Assert.InRange(u2 - u, -1e-6, 1e-6);
            Assert.InRange(v2 - v, -1e-6, 1e-6);
        }
        cam.PixelToAzEl(320, 240, out double caz, out double cel);
        Assert.InRange(LidarScope.Geo.GeoMath.WrapDeg180(caz - yaw), -1e-9, 1e-9);
        Assert.InRange(cel - pitch, -1e-9, 1e-9);
    }

    [Fact]
    public void Detector_FindsRenderedHorizon()
    {
        var cam = CameraModel.FromHorizontalFov(320, 240, 60);
        cam.YawDeg = 140; cam.PitchDeg = 0;
        var img = SyntheticCamera.Render(cam, Profile.Value);
        var det = new ImageHorizonDetector().Detect(img, cam.Width, cam.Height);
        int ok = 0, total = 0;
        for (int c = 0; c < cam.Width; c++)
        {
            cam.PixelToAzEl(c + 0.5, 0, out double az, out _);
            double el = Profile.Value.ElevationAt(az);
            cam.AzElToPixel(az, el, out _, out double v);
            if (v < 5 || v > cam.Height - 5) continue;
            total++;
            if (det.RowPerColumn[c] >= 0 && Math.Abs(det.RowPerColumn[c] - v) <= 2.5) ok++;
        }
        _out.WriteLine($"{ok}/{total} colonnes à ±2,5 px");
        Assert.True(total > 200);
        Assert.True(ok > 0.9 * total);
    }

    [Theory]
    // Erreurs de tangage réalistes pour la gravité ARCore/ARKit (quelques dixièmes de degré)
    [InlineData(60.0, 8.0, 0.3, 0.0)]
    [InlineData(100.0, -11.0, -0.2, 0.0)]
    [InlineData(130.0, 6.0, 0.1, 0.4)]   // avec des sapins devant
    [InlineData(160.0, -4.0, 0.3, 0.4)]
    [InlineData(120.0, 13.0, -0.3, 0.2)]
    public void Aligner_RecoversCompassError(double trueYaw, double compassError, double pitchError, double trees)
    {
        var truth = CameraModel.FromHorizontalFov(320, 240, 60);
        truth.YawDeg = trueYaw; truth.PitchDeg = 1;
        var img = SyntheticCamera.Render(truth, Profile.Value, seed: 7, treeRatio: trees);
        var det = new ImageHorizonDetector().Detect(img, truth.Width, truth.Height);

        var believed = truth;
        believed.YawDeg = trueYaw + compassError;
        believed.PitchDeg = truth.PitchDeg + pitchError;
        var res = new HorizonAligner().Align(det, believed, Profile.Value);
        _out.WriteLine(res.ToString());

        Assert.True(res.IsReliable);
        Assert.InRange(res.YawOffsetDeg + compassError, -0.25, 0.25);
        Assert.InRange(res.PitchOffsetDeg + pitchError, -0.25, 0.25);
    }

    [Fact]
    public void Aligner_FreePitch_RecoversLargePitchError()
    {
        var truth = CameraModel.FromHorizontalFov(320, 240, 60);
        truth.YawDeg = 140; truth.PitchDeg = 1;
        var det = new ImageHorizonDetector().Detect(SyntheticCamera.Render(truth, Profile.Value), 320, 240);
        var believed = truth; believed.YawDeg += 8; believed.PitchDeg += 1.5;
        var res = new HorizonAligner { PitchPriorSigmaDeg = 100 }.Align(det, believed, Profile.Value);
        _out.WriteLine(res.ToString());
        Assert.True(res.IsReliable);
        Assert.InRange(res.YawOffsetDeg + 8, -0.25, 0.25);
        Assert.InRange(res.PitchOffsetDeg + 1.5, -0.25, 0.25);
    }

    [Fact]
    public void Aligner_RejectsNearbyHillsideHorizon()
    {
        var truth = CameraModel.FromHorizontalFov(320, 240, 60);
        truth.YawDeg = 110; truth.PitchDeg = 8;
        var det = new ImageHorizonDetector().Detect(SyntheticCamera.Render(truth, HillsideProfile.Value), 320, 240);
        var believed = truth; believed.YawDeg += 6;
        var res = new HorizonAligner().Align(det, believed, HillsideProfile.Value);
        _out.WriteLine(res.ToString());
        Assert.False(res.IsReliable);
    }

    [Fact]
    public void Aligner_RejectsFlatHorizon()
    {
        var flat = new HorizonProfile(3600);
        for (int i = 0; i < flat.Count; i++) flat.ElevationDeg[i] = 0.5f;
        var az = new double[100]; var el = new double[100];
        for (int i = 0; i < 100; i++) { az[i] = 10 + i * 0.5; el[i] = 0.5; }
        Assert.False(new HorizonAligner().Align(az, el, flat).IsReliable);
    }

    [Fact]
    public void HeadingFilter_ConvergesWithHorizonFixes()
    {
        var f = new HeadingFilter();
        var rng = new Random(5);
        double trueOffset = 123.4, lon = 6.0;
        double conv = LidarScope.Geo.Lambert93.MeridianConvergenceDeg(lon);
        for (int k = 0; k < 50; k++)
        {
            double arYaw = rng.NextDouble() * 360;
            double compassTrue = trueOffset + arYaw + conv + (rng.NextDouble() * 2 - 1) * 10;
            f.Predict(0.1);
            f.AddCompass(compassTrue, arYaw, lon);
        }
        Assert.InRange(LidarScope.Geo.GeoMath.WrapDeg180(f.OffsetDeg - trueOffset), -6, 6);
        Assert.InRange(f.SigmaDeg, 2.0, 3.0); // le compas seul ne descend pas sous son plancher

        for (int k = 0; k < 5; k++)
        {
            double err = LidarScope.Geo.GeoMath.WrapDeg180(trueOffset - f.OffsetDeg);
            f.AddHorizonFix(new AlignmentResult { YawOffsetDeg = err + 0.05, IsReliable = true, InlierRatio = 0.9 });
        }
        Assert.InRange(LidarScope.Geo.GeoMath.WrapDeg180(f.OffsetDeg - trueOffset), -0.2, 0.2);
        Assert.True(f.SigmaDeg < 0.3);

        // Une fois calé sur l'horizon, le compas (biaisé) est ignoré…
        double before = f.OffsetDeg;
        for (int k = 0; k < 1000; k++) f.AddCompass(trueOffset + 7 + conv, 0, lon);
        Assert.Equal(before, f.OffsetDeg);
        // … jusqu'à ce qu'une longue dérive sans calage fasse remonter l'incertitude
        f.Predict(3600);
        f.AddCompass(trueOffset + 7 + conv, 0, lon);
        Assert.NotEqual(before, f.OffsetDeg);
    }
}
