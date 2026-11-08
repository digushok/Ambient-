using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using AmbiHub.Controls;
using AmbiHub.Core;

namespace AmbiHub.Views;

public partial class ZonesPage : UserControl
{
    private readonly DispatcherTimer _timer;
    private readonly List<(Rectangle rect, SolidColorBrush fill)> _rects = new();
    private LedZone[] _zones = Array.Empty<LedZone>();
    private string _key = "";
    private WriteableBitmap? _bitmap;
    private int _tick;
    private double _aspect = 16.0 / 9;
    private int _hover = -1;

    // Перетаскивание одиночной зоны
    private enum Drag { None, Move, ResizeTL, ResizeTR, ResizeBL, ResizeBR }
    private Drag _drag;
    private Point _dragStart;
    private (double x, double y, double w, double h) _zoneStart;

    private static readonly SolidColorBrush StrokeBrush = Freeze(new SolidColorBrush(Color.FromArgb(0x90, 0xFF, 0xFF, 0xFF)));
    private static readonly SolidColorBrush AccentBrush = Freeze(new SolidColorBrush(Color.FromRgb(0x4E, 0x8C, 0xFF)));

    private MainViewModel Vm => (MainViewModel)DataContext;
    private DeviceConfig? Current => Vm?.Selected?.Config;

    public ZonesPage()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(80) };
        _timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                LoadMonitors();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
                App.Engine.PreviewMonitor = null;
            }
        };
    }

    private static T Freeze<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    private void LoadMonitors()
    {
        var list = MonitorInfo.All();
        // Пустое значение = основной монитор.
        var primary = list.FirstOrDefault(m => m.Primary);
        var items = new List<MonitorInfo> { new("", 0, 0, primary?.Width ?? 1920, primary?.Height ?? 1080, true, IntPtr.Zero) };
        items.AddRange(list);
        MonitorBox.ItemsSource = items.Select(m => new
        {
            m.DeviceName,
            Title = m.DeviceName == "" ? $"Основной монитор ({m.Width}×{m.Height})" : m.Title,
        }).ToList();
        MonitorBox.SelectedValue = Current?.Monitor ?? "";
    }

    private void MonitorBox_DropDownOpened(object? sender, EventArgs e) => LoadMonitors();

    private void Refresh()
    {
        var d = Current;
        if (d == null) return;
        var w = Window.GetWindow(this);
        if (w == null || w.WindowState == WindowState.Minimized) return;

        App.Engine.PreviewMonitor = d.Monitor;
        var mon = MonitorInfo.Find(d.Monitor);
        if (mon != null && Math.Abs(mon.Aspect - _aspect) > 0.001)
        {
            _aspect = mon.Aspect;
            FitScreen();
        }
        if (mon != null) ScreenInfo.Text = $"{mon.Width}×{mon.Height}";

        var p = d.Perimeter;
        TotalText.Text = p.Total == d.LedCount
            ? $"Всего {p.Total} — совпадает с количеством диодов"
            : $"Всего {p.Total}, а у устройства {d.LedCount} диодов — проверьте числа";
        TotalText.Foreground = p.Total == d.LedCount || d.Layout != ZoneLayout.Perimeter
            ? (Brush)FindResource("TextSecondary") : (Brush)FindResource("Warn");

        var key = $"{d.Id}|{d.Layout}|{d.LedCount}|{p.Top},{p.Right},{p.Bottom},{p.Left},{p.Start},{p.Clockwise},{p.Depth:F2},{p.Margin:F2},{p.Offset}|{d.Zone.X:F3},{d.Zone.Y:F3},{d.Zone.W:F3},{d.Zone.H:F3}|{Overlay.ActualWidth:F0}x{Overlay.ActualHeight:F0}";
        if (key != _key)
        {
            _key = key;
            Rebuild(d);
        }

        // Цвета диодов.
        var prev = App.Engine.Runtime(d.Id)?.Preview ?? Array.Empty<Rgb8>();
        for (int i = 0; i < _rects.Count; i++)
        {
            var c = i < prev.Length ? prev[i] : default;
            _rects[i].fill.Color = Color.FromArgb(0xB0, c.R, c.G, c.B);
        }

        if (_tick++ % 3 == 0)
        {
            var cap = App.Engine.Captures.Active.FirstOrDefault(c => c.Monitor != null && mon != null && c.Monitor.DeviceName == mon.DeviceName);
            var frame = cap?.CopyFrame();
            if (frame != null) ScreenImage.Source = FrameBitmap.Update(ref _bitmap, frame);
        }
    }

    private void PreviewHost_SizeChanged(object sender, SizeChangedEventArgs e) => FitScreen();

    private void FitScreen()
    {
        double w = PreviewHost.ActualWidth, h = PreviewHost.ActualHeight;
        if (w <= 0 || h <= 0) return;
        double sw = w, sh = w / _aspect;
        if (sh > h)
        {
            sh = h;
            sw = h * _aspect;
        }
        ScreenArea.Width = sw;
        ScreenArea.Height = sh;
        _key = "";
    }

    private void Rebuild(DeviceConfig d)
    {
        Overlay.Children.Clear();
        _rects.Clear();
        double W = Overlay.ActualWidth, H = Overlay.ActualHeight;
        if (W <= 0 || H <= 0) return;

        if (d.Layout == ZoneLayout.SingleZone)
        {
            _zones = new[] { LedGeometry.Build(d)[0] };
            var z = _zones[0];
            var fill = new SolidColorBrush(Color.FromArgb(0x40, 0x4E, 0x8C, 0xFF));
            var rect = new Rectangle { Width = z.W * W, Height = z.H * H, Fill = fill, Stroke = AccentBrush, StrokeThickness = 2, RadiusX = 4, RadiusY = 4, Cursor = Cursors.SizeAll };
            Canvas.SetLeft(rect, z.X * W);
            Canvas.SetTop(rect, z.Y * H);
            Overlay.Children.Add(rect);
            _rects.Add((rect, fill));
            // Ручки по углам.
            foreach (var (hx, hy, cur) in new[] { (0.0, 0.0, Cursors.SizeNWSE), (1.0, 0.0, Cursors.SizeNESW), (0.0, 1.0, Cursors.SizeNESW), (1.0, 1.0, Cursors.SizeNWSE) })
            {
                var handle = new Ellipse { Width = 12, Height = 12, Fill = Brushes.White, Stroke = AccentBrush, StrokeThickness = 2, Cursor = cur, IsHitTestVisible = false };
                Canvas.SetLeft(handle, (z.X + z.W * hx) * W - 6);
                Canvas.SetTop(handle, (z.Y + z.H * hy) * H - 6);
                Overlay.Children.Add(handle);
            }
            return;
        }

        _zones = LedGeometry.Build(d);
        for (int i = 0; i < _zones.Length; i++)
        {
            var z = _zones[i];
            var fill = new SolidColorBrush(Colors.Transparent);
            var rect = new Rectangle
            {
                Width = Math.Max(1, z.W * W), Height = Math.Max(1, z.H * H),
                Fill = fill, Stroke = StrokeBrush, StrokeThickness = 0.6,
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(rect, z.X * W);
            Canvas.SetTop(rect, z.Y * H);
            Overlay.Children.Add(rect);
            _rects.Add((rect, fill));
        }

        // Метка первого диода и стрелка направления.
        if (_zones.Length > 2)
        {
            var z0 = _zones[0];
            var badge = new Border
            {
                Background = AccentBrush, CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 1, 6, 1),
                Child = new TextBlock { Text = "1", Foreground = Brushes.White, FontSize = 11, FontWeight = FontWeights.SemiBold },
                IsHitTestVisible = false,
            };
            Canvas.SetLeft(badge, Math.Clamp((z0.X + z0.W / 2) * W - 9, 0, W - 22));
            Canvas.SetTop(badge, Math.Clamp((z0.Y + z0.H / 2) * H - 9, 0, H - 20));
            Overlay.Children.Add(badge);

            var pts = new PointCollection();
            for (int i = 0; i < Math.Min(6, _zones.Length); i++)
                pts.Add(new Point((_zones[i].X + _zones[i].W / 2) * W, (_zones[i].Y + _zones[i].H / 2) * H));
            Overlay.Children.Add(new Polyline { Points = pts, Stroke = AccentBrush, StrokeThickness = 2, IsHitTestVisible = false, StrokeEndLineCap = PenLineCap.Triangle });
        }
    }

    private int HitTest(Point p)
    {
        double W = Overlay.ActualWidth, H = Overlay.ActualHeight;
        int best = -1;
        double bestDist = double.MaxValue;
        for (int i = 0; i < _zones.Length; i++)
        {
            var z = _zones[i];
            var r = new Rect(z.X * W, z.Y * H, z.W * W, z.H * H);
            if (!r.Contains(p)) continue;
            double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            double dist = (cx - p.X) * (cx - p.X) + (cy - p.Y) * (cy - p.Y);
            if (dist < bestDist)
            {
                bestDist = dist;
                best = i;
            }
        }
        return best;
    }

    private static string SideName(Side s) => s switch
    {
        Side.Top => "верх",
        Side.Right => "право",
        Side.Bottom => "низ",
        Side.Left => "лево",
        _ => "зона",
    };

    private void Overlay_MouseMove(object sender, MouseEventArgs e)
    {
        var d = Current;
        if (d == null) return;
        var p = e.GetPosition(Overlay);
        double W = Overlay.ActualWidth, H = Overlay.ActualHeight;

        if (d.Layout == ZoneLayout.SingleZone)
        {
            if (_drag != Drag.None && e.LeftButton == MouseButtonState.Pressed)
            {
                double dx = (p.X - _dragStart.X) / W, dy = (p.Y - _dragStart.Y) / H;
                var (x, y, w, h) = _zoneStart;
                switch (_drag)
                {
                    case Drag.Move: d.Zone.Set(x + dx, y + dy, w, h); break;
                    case Drag.ResizeBR: d.Zone.Set(x, y, w + dx, h + dy); break;
                    case Drag.ResizeTL: d.Zone.Set(x + dx, y + dy, w - dx, h - dy); break;
                    case Drag.ResizeTR: d.Zone.Set(x, y + dy, w + dx, h - dy); break;
                    case Drag.ResizeBL: d.Zone.Set(x + dx, y, w - dx, h + dy); break;
                }
            }
            var z = d.Zone;
            HoverText.Text = string.Create(CultureInfo.InvariantCulture,
                $"Зона: X {z.X:P0}, Y {z.Y:P0}, {z.W:P0} × {z.H:P0}. Тяните рамку или её углы.");
            return;
        }

        int idx = HitTest(p);
        if (idx != _hover)
        {
            if (_hover >= 0 && _hover < _rects.Count)
            {
                _rects[_hover].rect.Stroke = StrokeBrush;
                _rects[_hover].rect.StrokeThickness = 0.6;
            }
            _hover = idx;
            if (idx >= 0)
            {
                _rects[idx].rect.Stroke = Brushes.White;
                _rects[idx].rect.StrokeThickness = 2;
            }
        }
        HoverText.Text = idx >= 0 ? $"Диод №{idx + 1} из {_zones.Length} · {SideName(_zones[idx].Side)}" : "Наведите курсор на зону, чтобы увидеть номер диода";
        if (idx >= 0 && HighlightToggle.IsChecked == true) App.Engine.StartTest(d.Id, TestPattern.Highlight, 2, idx);
    }

    private void Overlay_MouseLeave(object sender, MouseEventArgs e)
    {
        if (_drag != Drag.None) return;
        if (_hover >= 0 && _hover < _rects.Count)
        {
            _rects[_hover].rect.Stroke = StrokeBrush;
            _rects[_hover].rect.StrokeThickness = 0.6;
        }
        _hover = -1;
    }

    private void Overlay_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var d = Current;
        if (d == null || d.Layout != ZoneLayout.SingleZone) return;
        var p = e.GetPosition(Overlay);
        double W = Overlay.ActualWidth, H = Overlay.ActualHeight;
        var z = d.Zone;
        var corners = new[]
        {
            (Drag.ResizeTL, new Point(z.X * W, z.Y * H)),
            (Drag.ResizeTR, new Point((z.X + z.W) * W, z.Y * H)),
            (Drag.ResizeBL, new Point(z.X * W, (z.Y + z.H) * H)),
            (Drag.ResizeBR, new Point((z.X + z.W) * W, (z.Y + z.H) * H)),
        };
        _drag = Drag.None;
        foreach (var (kind, pt) in corners)
            if ((pt - p).Length < 14) _drag = kind;
        if (_drag == Drag.None && new Rect(z.X * W, z.Y * H, z.W * W, z.H * H).Contains(p)) _drag = Drag.Move;
        if (_drag == Drag.None)
        {
            // Клик вне зоны — рисуем новую зону от этой точки.
            d.Zone.Set(p.X / W, p.Y / H, 0.05, 0.05);
            _drag = Drag.ResizeBR;
        }
        _dragStart = p;
        _zoneStart = (d.Zone.X, d.Zone.Y, d.Zone.W, d.Zone.H);
        Overlay.CaptureMouse();
    }

    private void Overlay_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _drag = Drag.None;
        Overlay.ReleaseMouseCapture();
    }

    private void Distribute_Click(object sender, RoutedEventArgs e)
    {
        var d = Current;
        if (d == null) return;
        var mon = MonitorInfo.Find(d.Monitor);
        var (top, right, bottom, left) = LedGeometry.Distribute(d.LedCount, mon?.Aspect ?? 16.0 / 9);
        d.Perimeter.Top = top;
        d.Perimeter.Right = right;
        d.Perimeter.Bottom = bottom;
        d.Perimeter.Left = left;
    }

    private void ZonePreset_Click(object sender, RoutedEventArgs e)
    {
        var d = Current;
        if (d == null) return;
        var v = ((string)((FrameworkElement)sender).Tag).Split(',').Select(s => double.Parse(s, CultureInfo.InvariantCulture)).ToArray();
        d.Zone.Set(v[0], v[1], v[2], v[3]);
    }

    private void Sides_Click(object sender, RoutedEventArgs e)
    {
        if (Current != null) App.Engine.StartTest(Current.Id, TestPattern.Sides, 15);
    }
}
