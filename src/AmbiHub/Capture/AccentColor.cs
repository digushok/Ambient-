using AmbiHub.Core;

namespace AmbiHub.Capture;

/// <summary>
/// Состояние «акцентного цвета» одного устройства: центроиды прошлого кадра (тёплый старт k-means),
/// цвет прошлого победителя (гистерезис) и сглаженный цвет каждой зоны.
/// </summary>
public sealed class AccentState
{
    internal float[][] Centroids = Array.Empty<float[]>();   // [зона][k * 3], Lab
    internal float[] WinnerLab = Array.Empty<float>();       // [зона * 3], Lab прошлого победителя
    internal bool[] HasWinner = Array.Empty<bool>();
    internal RgbF[] Smoothed = Array.Empty<RgbF>();
    internal bool[] HasColor = Array.Empty<bool>();
    internal int K;

    public void Ensure(int zones, int k)
    {
        if (Centroids.Length == zones && K == k) return;
        K = k;
        Centroids = new float[zones][];
        WinnerLab = new float[zones * 3];
        HasWinner = new bool[zones];
        Smoothed = new RgbF[zones];
        HasColor = new bool[zones];
    }
}

/// <summary>
/// Акцентный цвет: зона уменьшается до ~64×36, пиксели кластеризуются k-means в пространстве Lab,
/// побеждает кластер с максимальным весом = площадь^a · насыщенность^b · яркость^c.
/// Почти чёрные и почти серые кластеры не участвуют. Всё на CPU, без внешних библиотек.
/// </summary>
public static class AccentColor
{
    private const int GridW = 64, GridH = 36, MaxIterations = 8;
    /// <summary>Бонус прошлому победителю, чтобы цвет не «прыгал» между почти равными кластерами.</summary>
    private const float Hysteresis = 1.15f;
    /// <summary>Кластеры ближе этого (ΔE в Lab) считаются одним цветом: их площадь складывается.</summary>
    private const float MergeDistance = 12f;
    /// <summary>Насколько близок должен быть цвет к прошлому победителю, чтобы получить бонус (ΔE).</summary>
    private const float SameWinnerDistance = 15f;

    private static readonly float[] SrgbToLinear = Enumerable.Range(0, 256).Select(i =>
    {
        double c = i / 255.0;
        return (float)(c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
    }).ToArray();

    // Точка: R, G, B (0..255), L, a, b.
    [ThreadStatic] private static float[]? _points;
    [ThreadStatic] private static int[]? _assign;

    public static RgbF Sample(Frame f, in LedZone z, ContentBox box, AccentSettings s, AccentState state, int zone, double dt)
    {
        var target = Compute(f, z, box, s, state, zone);

        // Экспоненциальное сглаживание: за время перехода цвет проходит ~95% пути (3τ).
        double tau = Math.Clamp(s.Transition, 0.05, 5) / 3;
        float alpha = (float)(1 - Math.Exp(-dt / tau));
        if (!state.HasColor[zone])
        {
            state.Smoothed[zone] = target;
            state.HasColor[zone] = true;
        }
        else state.Smoothed[zone] = RgbF.Lerp(state.Smoothed[zone], target, alpha);
        return state.Smoothed[zone];
    }

    private static RgbF Compute(Frame f, in LedZone z, ContentBox box, AccentSettings s, AccentState state, int zone)
    {
        FrameSampler.Bounds(f, z, box, out int x0, out int y0, out int x1, out int y1);
        int gw = Math.Min(GridW, x1 - x0), gh = Math.Min(GridH, y1 - y0);
        int n = gw * gh;
        var pts = _points ??= new float[GridW * GridH * 6];
        var assign = _assign ??= new int[GridW * GridH];

        // 1. Уменьшение зоны до gw×gh усреднением блоков.
        var px = f.Pixels;
        double sumR = 0, sumG = 0, sumB = 0;
        for (int gy = 0; gy < gh; gy++)
        {
            int by0 = y0 + gy * (y1 - y0) / gh, by1 = y0 + (gy + 1) * (y1 - y0) / gh;
            for (int gx = 0; gx < gw; gx++)
            {
                int bx0 = x0 + gx * (x1 - x0) / gw, bx1 = x0 + (gx + 1) * (x1 - x0) / gw;
                int r = 0, g = 0, b = 0, cnt = 0;
                for (int y = by0; y < by1; y++)
                {
                    int o = (y * f.Width + bx0) * 4;
                    for (int x = bx0; x < bx1; x++, o += 4)
                    {
                        b += px[o]; g += px[o + 1]; r += px[o + 2]; cnt++;
                    }
                }
                int p = (gy * gw + gx) * 6;
                float R = (float)r / cnt, G = (float)g / cnt, B = (float)b / cnt;
                pts[p] = R; pts[p + 1] = G; pts[p + 2] = B;
                ToLab(R, G, B, out pts[p + 3], out pts[p + 4], out pts[p + 5]);
                sumR += R; sumG += G; sumB += B;
            }
        }

        // 2. k-means в Lab, старт с центроидов прошлого кадра.
        int k = Math.Clamp(s.Clusters, 2, 8);
        if (n < k) return new RgbF((float)(sumR / n), (float)(sumG / n), (float)(sumB / n));
        var cent = state.Centroids[zone] ??= InitCentroids(pts, n, k);

        Span<float> sum = stackalloc float[8 * 6];
        Span<int> count = stackalloc int[8];
        for (int iter = 0; iter < MaxIterations; iter++)
        {
            bool changed = false;
            sum.Clear();
            count.Clear();
            for (int i = 0; i < n; i++)
            {
                int p = i * 6;
                int best = Nearest(cent, k, pts[p + 3], pts[p + 4], pts[p + 5], out _);
                if (assign[i] != best) { changed = true; assign[i] = best; }
                count[best]++;
                for (int c = 0; c < 6; c++) sum[best * 6 + c] += pts[p + c];
            }
            for (int j = 0; j < k; j++)
            {
                if (count[j] > 0)
                {
                    cent[j * 3] = sum[j * 6 + 3] / count[j];
                    cent[j * 3 + 1] = sum[j * 6 + 4] / count[j];
                    cent[j * 3 + 2] = sum[j * 6 + 5] / count[j];
                }
                else
                {
                    // Пустой кластер переносим в точку, хуже всего описанную остальными.
                    ReseedEmpty(pts, n, cent, k, j);
                    changed = true;
                }
            }
            if (!changed && iter > 0) break;
        }

        // Почти одинаковые кластеры (одно большое пятно, разрезанное k-means) объединяем.
        for (int j = 1; j < k; j++)
        {
            if (count[j] == 0) continue;
            for (int i = 0; i < j; i++)
            {
                if (count[i] == 0) continue;
                float dl = cent[i * 3] - cent[j * 3], da = cent[i * 3 + 1] - cent[j * 3 + 1], db = cent[i * 3 + 2] - cent[j * 3 + 2];
                if (dl * dl + da * da + db * db >= MergeDistance * MergeDistance) continue;
                for (int c = 0; c < 6; c++) sum[i * 6 + c] += sum[j * 6 + c];
                count[i] += count[j];
                count[j] = 0;
                break;
            }
        }

        // 3–5. Вес кластера; почти чёрные и почти серые пропускаем.
        double minV = s.MinBrightness / 100.0, minS = s.MinSaturation / 100.0;
        int winner = -1;
        double bestWeight = 0;
        RgbF bestColor = default;
        int wl = zone * 3;
        for (int j = 0; j < k; j++)
        {
            if (count[j] == 0) continue;
            var c = new RgbF(sum[j * 6] / count[j], sum[j * 6 + 1] / count[j], sum[j * 6 + 2] / count[j]);
            RgbF.ToHsv(c, out _, out double sat, out double val);
            if (val < minV || sat < minS) continue;
            double area = (double)count[j] / n;
            double w = Math.Pow(area, s.AreaWeight) * Math.Pow(sat, s.SaturationWeight) * Math.Pow(val, s.BrightnessWeight);
            if (state.HasWinner[zone])
            {
                float dl = sum[j * 6 + 3] / count[j] - state.WinnerLab[wl];
                float da = sum[j * 6 + 4] / count[j] - state.WinnerLab[wl + 1];
                float db = sum[j * 6 + 5] / count[j] - state.WinnerLab[wl + 2];
                if (dl * dl + da * da + db * db < SameWinnerDistance * SameWinnerDistance) w *= Hysteresis;
            }
            if (w > bestWeight)
            {
                bestWeight = w;
                winner = j;
                bestColor = c;
            }
        }
        state.HasWinner[zone] = winner >= 0;
        if (winner >= 0)
        {
            state.WinnerLab[wl] = sum[winner * 6 + 3] / count[winner];
            state.WinnerLab[wl + 1] = sum[winner * 6 + 4] / count[winner];
            state.WinnerLab[wl + 2] = sum[winner * 6 + 5] / count[winner];
        }

        // Нет ни одного цветного кластера (серая или тёмная картинка) — берём обычное среднее.
        return winner >= 0 ? bestColor : new RgbF((float)(sumR / n), (float)(sumG / n), (float)(sumB / n));
    }

    /// <summary>Детерминированная инициализация «самой дальней точкой»: стабильно от кадра к кадру.</summary>
    private static float[] InitCentroids(float[] pts, int n, int k)
    {
        var cent = new float[k * 3];
        double l = 0, a = 0, b = 0;
        for (int i = 0; i < n; i++) { l += pts[i * 6 + 3]; a += pts[i * 6 + 4]; b += pts[i * 6 + 5]; }
        cent[0] = (float)(l / n); cent[1] = (float)(a / n); cent[2] = (float)(b / n);
        for (int j = 1; j < k; j++) ReseedEmpty(pts, n, cent, j, j);
        return cent;
    }

    private static void ReseedEmpty(float[] pts, int n, float[] cent, int used, int target)
    {
        float far = -1;
        int farIdx = 0;
        for (int i = 0; i < n; i++)
        {
            int p = i * 6;
            Nearest(cent, used, pts[p + 3], pts[p + 4], pts[p + 5], out float d, skip: target);
            if (d > far) { far = d; farIdx = i; }
        }
        cent[target * 3] = pts[farIdx * 6 + 3];
        cent[target * 3 + 1] = pts[farIdx * 6 + 4];
        cent[target * 3 + 2] = pts[farIdx * 6 + 5];
    }

    private static int Nearest(float[] cent, int k, float l, float a, float b, out float dist, int skip = -1)
    {
        int best = 0;
        dist = float.MaxValue;
        for (int j = 0; j < k; j++)
        {
            if (j == skip) continue;
            float dl = l - cent[j * 3], da = a - cent[j * 3 + 1], db = b - cent[j * 3 + 2];
            float d = dl * dl + da * da + db * db;
            if (d < dist) { dist = d; best = j; }
        }
        return best;
    }

    private static void ToLab(float r8, float g8, float b8, out float l, out float a, out float b)
    {
        float r = SrgbToLinear[(int)r8], g = SrgbToLinear[(int)g8], bl = SrgbToLinear[(int)b8];
        float x = (0.4124f * r + 0.3576f * g + 0.1805f * bl) / 0.95047f;
        float y = 0.2126f * r + 0.7152f * g + 0.0722f * bl;
        float z = (0.0193f * r + 0.1192f * g + 0.9505f * bl) / 1.08883f;
        float fx = F(x), fy = F(y), fz = F(z);
        l = 116 * fy - 16;
        a = 500 * (fx - fy);
        b = 200 * (fy - fz);
    }

    private static float F(float t) => t > 0.008856f ? MathF.Cbrt(t) : 7.787f * t + 16f / 116f;
}
