using AmbiHub.Core;

namespace AmbiHub.Capture;

/// <summary>Уменьшенный кадр экрана в формате BGRA.</summary>
public sealed class Frame
{
    public int Width { get; }
    public int Height { get; }
    public byte[] Pixels { get; }
    public long Sequence { get; set; }
    public DateTime Time { get; set; }
    /// <summary>Средняя яркость кадра 0..255.</summary>
    public float AvgLuma { get; set; }
    /// <summary>Отпечаток картинки для поиска статичного изображения.</summary>
    public long Signature { get; set; }

    public Frame(int w, int h)
    {
        Width = w;
        Height = h;
        Pixels = new byte[w * h * 4];
    }

    public void ComputeStats()
    {
        long sum = 0, sig = 17;
        int step = Math.Max(1, Width * Height / 2048);
        int count = 0;
        var px = Pixels;
        for (int i = 0; i < Width * Height; i += step)
        {
            int o = i * 4;
            int l = (px[o] * 29 + px[o + 1] * 150 + px[o + 2] * 77) >> 8;
            sum += l;
            sig = sig * 31 + (l >> 3);
            count++;
        }
        AvgLuma = count == 0 ? 0 : (float)sum / count;
        Signature = sig;
    }
}

/// <summary>Границы полезной картинки без чёрных полос (в долях кадра).</summary>
public readonly record struct ContentBox(double X, double Y, double W, double H)
{
    public static readonly ContentBox Full = new(0, 0, 1, 1);
}

public static class FrameSampler
{
    /// <summary>Ищет чёрные полосы сверху/снизу и слева/справа.</summary>
    public static ContentBox DetectLetterbox(Frame f, int threshold = 14)
    {
        int top = 0, bottom = 0, left = 0, right = 0;
        int maxV = f.Height * 30 / 100, maxH = f.Width * 30 / 100;
        while (top < maxV && RowDark(f, top, threshold)) top++;
        while (bottom < maxV && RowDark(f, f.Height - 1 - bottom, threshold)) bottom++;
        while (left < maxH && ColDark(f, left, threshold)) left++;
        while (right < maxH && ColDark(f, f.Width - 1 - right, threshold)) right++;

        // Полностью тёмный кадр — не обрезаем.
        if (top >= maxV && bottom >= maxV) return ContentBox.Full;
        // Полосы должны быть симметричными (иначе это просто тёмная сцена).
        if (Math.Abs(top - bottom) > Math.Max(2, f.Height / 50)) top = bottom = 0;
        if (Math.Abs(left - right) > Math.Max(2, f.Width / 50)) left = right = 0;
        if (top < f.Height / 40) top = bottom = 0;
        if (left < f.Width / 40) left = right = 0;
        return new ContentBox(
            (double)left / f.Width, (double)top / f.Height,
            (double)(f.Width - left - right) / f.Width, (double)(f.Height - top - bottom) / f.Height);
    }

    private static bool RowDark(Frame f, int y, int thr)
    {
        var px = f.Pixels;
        int o = y * f.Width * 4;
        for (int x = 0; x < f.Width; x += 2, o += 8)
            if (px[o] > thr || px[o + 1] > thr || px[o + 2] > thr) return false;
        return true;
    }

    private static bool ColDark(Frame f, int x, int thr)
    {
        var px = f.Pixels;
        for (int y = 0; y < f.Height; y += 2)
        {
            int o = (y * f.Width + x) * 4;
            if (px[o] > thr || px[o + 1] > thr || px[o + 2] > thr) return false;
        }
        return true;
    }

    /// <summary>Границы зоны в пикселях кадра с учётом обрезки чёрных полос.</summary>
    public static void Bounds(Frame f, in LedZone z, ContentBox box, out int x0, out int y0, out int x1, out int y1)
    {
        double zx = box.X + z.X * box.W, zy = box.Y + z.Y * box.H;
        double zw = z.W * box.W, zh = z.H * box.H;
        x0 = Math.Clamp((int)Math.Floor(zx * f.Width), 0, f.Width - 1);
        y0 = Math.Clamp((int)Math.Floor(zy * f.Height), 0, f.Height - 1);
        x1 = Math.Clamp((int)Math.Ceiling((zx + zw) * f.Width), x0 + 1, f.Width);
        y1 = Math.Clamp((int)Math.Ceiling((zy + zh) * f.Height), y0 + 1, f.Height);
    }

    public static RgbF Sample(Frame f, in LedZone z, ContentBox box, ZoneColorMethod method)
    {
        Bounds(f, z, box, out int x0, out int y0, out int x1, out int y1);

        // Для больших зон берём не каждый пиксель.
        int area = (x1 - x0) * (y1 - y0);
        int step = area > 6000 ? (int)Math.Sqrt(area / 6000.0) + 1 : 1;

        return method switch
        {
            ZoneColorMethod.Dominant => Dominant(f, x0, y0, x1, y1, step),
            ZoneColorMethod.Vivid => Vivid(f, x0, y0, x1, y1, step),
            _ => Average(f, x0, y0, x1, y1, step),
        };
    }

    private static RgbF Average(Frame f, int x0, int y0, int x1, int y1, int step)
    {
        long r = 0, g = 0, b = 0, n = 0;
        var px = f.Pixels;
        for (int y = y0; y < y1; y += step)
        {
            int o = (y * f.Width + x0) * 4;
            for (int x = x0; x < x1; x += step, o += 4 * step)
            {
                b += px[o]; g += px[o + 1]; r += px[o + 2]; n++;
            }
        }
        return n == 0 ? RgbF.Black : new RgbF((float)r / n, (float)g / n, (float)b / n);
    }

    /// <summary>Средний цвет с весом по насыщенности и яркости — «самый яркий цвет» зоны.</summary>
    private static RgbF Vivid(Frame f, int x0, int y0, int x1, int y1, int step)
    {
        double r = 0, g = 0, b = 0, wsum = 0;
        long ar = 0, ag = 0, ab = 0, n = 0;
        var px = f.Pixels;
        for (int y = y0; y < y1; y += step)
        {
            int o = (y * f.Width + x0) * 4;
            for (int x = x0; x < x1; x += step, o += 4 * step)
            {
                int B = px[o], G = px[o + 1], R = px[o + 2];
                int max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B));
                double w = (max - min + 4) * (max + 8) / 255.0;
                w *= w;
                r += R * w; g += G * w; b += B * w; wsum += w;
                ar += R; ag += G; ab += B; n++;
            }
        }
        if (n == 0 || wsum <= 0) return RgbF.Black;
        // Яркость берём от обычного среднего, чтобы тёмные сцены оставались тёмными.
        var vivid = new RgbF((float)(r / wsum), (float)(g / wsum), (float)(b / wsum));
        var avg = new RgbF((float)ar / n, (float)ag / n, (float)ab / n);
        float vm = vivid.Max, am = avg.Max;
        if (vm <= 0) return avg;
        float k = Math.Min(1f, (am * 0.6f + vm * 0.4f) / vm);
        return vivid * k;
    }

    [ThreadStatic] private static int[]? _counts, _sumR, _sumG, _sumB;

    /// <summary>Преобладающий цвет: гистограмма по 4 бита на канал.</summary>
    private static RgbF Dominant(Frame f, int x0, int y0, int x1, int y1, int step)
    {
        var counts = _counts ??= new int[4096];
        var sumR = _sumR ??= new int[4096];
        var sumG = _sumG ??= new int[4096];
        var sumB = _sumB ??= new int[4096];
        Array.Clear(counts); Array.Clear(sumR); Array.Clear(sumG); Array.Clear(sumB);
        var px = f.Pixels;
        for (int y = y0; y < y1; y += step)
        {
            int o = (y * f.Width + x0) * 4;
            for (int x = x0; x < x1; x += step, o += 4 * step)
            {
                int B = px[o], G = px[o + 1], R = px[o + 2];
                int bin = (R >> 4) << 8 | (G >> 4) << 4 | (B >> 4);
                counts[bin]++;
                sumR[bin] += R; sumG[bin] += G; sumB[bin] += B;
            }
        }
        int best = 0, bestScore = -1;
        for (int i = 0; i < 4096; i++)
        {
            if (counts[i] == 0) continue;
            // Чуть поощряем насыщенные цвета, чтобы серый фон не побеждал всегда.
            int r = i >> 8, g = (i >> 4) & 15, b = i & 15;
            int sat = Math.Max(r, Math.Max(g, b)) - Math.Min(r, Math.Min(g, b));
            int score = counts[i] * (8 + sat);
            if (score > bestScore) { bestScore = score; best = i; }
        }
        int c = counts[best];
        return c == 0 ? RgbF.Black : new RgbF((float)sumR[best] / c, (float)sumG[best] / c, (float)sumB[best] / c);
    }
}
