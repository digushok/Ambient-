using AmbiHub.Audio;
using AmbiHub.Core;

namespace AmbiHub.Effects;

/// <summary>Эффекты и светомузыка. Состояние хранится на устройство (свеча, мерцание).</summary>
public sealed class EffectRenderer
{
    private readonly Random _rnd = new();
    private float[] _flicker = Array.Empty<float>();
    private float[] _twinkle = Array.Empty<float>();
    private RgbF[] _twinkleColor = Array.Empty<RgbF>();
    private DateTime _sunriseStart = DateTime.Now;
    private EffectKind _lastEffect = (EffectKind)(-1);
    private LightMode _lastMode = (LightMode)(-1);

    /// <summary>Позиция диода вдоль ленты 0..1 — для бегущих эффектов.</summary>
    private static float Pos(int i, int n) => n <= 1 ? 0 : (float)i / n;

    public void RenderEffect(ModeSettings m, RgbF[] outp, double t, double dt)
    {
        int n = outp.Length;
        if (m.Effect != _lastEffect || _lastMode != m.Mode)
        {
            _lastEffect = m.Effect;
            _lastMode = m.Mode;
            _sunriseStart = DateTime.Now;
        }
        double speed = 0.02 + Math.Pow(m.EffectSpeed / 100.0, 2) * 1.5;   // оборотов в секунду
        var baseColor = RgbF.FromHex(m.EffectColor);

        switch (m.Effect)
        {
            case EffectKind.Rainbow:
                for (int i = 0; i < n; i++) outp[i] = RgbF.FromHsv(t * speed + Pos(i, n), 1, 1);
                break;

            case EffectKind.ColorCycle:
            {
                var c = RgbF.FromHsv(t * speed * 0.5, 1, 1);
                for (int i = 0; i < n; i++) outp[i] = c;
                break;
            }

            case EffectKind.Breathing:
            {
                float k = (float)(0.5 - 0.5 * Math.Cos(t * speed * Math.PI * 2 * 0.6));
                k = 0.04f + 0.96f * k * k;
                var c = m.EffectUseColor ? baseColor : RgbF.FromHsv(t * 0.02, 0.9, 1);
                for (int i = 0; i < n; i++) outp[i] = c * k;
                break;
            }

            case EffectKind.Candle:
            {
                if (_flicker.Length != n) _flicker = Enumerable.Repeat(0.8f, n).ToArray();
                var warm = m.EffectUseColor ? baseColor : new RgbF(255, 120, 20);
                float rate = (float)Math.Min(1, dt * (4 + speed * 20));
                // Общая волна + индивидуальное мерцание каждого диода.
                float global = 0.75f + 0.25f * (float)Math.Sin(t * 1.3) * (float)Math.Sin(t * 2.9 + 1);
                for (int i = 0; i < n; i++)
                {
                    float target = 0.45f + (float)_rnd.NextDouble() * 0.55f;
                    _flicker[i] += (target - _flicker[i]) * rate;
                    float k = Math.Clamp(_flicker[i] * global, 0.05f, 1f);
                    outp[i] = new RgbF(warm.R * k, warm.G * k * k, warm.B * k * k);
                }
                break;
            }

            case EffectKind.Wave:
            {
                var c = m.EffectUseColor ? baseColor : RgbF.FromHsv(t * 0.03, 0.85, 1);
                double phase = t * speed;
                for (int i = 0; i < n; i++)
                {
                    double x = Pos(i, n) * 3 - phase;
                    float k = (float)(0.5 + 0.5 * Math.Sin(x * Math.PI * 2));
                    k = 0.03f + 0.97f * k * k * k;
                    outp[i] = c * k;
                }
                break;
            }

            case EffectKind.Twinkle:
            {
                if (_twinkle.Length != n)
                {
                    _twinkle = new float[n];
                    _twinkleColor = new RgbF[n];
                }
                double chance = dt * (0.3 + speed * 3) * Math.Max(1, n / 30.0);
                if (n == 1) chance = dt * (0.3 + speed);
                while (chance > 0)
                {
                    if (_rnd.NextDouble() < chance)
                    {
                        int i = _rnd.Next(n);
                        _twinkle[i] = 1;
                        _twinkleColor[i] = m.EffectUseColor ? baseColor : RgbF.FromHsv(_rnd.NextDouble(), 0.7, 1);
                    }
                    chance -= 1;
                }
                float decay = (float)Math.Exp(-dt * (1.2 + speed * 4));
                for (int i = 0; i < n; i++)
                {
                    _twinkle[i] *= decay;
                    outp[i] = _twinkleColor[i] * _twinkle[i];
                }
                break;
            }

            case EffectKind.Sunrise:
            {
                double total = Math.Max(0.5, m.SunriseMinutes) * 60;
                double p = Math.Clamp((DateTime.Now - _sunriseStart).TotalSeconds / total, 0, 1);
                // Тёмно-красный → оранжевый → тёплый белый, яркость растёт по кривой.
                RgbF c = p < 0.4 ? RgbF.Lerp(new RgbF(60, 0, 0), new RgbF(255, 70, 0), (float)(p / 0.4))
                    : p < 0.75 ? RgbF.Lerp(new RgbF(255, 70, 0), new RgbF(255, 160, 60), (float)((p - 0.4) / 0.35))
                    : RgbF.Lerp(new RgbF(255, 160, 60), RgbF.FromKelvin(4000), (float)((p - 0.75) / 0.25));
                float k = (float)(0.02 + 0.98 * p * p);
                for (int i = 0; i < n; i++) outp[i] = c * k;
                break;
            }
        }
    }

    public void RenderMusic(ModeSettings m, RgbF[] outp, AudioAnalyzer audio, double t)
    {
        int n = outp.Length;
        double gain = 0.4 + m.MusicSensitivity / 100.0 * 2.2;
        var userColor = RgbF.FromHex(m.MusicColor);

        // Для одиночной ленты (n = 1) «спектр» не имеет смысла — используем пульс от баса.
        var kind = n < 4 && m.Music == MusicKind.Spectrum ? MusicKind.BassPulse : m.Music;
        switch (kind)
        {
            case MusicKind.Spectrum:
            {
                var bands = audio.Bands;
                int bc = bands.Length;
                for (int i = 0; i < n; i++)
                {
                    // Симметрично от начала и конца ленты к середине: басы по краям, верха в центре.
                    double pos = Pos(i, n);
                    double d = 1 - Math.Abs(pos * 2 - 1);
                    int b = Math.Clamp((int)(d * bc), 0, bc - 1);
                    float level = (float)Math.Clamp(bands[b] * gain, 0, 1);
                    var c = m.MusicRainbow ? RgbF.FromHsv((double)b / bc * 0.8 + t * 0.02, 1, 1) : userColor;
                    outp[i] = c * (level * level);
                }
                break;
            }
            case MusicKind.BassPulse:
            {
                float level = (float)Math.Clamp(audio.Bass * gain, 0, 1);
                var c = m.MusicRainbow ? RgbF.FromHsv(t * 0.05 + audio.Beats * 0.13, 1, 1) : userColor;
                for (int i = 0; i < n; i++) outp[i] = c * (0.03f + 0.97f * level * level);
                break;
            }
            case MusicKind.Volume:
            {
                float level = (float)Math.Clamp(audio.Level * gain, 0, 1);
                // Столбик от краёв к центру, цвет от зелёного к красному.
                for (int i = 0; i < n; i++)
                {
                    double d = n <= 1 ? 0 : 1 - Math.Abs(Pos(i, n) * 2 - 1);
                    bool lit = n <= 1 || d <= level;
                    var c = m.MusicRainbow ? RgbF.FromHsv(0.33 - 0.33 * d, 1, 1) : userColor;
                    outp[i] = n <= 1 ? c * level : (lit ? c : RgbF.Black);
                }
                break;
            }
        }
    }

    /// <summary>Множитель яркости для режима «Ambilight + музыка».</summary>
    public static float MusicBrightness(ModeSettings m, AudioAnalyzer audio)
    {
        double gain = 0.4 + m.MusicSensitivity / 100.0 * 2.2;
        float level = (float)Math.Clamp(Math.Max(audio.Bass, audio.Level) * gain, 0, 1);
        return 0.25f + 0.75f * level;
    }
}
