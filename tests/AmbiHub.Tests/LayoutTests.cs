using AmbiHub.Core;
using Xunit;

namespace AmbiHub.Tests;

public class LayoutTests
{
    // Лента по умолчанию: 146 диодов, старт в нижнем правом углу, по часовой стрелке (если смотреть на экран).
    private static LedZone[] Default() => LedGeometry.BuildPerimeter(new PerimeterLayout(), 146);

    [Fact]
    public void DefaultLayoutHas146Leds() => Assert.Equal(146, new PerimeterLayout().Total);

    [Fact]
    public void ClockwiseFromBottomRight()
    {
        var z = Default();
        Assert.Equal(Side.Bottom, z[0].Side);
        Assert.True(z[0].X > 0.97, "первый диод — правый край низа");
        Assert.True(z[50].X < 0.02, "51-й — левый край низа");
        Assert.Equal(Side.Left, z[51].Side);
        Assert.True(z[51].Y > 0.9, "дальше вверх по левой стороне");
        Assert.Equal(Side.Top, z[73].Side);
        Assert.True(z[73].X < 0.02, "верх слева направо");
        Assert.Equal(Side.Right, z[124].Side);
        Assert.True(z[145].Y > 0.95, "последний — низ правой стороны");
    }

    [Fact]
    public void CounterClockwiseFromBottomRight()
    {
        var z = LedGeometry.BuildPerimeter(new PerimeterLayout { Clockwise = false }, 146);
        Assert.Equal(Side.Right, z[0].Side);
        Assert.True(z[0].Y > 0.95);
        Assert.Equal(Side.Bottom, z[145].Side);
        Assert.True(z[145].X > 0.97);
    }

    [Fact]
    public void ClockwiseFromBottomLeftGoesUp()
    {
        var z = LedGeometry.BuildPerimeter(new PerimeterLayout { Start = StartCorner.BottomLeft }, 146);
        Assert.Equal(Side.Left, z[0].Side);
        Assert.True(z[0].Y > 0.9);
    }

    [Fact]
    public void OffsetShiftsStart()
    {
        var plain = Default();
        var shifted = LedGeometry.BuildPerimeter(new PerimeterLayout { Offset = 2 }, 146);
        Assert.Equal(plain[0], shifted[2]);
        Assert.Equal(plain[144], shifted[0]);
    }

    [Theory]
    [InlineData(146, 3440.0 / 1440, 51, 22)]
    [InlineData(60, 16.0 / 9, 19, 11)]
    public void DistributeByAspect(int total, double aspect, int horizontal, int vertical)
    {
        var (top, right, bottom, left) = LedGeometry.Distribute(total, aspect);
        Assert.Equal(total, top + right + bottom + left);
        Assert.Equal(horizontal, bottom);
        Assert.Equal(vertical, left);
        Assert.Equal(right, left);
    }

    [Fact]
    public void DistributeOddCountKeepsTotal()
    {
        var (top, right, bottom, left) = LedGeometry.Distribute(61, 16.0 / 9);
        Assert.Equal(61, top + right + bottom + left);
    }
}
