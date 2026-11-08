namespace AmbiHub.Core;

/// <summary>Обработка цвета: порог чёрного, насыщенность, сглаживание, баланс белого, гамма, яркость.</summary>
public static class ColorPipeline
{
    public static void Process(RgbF[] raw, RgbF[] smooth, Rgb8[] output, ColorSettings cs, bool screenSource, float alpha, float fade)
    {
        float sat = (float)(cs.Saturation / 100.0);
        float thr = (float)cs.BlackThreshold;
        float gamma = (float)Math.Clamp(cs.Gamma, 0.3, 4.0);
        float bri = (float)(cs.Brightness / 100.0) * fade;
        float wr = (float)(cs.WhiteR / 100.0), wg = (float)(cs.WhiteG / 100.0), wb = (float)(cs.WhiteB / 100.0);

        for (int i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (screenSource)
            {
                float max = c.Max;
                // Мягкий порог: ниже порога — чёрный, рядом с порогом — плавный переход.
                if (max <= thr) c = RgbF.Black;
                else if (max < thr * 2) c = c * ((max - thr) / thr);

                if (Math.Abs(sat - 1) > 0.001f)
                {
                    float l = c.R * 0.299f + c.G * 0.587f + c.B * 0.114f;
                    c = new RgbF(l + (c.R - l) * sat, l + (c.G - l) * sat, l + (c.B - l) * sat);
                    c.R = Math.Clamp(c.R, 0, 255); c.G = Math.Clamp(c.G, 0, 255); c.B = Math.Clamp(c.B, 0, 255);
                }
            }

            var s = smooth[i];
            s = RgbF.Lerp(s, c, alpha);
            smooth[i] = s;

            float r = s.R * wr, g = s.G * wg, b = s.B * wb;
            if (Math.Abs(gamma - 1) > 0.001f)
            {
                r = 255f * MathF.Pow(r / 255f, gamma);
                g = 255f * MathF.Pow(g / 255f, gamma);
                b = 255f * MathF.Pow(b / 255f, gamma);
            }
            output[i] = Rgb8.From(new RgbF(r * bri, g * bri, b * bri));
        }
    }
}
