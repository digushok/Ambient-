using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AmbiHub.Core;

namespace AmbiHub.Controls;

/// <summary>Выбор цвета: HSV-ползунки, цветовая температура, HEX и быстрые цвета.</summary>
public partial class ColorPicker : UserControl
{
    public static readonly DependencyProperty HexProperty = DependencyProperty.Register(
        nameof(Hex), typeof(string), typeof(ColorPicker),
        new FrameworkPropertyMetadata("#FFFFFF", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnHexChanged));

    public string Hex
    {
        get => (string)GetValue(HexProperty);
        set => SetValue(HexProperty, value);
    }

    private static readonly string[] Presets =
    {
        "#FF2020", "#FF6A00", "#FFB000", "#FFE45C", "#7CFF4F", "#16D67C", "#00D5C8", "#2FA8FF",
        "#3D5BFF", "#8A4DFF", "#D84DFF", "#FF4FA3", "#FFFFFF", "#FFD9A8", "#FFB070", "#FF8A3C",
    };

    private bool _updating;
    private bool _kelvinActive;

    public ColorPicker()
    {
        InitializeComponent();
        foreach (var p in Presets)
        {
            var b = new Button { Style = (Style)FindResource("SwatchButton"), Background = (Brush)new BrushConverter().ConvertFrom(p)!, Tag = p, ToolTip = p };
            b.Click += (_, _) => Hex = (string)b.Tag;
            Swatches.Children.Add(b);
        }
        Loaded += (_, _) => SyncFromHex();
    }

    private static void OnHexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((ColorPicker)d).SyncFromHex();

    private void SyncFromHex()
    {
        if (_updating) return;
        _updating = true;
        var c = RgbF.FromHex(Hex);
        RgbF.ToHsv(c, out var h, out var s, out var v);
        Hue.Value = h * 360;
        Sat.Value = s * 100;
        Val.Value = v * 100;
        HexBox.Text = c.ToHex();
        UpdateVisuals(c);
        _updating = false;
    }

    private void UpdateVisuals(RgbF c)
    {
        var color = Color.FromRgb((byte)c.R, (byte)c.G, (byte)c.B);
        Preview.Background = new SolidColorBrush(color);
        Glow.Color = color;
        var pure = RgbF.FromHsv(Hue.Value / 360, 1, 1);
        Sat.Background = new LinearGradientBrush(Colors.White, Color.FromRgb((byte)pure.R, (byte)pure.G, (byte)pure.B), 0);
        var full = RgbF.FromHsv(Hue.Value / 360, Sat.Value / 100, 1);
        Val.Background = new LinearGradientBrush(Colors.Black, Color.FromRgb((byte)full.R, (byte)full.G, (byte)full.B), 0);
        KelvinText.Text = $"{Kelvin.Value:0} K";
    }

    private void Hsv_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_updating || !IsLoaded) return;
        _updating = true;
        var c = RgbF.FromHsv(Hue.Value / 360, Sat.Value / 100, Val.Value / 100);
        Hex = c.ToHex();
        HexBox.Text = Hex;
        UpdateVisuals(c);
        _updating = false;
    }

    private void Kelvin_PreviewMouseDown(object sender, MouseButtonEventArgs e) => _kelvinActive = true;

    private void Kelvin_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!IsLoaded) return;
        KelvinText.Text = $"{Kelvin.Value:0} K";
        if (!_kelvinActive) return;
        Hex = RgbF.FromKelvin(Kelvin.Value).ToHex();
    }

    private void HexBox_Commit(object sender, RoutedEventArgs e)
    {
        var c = RgbF.FromHex(HexBox.Text);
        if (HexBox.Text.Trim().TrimStart('#').Length == 6) Hex = c.ToHex();
        else HexBox.Text = Hex;
    }

    private void HexBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) HexBox_Commit(sender, e);
    }
}
