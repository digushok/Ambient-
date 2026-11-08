using System.Globalization;

namespace AmbiHub.Core;

/// <summary>Цвет с плавающей точкой (0..255 на канал) для обработки.</summary>
public struct RgbF
{
    public float R, G, B;
    public RgbF(float r, float g, float b) { R = r; G = g; B = b; }

    public static readonly RgbF Black = new(0, 0, 0);

    public static RgbF operator *(RgbF c, float k) => new(c.R * k, c.G * k, c.B * k);
    public static RgbF operator +(RgbF a, RgbF b) => new(a.R + b.R, a.G + b.G, a.B + b.B);

    public float Max => Math.Max(R, Math.Max(G, B));

    public static RgbF Lerp(RgbF a, RgbF b, float t) =>
        new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);

    /// <summary>h: 0..1, s: 0..1, v: 0..1.</summary>
    public static RgbF FromHsv(double h, double s, double v)
    {
        h = h - Math.Floor(h);
        double c = v * s;
        double x = c * (1 - Math.Abs(h * 6 % 2 - 1));
        double m = v - c;
        double r, g, b;
        switch ((int)(h * 6))
        {
            case 0: r = c; g = x; b = 0; break;
            case 1: r = x; g = c; b = 0; break;
            case 2: r = 0; g = c; b = x; break;
            case 3: r = 0; g = x; b = c; break;
            case 4: r = x; g = 0; b = c; break;
            default: r = c; g = 0; b = x; break;
        }
        return new RgbF((float)((r + m) * 255), (float)((g + m) * 255), (float)((b + m) * 255));
    }

    public static void ToHsv(RgbF c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double d = max - min;
        v = max;
        s = max <= 0 ? 0 : d / max;
        if (d <= 0) { h = 0; return; }
        if (max == r) h = ((g - b) / d) % 6;
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h /= 6;
        if (h < 0) h += 1;
    }

    /// <summary>Приближение цвета абсолютно чёрного тела (Таннер Хелланд), 1000..12000 K.</summary>
    public static RgbF FromKelvin(double kelvin)
    {
        double t = Math.Clamp(kelvin, 1000, 12000) / 100.0;
        double r, g, b;
        if (t <= 66) r = 255;
        else r = 329.698727446 * Math.Pow(t - 60, -0.1332047592);
        if (t <= 66) g = 99.4708025861 * Math.Log(t) - 161.1195681661;
        else g = 288.1221695283 * Math.Pow(t - 60, -0.0755148492);
        if (t >= 66) b = 255;
        else if (t <= 19) b = 0;
        else b = 138.5177312231 * Math.Log(t - 10) - 305.0447927307;
        return new RgbF((float)Math.Clamp(r, 0, 255), (float)Math.Clamp(g, 0, 255), (float)Math.Clamp(b, 0, 255));
    }

    public static RgbF FromHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return Black;
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 8) hex = hex[2..];
        if (hex.Length != 6 || !int.TryParse(hex, NumberStyles.HexNumber, null, out var v)) return Black;
        return new RgbF((v >> 16) & 255, (v >> 8) & 255, v & 255);
    }

    public string ToHex() =>
        $"#{(int)Math.Clamp(R, 0, 255):X2}{(int)Math.Clamp(G, 0, 255):X2}{(int)Math.Clamp(B, 0, 255):X2}";
}

/// <summary>Итоговый цвет диода.</summary>
public readonly record struct Rgb8(byte R, byte G, byte B)
{
    public static Rgb8 From(RgbF c) => new(
        (byte)Math.Clamp((int)(c.R + 0.5f), 0, 255),
        (byte)Math.Clamp((int)(c.G + 0.5f), 0, 255),
        (byte)Math.Clamp((int)(c.B + 0.5f), 0, 255));
}
