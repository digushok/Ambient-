using System.Diagnostics;
using AmbiHub.Capture;
using AmbiHub.Core;
using Xunit;

namespace AmbiHub.Tests;

public class AccentTests
{
    // Море (синее, большая часть кадра), светлое небо сверху и солнце — жёлтый круг около 2% кадра.
    private static readonly Frame Sea = Frames.Make((x, y) =>
    {
        double dx = x - 300, dy = y - 50;
        if (dx * dx + dy * dy < 22 * 22) return (255, 215, 40);
        return y < 40 ? (150, 190, 225) : (20, 70, 150);
    });

    private static RgbF Run(Frame f, AccentSettings s, AccentState st, int frames)
    {
        st.Ensure(1, s.Clusters);
        RgbF c = default;
        for (int i = 0; i < frames; i++) c = AccentColor.Sample(f, Frames.Whole, ContentBox.Full, s, st, 0, 1 / 60.0);
        return c;
    }

    [Fact]
    public void SunBeatsSea()
    {
        var c = Run(Sea, new AccentSettings(), new AccentState(), 300);
        Assert.True(c.R > 200 && c.G > 150 && c.B < 120, $"ожидался жёлтый, получен {c.ToHex()}");
        var avg = FrameSampler.Sample(Sea, Frames.Whole, ContentBox.Full, ZoneColorMethod.Average);
        Assert.True(avg.B > avg.R, "обычное среднее при этом синее");
    }

    [Fact]
    public void HighAreaWeightPrefersSea()
    {
        var c = Run(Sea, new AccentSettings { AreaWeight = 1.5 }, new AccentState(), 300);
        Assert.True(c.B > c.R, $"ожидался синий, получен {c.ToHex()}");
    }

    [Fact]
    public void GrayAndBlackFallBackToNeutral()
    {
        var gray = Frames.Make((x, _) => x < 215 ? (60, 60, 60) : (5, 5, 5));
        var c = Run(gray, new AccentSettings(), new AccentState(), 300);
        RgbF.ToHsv(c, out _, out var sat, out _);
        Assert.True(sat < 0.2 && c.Max < 60, $"ожидался тёмный нейтральный, получен {c.ToHex()}");
    }

    [Fact]
    public void SmallVividObjectWinsOverDullBackground()
    {
        var ui = Frames.Make((x, y) => x > 200 && x < 240 && y > 80 && y < 100 ? (255, 40, 200) : (70, 90, 80));
        var c = Run(ui, new AccentSettings(), new AccentState(), 120);
        Assert.True(c.R > 200 && c.B > 150, $"ожидался розовый, получен {c.ToHex()}");
    }

    [Fact]
    public void TransitionTakesConfiguredTime()
    {
        var s = new AccentSettings { Transition = 0.6 };
        var st = new AccentState();
        Run(Sea, s, st, 10);                                  // сейчас жёлтый
        var red = Frames.Make((_, _) => (230, 30, 30));
        var mid = Run(red, s, st, 12);                        // 0,2 с
        Assert.InRange(mid.G, 60, 180);
        var end = Run(red, s, st, 24);                        // всего 0,6 с
        Assert.True(end.R > 200 && end.G < 60, $"к концу перехода почти красный, получен {end.ToHex()}");
    }

    [Fact]
    public void NoJumpsBetweenEqualClusters()
    {
        var s = new AccentSettings();
        var st = new AccentState();
        RgbF? prev = null;
        int jumps = 0;
        for (int i = 0; i < 240; i++)
        {
            int jitter = i % 2 == 0 ? 0 : 3;
            var f = Frames.Make((x, _) => x < 215 + jitter ? (220, 40, 40) : (40, 40, 220));
            var c = Run(f, s, st, 1);
            if (i > 60 && prev is RgbF p && Math.Abs(p.R - c.R) + Math.Abs(p.B - c.B) > 8) jumps++;
            prev = c;
        }
        Assert.Equal(0, jumps);
    }

    [Fact]
    public void FastEnough()
    {
        var s = new AccentSettings();
        var zones = LedGeometry.BuildPerimeter(new PerimeterLayout(), 146);
        var st = new AccentState();
        st.Ensure(146, s.Clusters);
        for (int k = 0; k < 146; k++) AccentColor.Sample(Sea, zones[k], ContentBox.Full, s, st, k, 0.016);

        var sw = Stopwatch.StartNew();
        const int frames = 20;
        for (int i = 0; i < frames; i++)
            for (int k = 0; k < 146; k++) AccentColor.Sample(Sea, zones[k], ContentBox.Full, s, st, k, 0.016);
        double perFrame = sw.Elapsed.TotalMilliseconds / frames;
        // Требование — 20–30 мс на кадр; берём с запасом на медленные машины CI.
        Assert.True(perFrame < 30, $"146 зон: {perFrame:0.0} мс на кадр");
    }
}
