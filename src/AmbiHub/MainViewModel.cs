using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Windows.Media;
using AmbiHub.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmbiHub;

public sealed record ModeOption(LightMode Mode, string Title, string Description, string Icon, bool Enabled);

public sealed record Choice<T>(T Value, string Title)
{
    public override string ToString() => Title;
}

/// <summary>Обёртка устройства с «живыми» полями для интерфейса.</summary>
public partial class DeviceItem : ObservableObject
{
    public DeviceConfig Config { get; }

    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _state = "";
    [ObservableProperty] private bool _connected;
    [ObservableProperty] private string _fpsText = "";
    [ObservableProperty] private Brush _swatch = Brushes.Transparent;

    public DeviceItem(DeviceConfig config) => Config = config;

    public void Refresh(Engine engine)
    {
        var r = engine.Runtime(Config.Id);
        Status = r?.StatusText ?? (Config.Enabled ? "Запуск…" : "Отключено");
        State = Config.Enabled ? (r?.State ?? "") : "Выключено";
        Connected = r?.Connected ?? false;
        FpsText = r != null && r.Connected ? $"{r.Fps:0} к/с" : "";

        var prev = r?.Preview ?? Array.Empty<Rgb8>();
        if (prev.Length == 0)
        {
            Swatch = Brushes.Transparent;
            return;
        }
        if (prev.Length == 1 || Config.Layout == ZoneLayout.SingleZone)
        {
            var c = prev[0];
            Swatch = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
            return;
        }
        // Градиент по всей ленте для компактного превью.
        var stops = new GradientStopCollection();
        int steps = Math.Min(24, prev.Length);
        for (int i = 0; i < steps; i++)
        {
            var c = prev[i * prev.Length / steps];
            stops.Add(new GradientStop(Color.FromRgb(c.R, c.G, c.B), (double)i / (steps - 1)));
        }
        Swatch = new LinearGradientBrush(stops, 0);
    }
}

public partial class MainViewModel : ObservableObject
{
    public AppSettings Settings { get; }
    public Engine Engine { get; }
    public ProfileService Profiles { get; }
    public ObservableCollection<DeviceItem> Devices { get; } = new();

    [ObservableProperty] private DeviceItem? _selected;
    [ObservableProperty] private IReadOnlyList<ModeOption> _modeOptions = Array.Empty<ModeOption>();
    [ObservableProperty] private Profile? _activeProfile;

    public GeneralSettings General => Settings.General;

    public IReadOnlyList<Choice<StartCorner>> Corners { get; } = new[]
    {
        new Choice<StartCorner>(StartCorner.BottomRight, "Нижний правый"),
        new Choice<StartCorner>(StartCorner.BottomLeft, "Нижний левый"),
        new Choice<StartCorner>(StartCorner.TopLeft, "Верхний левый"),
        new Choice<StartCorner>(StartCorner.TopRight, "Верхний правый"),
    };

    public IReadOnlyList<Choice<ZoneColorMethod>> ZoneMethods { get; } = new[]
    {
        new Choice<ZoneColorMethod>(ZoneColorMethod.Average, "Средний цвет"),
        new Choice<ZoneColorMethod>(ZoneColorMethod.Dominant, "Преобладающий цвет"),
        new Choice<ZoneColorMethod>(ZoneColorMethod.Vivid, "Самый яркий и насыщенный"),
        new Choice<ZoneColorMethod>(ZoneColorMethod.Accent, "Акцентный цвет (k-means)"),
    };

    public IReadOnlyList<Choice<EffectKind>> EffectKinds { get; } = new[]
    {
        new Choice<EffectKind>(EffectKind.Rainbow, "Радуга"),
        new Choice<EffectKind>(EffectKind.ColorCycle, "Плавная смена цветов"),
        new Choice<EffectKind>(EffectKind.Breathing, "Дыхание"),
        new Choice<EffectKind>(EffectKind.Candle, "Свеча / камин"),
        new Choice<EffectKind>(EffectKind.Wave, "Волна"),
        new Choice<EffectKind>(EffectKind.Twinkle, "Мерцание звёзд"),
        new Choice<EffectKind>(EffectKind.Sunrise, "Рассвет"),
    };

    public IReadOnlyList<Choice<MusicKind>> MusicKinds { get; } = new[]
    {
        new Choice<MusicKind>(MusicKind.Spectrum, "Спектр по ленте"),
        new Choice<MusicKind>(MusicKind.BassPulse, "Пульс от баса"),
        new Choice<MusicKind>(MusicKind.Volume, "Индикатор громкости"),
    };

    public IReadOnlyList<Choice<WledProtocol>> WledProtocols { get; } = new[]
    {
        new Choice<WledProtocol>(WledProtocol.Dnrgb, "UDP DNRGB (порт 21324)"),
        new Choice<WledProtocol>(WledProtocol.Ddp, "DDP (порт 4048)"),
    };

    public IReadOnlyList<Choice<CaptureMethod>> CaptureMethods { get; } = new[]
    {
        new Choice<CaptureMethod>(CaptureMethod.Auto, "Автоматически (рекомендуется)"),
        new Choice<CaptureMethod>(CaptureMethod.Dxgi, "DXGI Desktop Duplication"),
        new Choice<CaptureMethod>(CaptureMethod.Wgc, "Windows Graphics Capture"),
        new Choice<CaptureMethod>(CaptureMethod.Gdi, "GDI (совместимый)"),
    };

    public IReadOnlyList<int> BaudRates { get; } = new[] { 115200, 230400, 250000, 460800, 500000, 1000000 };

    public MainViewModel(AppSettings settings, Engine engine, ProfileService profiles)
    {
        Settings = settings;
        Engine = engine;
        Profiles = profiles;
        foreach (var d in settings.Devices) Devices.Add(new DeviceItem(d));
        settings.Devices.CollectionChanged += OnDevicesChanged;
        Selected = Devices.FirstOrDefault();
        ActiveProfile = profiles.Active;
        profiles.ActiveChanged += () => ActiveProfile = profiles.Active;
    }

    private void OnDevicesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        var sel = Selected?.Config;
        Devices.Clear();
        foreach (var d in Settings.Devices) Devices.Add(new DeviceItem(d));
        Selected = Devices.FirstOrDefault(x => x.Config == sel) ?? Devices.LastOrDefault();
    }

    partial void OnSelectedChanged(DeviceItem? value) => UpdateModeOptions();

    partial void OnActiveProfileChanged(Profile? value)
    {
        if (value != null && value.Id != Settings.ActiveProfileId) Profiles.SwitchTo(value);
    }

    public void UpdateModeOptions()
    {
        bool wled = Selected?.Config.Kind == DeviceKind.Wled;
        ModeOptions = new[]
        {
            new ModeOption(LightMode.Ambilight, "Ambilight", "Цвета берутся с экрана", "", true),
            new ModeOption(LightMode.Static, "Статичный цвет", "Один цвет или оттенок белого", "", true),
            new ModeOption(LightMode.Effect, "Эффекты", "Радуга, дыхание, свеча, рассвет…", "", true),
            new ModeOption(LightMode.Music, "Светомузыка", "Реакция на звук компьютера", "", true),
            new ModeOption(LightMode.AmbilightMusic, "Ambilight + музыка", "Цвета экрана, яркость в такт звуку", "", true),
            new ModeOption(LightMode.WledNative, "Эффекты WLED", wled ? "Встроенные эффекты и пресеты WLED" : "Только для устройств WLED", "", wled),
            new ModeOption(LightMode.Off, "Выключено", "Лента не горит", "", true),
        };
    }

    public void RefreshLive()
    {
        foreach (var d in Devices) d.Refresh(Engine);
    }
}
