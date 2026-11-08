using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AmbiHub.Core;
using AmbiHub.Devices;

namespace AmbiHub.Views;

public partial class ModesPage : UserControl
{
    private readonly DispatcherTimer _meter;
    private readonly double[] _levels = new double[16];
    private string _loadedHost = "";

    private MainViewModel Vm => (MainViewModel)DataContext;

    public ModesPage()
    {
        InitializeComponent();
        _meter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        _meter.Tick += (_, _) => UpdateMeter();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _meter.Start();
                EnsureWledLists();
            }
            else _meter.Stop();
        };
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
                vm.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(MainViewModel.Selected)) EnsureWledLists();
                };
        };
        PresetBox.ItemsSource = new List<WledPreset> { new(0, "— без пресета —") };
    }

    private void UpdateMeter()
    {
        var mode = Vm.Selected?.Config.Mode.Mode;
        if (mode is not (LightMode.Music or LightMode.AmbilightMusic)) return;
        var bands = App.Engine.Audio.Bands;
        var arr = new double[bands.Length];
        for (int i = 0; i < bands.Length; i++) arr[i] = 2 + Math.Clamp(bands[i], 0, 1) * 42;
        Meter.ItemsSource = arr;
    }

    private void EnsureWledLists()
    {
        var d = Vm?.Selected?.Config;
        if (d == null || d.Kind != DeviceKind.Wled || string.IsNullOrWhiteSpace(d.Host)) return;
        if (_loadedHost == d.Host) return;
        _ = LoadWledAsync(d);
    }

    private bool _loading;

    /// <summary>Пишем выбор в настройки только когда список загружен (иначе ComboBox сбросил бы значение в -1).</summary>
    private void WledBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var m = Vm?.Selected?.Config.Mode;
        if (m == null || _loading) return;
        if (sender == EffectBox && EffectBox.SelectedIndex >= 0) m.WledEffect = EffectBox.SelectedIndex;
        if (sender == PaletteBox && PaletteBox.SelectedIndex >= 0) m.WledPalette = PaletteBox.SelectedIndex;
        if (sender == PresetBox && PresetBox.SelectedItem is WledPreset p) m.WledPreset = p.Id;
    }

    private async void LoadWled_Click(object sender, RoutedEventArgs e)
    {
        var d = Vm.Selected?.Config;
        if (d == null) return;
        _loadedHost = "";
        await LoadWledAsync(d);
    }

    private async Task LoadWledAsync(DeviceConfig d)
    {
        if (string.IsNullOrWhiteSpace(d.Host))
        {
            WledStatus.Text = "Сначала укажите IP-адрес WLED на странице «Устройства».";
            return;
        }
        WledStatus.Text = "Загрузка…";
        // Запоминаем выбор: при смене ItemsSource ComboBox может сбросить индекс.
        int fx = d.Mode.WledEffect, pal = d.Mode.WledPalette, ps = d.Mode.WledPreset;
        var effects = await WledApi.GetEffectsAsync(d.Host);
        var palettes = await WledApi.GetPalettesAsync(d.Host);
        var presets = await WledApi.GetPresetsAsync(d.Host);
        if (effects.Count == 0)
        {
            WledStatus.Text = $"WLED {d.Host} не отвечает.";
            return;
        }
        _loading = true;
        EffectBox.ItemsSource = effects;
        PaletteBox.ItemsSource = palettes;
        presets.Insert(0, new WledPreset(0, "— без пресета —"));
        PresetBox.ItemsSource = presets;
        d.Mode.WledEffect = fx;
        d.Mode.WledPalette = pal;
        d.Mode.WledPreset = ps;
        EffectBox.SelectedIndex = fx;
        PaletteBox.SelectedIndex = pal;
        PresetBox.SelectedValue = ps;
        _loading = false;
        _loadedHost = d.Host;
        WledStatus.Text = $"Эффектов: {effects.Count}, палитр: {palettes.Count}, пресетов: {presets.Count - 1}. Изменения сразу отправляются в WLED.";
    }
}
