using System.Text.Json;
using System.Text.Json.Serialization;
using AmbiHub.Capture;
using AmbiHub.Core;
using Xunit;

namespace AmbiHub.Tests;

public class ColorTests
{
    private static readonly Frame RedBlue = Frames.Make((x, _) => x < 215 ? (255, 0, 0) : (0, 0, 255), noise: 0);

    [Fact]
    public void AverageOfHalves()
    {
        var c = FrameSampler.Sample(RedBlue, Frames.Whole, ContentBox.Full, ZoneColorMethod.Average);
        Assert.InRange(c.R, 126, 129);
        Assert.InRange(c.B, 126, 129);
    }

    [Fact]
    public void LeftZoneIsRed()
    {
        var c = FrameSampler.Sample(RedBlue, new LedZone(0, 0, 0.1, 1, Side.Left, 0, 0), ContentBox.Full, ZoneColorMethod.Average);
        Assert.True(c.R > 250 && c.B < 1);
    }

    [Fact]
    public void DominantPicksLargerArea()
    {
        var c = FrameSampler.Sample(RedBlue, new LedZone(0, 0, 0.7, 1, Side.Zone, 0, 0), ContentBox.Full, ZoneColorMethod.Dominant);
        Assert.True(c.R > 250 && c.B < 1);
    }

    [Fact]
    public void LetterboxDetected()
    {
        var f = Frames.Make((_, y) => y >= 30 && y < 150 ? (120, 120, 120) : (0, 0, 0), noise: 0);
        var box = FrameSampler.DetectLetterbox(f);
        Assert.InRange(box.Y, 0.16, 0.17);
        Assert.InRange(box.H, 0.66, 0.67);
        Assert.Equal(0, box.X);
    }

    [Fact]
    public void BlackFrameNotCropped() =>
        Assert.Equal(ContentBox.Full, FrameSampler.DetectLetterbox(new Frame(430, 180)));

    [Fact]
    public void PipelineIdentityAndBlackThreshold()
    {
        var cs = new ColorSettings { Brightness = 100, Saturation = 100, Gamma = 1, Smoothing = 0, BlackThreshold = 6 };
        var output = new Rgb8[2];
        ColorPipeline.Process(new[] { new RgbF(200, 100, 50), new RgbF(3, 3, 3) }, new RgbF[2], output, cs, true, 1f, 1f);
        Assert.Equal(new Rgb8(200, 100, 50), output[0]);
        Assert.Equal(new Rgb8(0, 0, 0), output[1]);
    }

    [Fact]
    public void WhiteBalanceAndBrightness()
    {
        var cs = new ColorSettings { Brightness = 50, Gamma = 1, WhiteB = 50 };
        var output = new Rgb8[1];
        ColorPipeline.Process(new[] { new RgbF(255, 255, 255) }, new RgbF[1], output, cs, false, 1f, 1f);
        Assert.Equal(new Rgb8(128, 128, 64), output[0]);
    }

    [Fact]
    public void HexAndHsvRoundTrip()
    {
        Assert.Equal("#FFB070", RgbF.FromHex("#FFB070").ToHex());
        RgbF.ToHsv(RgbF.FromHsv(0.6, 0.5, 0.8), out var h, out var s, out var v);
        Assert.InRange(h, 0.59, 0.61);
        Assert.InRange(s, 0.49, 0.51);
        Assert.InRange(v, 0.79, 0.81);
    }

    [Fact]
    public void SettingsJsonRoundTrip()
    {
        var opts = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var st = AppSettings.CreateDefault();
        st.Devices[0].Perimeter.Top = 49;
        st.Devices[1].Mode.Mode = LightMode.WledNative;
        st.Devices[1].ZoneMethod = ZoneColorMethod.Accent;
        st.Devices[1].Accent.AreaWeight = 0.5;
        var json = JsonSerializer.Serialize(st, opts);
        var back = JsonSerializer.Deserialize<AppSettings>(json, opts)!;
        Assert.Equal(49, back.Devices[0].Perimeter.Top);
        Assert.Equal(LightMode.WledNative, back.Devices[1].Mode.Mode);
        Assert.Equal(ZoneColorMethod.Accent, back.Devices[1].ZoneMethod);
        Assert.Equal(0.5, back.Devices[1].Accent.AreaWeight);
        Assert.DoesNotContain("KindTitle", json);
    }

    [Fact]
    public void OldSettingsWithoutAccentGetDefaults()
    {
        var opts = new JsonSerializerOptions { Converters = { new JsonStringEnumConverter() } };
        var back = JsonSerializer.Deserialize<DeviceConfig>("""{"Name":"Старая","ZoneMethod":"Vivid"}""", opts)!;
        Assert.Equal(ZoneColorMethod.Vivid, back.ZoneMethod);
        Assert.Equal(4, back.Accent.Clusters);
    }
}
