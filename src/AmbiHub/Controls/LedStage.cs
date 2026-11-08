using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using AmbiHub.Capture;
using AmbiHub.Core;

namespace AmbiHub.Controls;

/// <summary>Схема монитора: живая картинка экрана, вокруг — свечение ленты, снизу — одиночные ленты (полки).</summary>
public sealed class LedStage : Grid
{
    private readonly Canvas _glow = new() { IsHitTestVisible = false };
    private readonly Canvas _leds = new() { IsHitTestVisible = false };
    private readonly Border _screen;
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly StackPanel _bars = new() { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Canvas _stage = new();
    private readonly List<(Rectangle glow, Rectangle dot, SolidColorBrush brush)> _items = new();
    private readonly List<(Border bar, SolidColorBrush brush, TextBlock label)> _barItems = new();
    private string _geomKey = "";
    private LedZone[] _zones = Array.Empty<LedZone>();
    private WriteableBitmap? _bitmap;
    private double _aspect = 16.0 / 9;

    public LedStage()
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        ClipToBounds = false;

        _glow.Effect = new BlurEffect { Radius = 46, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Performance };
        _screen = new Border
        {
            Background = (Brush)Application.Current.FindResource("ScreenBg"),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Child = _image,
            ClipToBounds = true,
        };
        _stage.Children.Add(_glow);
        _stage.Children.Add(_screen);
        _stage.Children.Add(_leds);
        _stage.SizeChanged += (_, _) => Layout();
        Children.Add(_stage);
        SetRow(_bars, 1);
        _bars.Margin = new Thickness(0, 14, 0, 0);
        Children.Add(_bars);
    }

    private Rect ScreenRect()
    {
        double w = _stage.ActualWidth, h = _stage.ActualHeight;
        if (w <= 0 || h <= 0) return Rect.Empty;
        double pad = 46;
        double sw = w - pad * 2, sh = sw / _aspect;
        if (sh > h - pad * 2)
        {
            sh = h - pad * 2;
            sw = sh * _aspect;
        }
        return new Rect((w - sw) / 2, (h - sh) / 2, Math.Max(10, sw), Math.Max(10, sh));
    }

    private void Layout()
    {
        var r = ScreenRect();
        if (r.IsEmpty) return;
        Canvas.SetLeft(_screen, r.X);
        Canvas.SetTop(_screen, r.Y);
        _screen.Width = r.Width;
        _screen.Height = r.Height;

        for (int i = 0; i < _items.Count && i < _zones.Length; i++)
        {
            var z = _zones[i];
            var (glow, dot, _) = _items[i];
            double ex = r.X + z.EdgeX * r.Width, ey = r.Y + z.EdgeY * r.Height;
            bool horiz = z.Side is Side.Top or Side.Bottom;
            double len = horiz ? z.W * r.Width : z.H * r.Height;
            // Свечение выходит за край экрана.
            double gw = horiz ? len + 2 : 34, gh = horiz ? 34 : len + 2;
            double gx = ex - gw / 2, gy = ey - gh / 2;
            if (z.Side == Side.Top) gy = ey - gh;
            if (z.Side == Side.Bottom) gy = ey;
            if (z.Side == Side.Left) gx = ex - gw;
            if (z.Side == Side.Right) gx = ex;
            glow.Width = gw; glow.Height = gh;
            Canvas.SetLeft(glow, gx); Canvas.SetTop(glow, gy);

            double dw = horiz ? Math.Max(1.5, len - 1.5) : 3, dh = horiz ? 3 : Math.Max(1.5, len - 1.5);
            double dx = ex - dw / 2, dy = ey - dh / 2;
            if (z.Side == Side.Top) dy = ey - dh - 2;
            if (z.Side == Side.Bottom) dy = ey + 2;
            if (z.Side == Side.Left) dx = ex - dw - 2;
            if (z.Side == Side.Right) dx = ex + 2;
            dot.Width = dw; dot.Height = dh;
            Canvas.SetLeft(dot, dx); Canvas.SetTop(dot, dy);
        }
    }

    /// <summary>Обновляет схему: периметр — первое включённое устройство с раскладкой по периметру.</summary>
    public void Refresh(Engine engine, IReadOnlyList<DeviceConfig> devices, bool updateImage)
    {
        var perim = devices.FirstOrDefault(d => d.Enabled && d.Layout == ZoneLayout.Perimeter);
        var monitorName = perim?.Monitor ?? devices.FirstOrDefault()?.Monitor ?? "";
        var mon = MonitorInfo.Find(monitorName);
        if (mon != null && Math.Abs(mon.Aspect - _aspect) > 0.001)
        {
            _aspect = mon.Aspect;
            Layout();
        }

        // Пересоздаём элементы, если изменилась раскладка.
        var key = perim == null ? "" : $"{perim.Id}|{perim.LedCount}|{perim.Perimeter.Top},{perim.Perimeter.Right},{perim.Perimeter.Bottom},{perim.Perimeter.Left},{perim.Perimeter.Start},{perim.Perimeter.Clockwise},{perim.Perimeter.Offset}";
        if (key != _geomKey)
        {
            _geomKey = key;
            _glow.Children.Clear();
            _leds.Children.Clear();
            _items.Clear();
            _zones = perim == null ? Array.Empty<LedZone>() : LedGeometry.Build(perim);
            foreach (var _ in _zones)
            {
                var brush = new SolidColorBrush(Colors.Black);
                var glow = new Rectangle { Fill = brush, Opacity = 0.9 };
                var dot = new Rectangle { Fill = brush, RadiusX = 1, RadiusY = 1 };
                _glow.Children.Add(glow);
                _leds.Children.Add(dot);
                _items.Add((glow, dot, brush));
            }
            Layout();
        }

        if (perim != null)
        {
            var prev = engine.Runtime(perim.Id)?.Preview ?? Array.Empty<Rgb8>();
            for (int i = 0; i < _items.Count; i++)
            {
                var c = i < prev.Length ? prev[i] : default;
                _items[i].brush.Color = Color.FromRgb(c.R, c.G, c.B);
            }
        }

        // Одиночные ленты (WLED-полка и т.п.) — полосы под монитором.
        var singles = devices.Where(d => d.Enabled && d.Layout == ZoneLayout.SingleZone).ToList();
        if (_barItems.Count != singles.Count)
        {
            _bars.Children.Clear();
            _barItems.Clear();
            foreach (var _ in singles)
            {
                var brush = new SolidColorBrush(Colors.Black);
                var bar = new Border
                {
                    Height = 8, Width = 360, CornerRadius = new CornerRadius(4), Background = brush,
                    Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 0, Opacity = 1, Color = Colors.Black },
                };
                var label = new TextBlock { Style = (Style)Application.Current.FindResource("Hint"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 10) };
                _bars.Children.Add(bar);
                _bars.Children.Add(label);
                _barItems.Add((bar, brush, label));
            }
        }
        for (int i = 0; i < singles.Count; i++)
        {
            var prev = engine.Runtime(singles[i].Id)?.Preview ?? Array.Empty<Rgb8>();
            var c = prev.Length > 0 ? prev[0] : default;
            var color = Color.FromRgb(c.R, c.G, c.B);
            _barItems[i].brush.Color = color;
            ((DropShadowEffect)_barItems[i].bar.Effect).Color = color;
            _barItems[i].label.Text = singles[i].Name;
        }

        if (updateImage && mon != null)
        {
            var cap = engine.Captures.Active.FirstOrDefault(c => c.Monitor?.DeviceName == mon.DeviceName);
            var frame = cap?.CopyFrame();
            if (frame != null) _image.Source = FrameBitmap.Update(ref _bitmap, frame);
        }
    }
}

public static class FrameBitmap
{
    public static WriteableBitmap Update(ref WriteableBitmap? bmp, AmbiHub.Capture.Frame f)
    {
        if (bmp == null || bmp.PixelWidth != f.Width || bmp.PixelHeight != f.Height)
            bmp = new WriteableBitmap(f.Width, f.Height, 96, 96, PixelFormats.Bgr32, null);
        bmp.WritePixels(new Int32Rect(0, 0, f.Width, f.Height), f.Pixels, f.Width * 4, 0);
        return bmp;
    }
}
