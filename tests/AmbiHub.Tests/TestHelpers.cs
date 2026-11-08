using AmbiHub.Capture;
using AmbiHub.Core;

// Models.cs ссылается на HotkeyText из Services.cs (WPF) — для тестов достаточно заглушки.
namespace AmbiHub.Core
{
    public static class HotkeyText
    {
        public static string Format(int modifiers, int key) => "";
    }
}

namespace AmbiHub.Tests
{
    internal static class Frames
    {
        public static readonly LedZone Whole = new(0, 0, 1, 1, Side.Zone, 0, 0);

        /// <summary>Кадр 430×180 (как после уменьшения 3440×1440 на видеокарте) с лёгким шумом.</summary>
        public static Frame Make(Func<int, int, (int r, int g, int b)> pixel, int w = 430, int h = 180, int noise = 6)
        {
            var f = new Frame(w, h);
            var rnd = new Random(1);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var (r, g, b) = pixel(x, y);
                    int o = (y * w + x) * 4;
                    f.Pixels[o] = (byte)Math.Clamp(b + rnd.Next(-noise, noise + 1), 0, 255);
                    f.Pixels[o + 1] = (byte)Math.Clamp(g + rnd.Next(-noise, noise + 1), 0, 255);
                    f.Pixels[o + 2] = (byte)Math.Clamp(r + rnd.Next(-noise, noise + 1), 0, 255);
                }
            return f;
        }
    }
}
