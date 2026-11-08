namespace AmbiHub.Core;

public enum Side { Top, Right, Bottom, Left, Zone }

/// <summary>Зона захвата одного диода (в долях экрана) и его положение на схеме.</summary>
public readonly record struct LedZone(double X, double Y, double W, double H, Side Side, double EdgeX, double EdgeY);

/// <summary>Строит зоны захвата для каждого диода по настройкам устройства.</summary>
public static class LedGeometry
{
    public static LedZone[] Build(DeviceConfig d)
    {
        int n = Math.Max(1, d.LedCount);
        if (d.Layout == ZoneLayout.SingleZone)
        {
            var z = d.Zone;
            var zone = new LedZone(z.X, z.Y, z.W, z.H, Side.Zone, z.X + z.W / 2, z.Y + z.H / 2);
            return Enumerable.Repeat(zone, n).ToArray();
        }
        return BuildPerimeter(d.Perimeter, n);
    }

    public static LedZone[] BuildPerimeter(PerimeterLayout p, int ledCount)
    {
        double depth = Math.Clamp(p.Depth, 1, 50) / 100.0;
        double margin = Math.Clamp(p.Margin, 0, 30) / 100.0;
        int top = Math.Max(0, p.Top), right = Math.Max(0, p.Right), bottom = Math.Max(0, p.Bottom), left = Math.Max(0, p.Left);

        // Базовый порядок: по часовой стрелке (если смотреть на экран) от левого верхнего угла.
        var cw = new List<LedZone>(top + right + bottom + left);
        double inner = 1 - 2 * margin;
        for (int i = 0; i < top; i++)
        {
            double a = margin + inner * i / top, b = inner / top;
            cw.Add(new LedZone(a, margin, b, depth, Side.Top, a + b / 2, 0));
        }
        for (int i = 0; i < right; i++)
        {
            double a = margin + inner * i / right, b = inner / right;
            cw.Add(new LedZone(1 - margin - depth, a, depth, b, Side.Right, 1, a + b / 2));
        }
        for (int i = 0; i < bottom; i++)
        {
            double a = 1 - margin - inner * (i + 1) / bottom, b = inner / bottom;
            cw.Add(new LedZone(a, 1 - margin - depth, b, depth, Side.Bottom, a + b / 2, 1));
        }
        for (int i = 0; i < left; i++)
        {
            double a = 1 - margin - inner * (i + 1) / left, b = inner / left;
            cw.Add(new LedZone(margin, a, depth, b, Side.Left, 0, a + b / 2));
        }

        int total = cw.Count;
        var result = new LedZone[Math.Max(1, ledCount)];
        if (total == 0) return result;

        int startIdx = p.Start switch
        {
            StartCorner.TopLeft => 0,
            StartCorner.TopRight => top,
            StartCorner.BottomRight => top + right,
            _ => top + right + bottom,
        };

        var ordered = new LedZone[total];
        for (int k = 0; k < total; k++)
            ordered[k] = cw[Mod(p.Clockwise ? startIdx + k : startIdx - 1 - k, total)];

        // Сдвиг начала (если первый диод физически не в углу).
        for (int i = 0; i < result.Length; i++)
            result[i] = ordered[Mod(i - p.Offset, total)];
        return result;
    }

    /// <summary>Подбирает число диодов по сторонам пропорционально соотношению сторон экрана.</summary>
    public static (int top, int right, int bottom, int left) Distribute(int total, double aspect)
    {
        if (total < 4) return (total, 0, 0, 0);
        double half = total / 2.0;
        int horiz = (int)Math.Round(half * aspect / (aspect + 1));
        horiz = Math.Clamp(horiz, 1, (int)half - 1);
        int vert = total / 2 - horiz;
        int extra = total - 2 * (horiz + vert);   // 0 или 1 при нечётном числе
        return (horiz + extra, vert, horiz, vert);
    }

    private static int Mod(int a, int n) => ((a % n) + n) % n;
}
