using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AmbiHub.Core;

public enum DeviceKind { Adalight, Wled }

public enum ZoneLayout { Perimeter, SingleZone }

public enum StartCorner { BottomRight, BottomLeft, TopLeft, TopRight }

public enum ZoneColorMethod { Average, Dominant, Vivid, Accent }

public enum WledProtocol { Dnrgb, Ddp }

public enum LightMode { Ambilight, Static, Effect, Music, AmbilightMusic, WledNative, Off }

public enum EffectKind { Rainbow, ColorCycle, Breathing, Candle, Wave, Twinkle, Sunrise }

public enum MusicKind { Spectrum, BassPulse, Volume }

public enum CaptureMethod { Auto, Dxgi, Wgc, Gdi }

/// <summary>Раскладка ленты по периметру экрана.</summary>
public partial class PerimeterLayout : ObservableObject
{
    [ObservableProperty] private int _bottom = 51;
    [ObservableProperty] private int _left = 22;
    [ObservableProperty] private int _top = 51;
    [ObservableProperty] private int _right = 22;
    [ObservableProperty] private StartCorner _start = StartCorner.BottomRight;
    [ObservableProperty] private bool _clockwise = true;
    /// <summary>Глубина зоны захвата, % от соответствующей стороны экрана.</summary>
    [ObservableProperty] private double _depth = 12;
    /// <summary>Отступ зоны от края экрана, %.</summary>
    [ObservableProperty] private double _margin = 0;
    /// <summary>Сдвиг начала ленты на N диодов.</summary>
    [ObservableProperty] private int _offset = 0;

    [JsonIgnore] public int Total => Bottom + Left + Top + Right;

    partial void OnBottomChanged(int value) => OnPropertyChanged(nameof(Total));
    partial void OnLeftChanged(int value) => OnPropertyChanged(nameof(Total));
    partial void OnTopChanged(int value) => OnPropertyChanged(nameof(Total));
    partial void OnRightChanged(int value) => OnPropertyChanged(nameof(Total));
}

/// <summary>Прямоугольная зона захвата в долях экрана (0..1).</summary>
public partial class ZoneRect : ObservableObject
{
    [ObservableProperty] private double _x = 0;
    [ObservableProperty] private double _y = 0;
    [ObservableProperty] private double _w = 1;
    [ObservableProperty] private double _h = 1;

    public void Set(double x, double y, double w, double h)
    {
        W = Math.Clamp(w, 0.02, 1);
        H = Math.Clamp(h, 0.02, 1);
        X = Math.Clamp(x, 0, 1 - W);
        Y = Math.Clamp(y, 0, 1 - H);
    }
}

public partial class ColorSettings : ObservableObject
{
    [ObservableProperty] private double _brightness = 100;   // 0..100 %
    [ObservableProperty] private double _saturation = 110;   // 0..200 %
    [ObservableProperty] private double _gamma = 1.6;        // 0.5..3
    [ObservableProperty] private double _smoothing = 45;     // 0..100
    [ObservableProperty] private double _whiteR = 100;       // 0..100 %
    [ObservableProperty] private double _whiteG = 100;
    [ObservableProperty] private double _whiteB = 100;
    [ObservableProperty] private double _blackThreshold = 6; // 0..60
    [ObservableProperty] private bool _letterbox = true;

    public ColorSettings Clone() => (ColorSettings)MemberwiseClone();
}

/// <summary>Параметры режима «Акцентный цвет» (k-means по зоне захвата).</summary>
public partial class AccentSettings : ObservableObject
{
    [ObservableProperty] private int _clusters = 4;               // число кластеров, 2..8
    [ObservableProperty] private double _areaWeight = 0.2;        // a — степень доли площади
    [ObservableProperty] private double _saturationWeight = 1.2;  // b — степень насыщенности
    [ObservableProperty] private double _brightnessWeight = 2.0;  // c — степень яркости
    [ObservableProperty] private double _minBrightness = 12;      // %, темнее — кластер не участвует
    [ObservableProperty] private double _minSaturation = 15;      // %, серее — кластер не участвует
    [ObservableProperty] private double _transition = 0.6;        // с, время перехода к новому цвету
}

public partial class ModeSettings : ObservableObject
{
    [ObservableProperty] private LightMode _mode = LightMode.Ambilight;
    [ObservableProperty] private string _staticColor = "#FFB070";
    [ObservableProperty] private EffectKind _effect = EffectKind.Rainbow;
    [ObservableProperty] private double _effectSpeed = 40;       // 0..100
    [ObservableProperty] private string _effectColor = "#4E8CFF";
    [ObservableProperty] private bool _effectUseColor = false;
    [ObservableProperty] private double _sunriseMinutes = 15;
    [ObservableProperty] private MusicKind _music = MusicKind.Spectrum;
    [ObservableProperty] private double _musicSensitivity = 60;  // 0..100
    [ObservableProperty] private string _musicColor = "#FF4060";
    [ObservableProperty] private bool _musicRainbow = true;
    [ObservableProperty] private int _wledEffect = 0;
    [ObservableProperty] private int _wledPalette = 0;
    [ObservableProperty] private int _wledSpeed = 128;
    [ObservableProperty] private int _wledIntensity = 128;
    [ObservableProperty] private int _wledBrightness = 200;
    [ObservableProperty] private string _wledColor = "#FFA040";
    [ObservableProperty] private int _wledPreset = 0;            // 0 = не использовать пресет

    public ModeSettings Clone() => (ModeSettings)MemberwiseClone();
}

public partial class IdleSettings : ObservableObject
{
    /// <summary>Секунды до сна, 0 = никогда.</summary>
    [ObservableProperty] private int _timeoutSec = 60;
    [ObservableProperty] private bool _onBlackScreen = true;
    [ObservableProperty] private bool _onStaticImage = false;
    [ObservableProperty] private bool _onNoInput = false;
}

public partial class DeviceConfig : ObservableObject
{
    [ObservableProperty] private string _id = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = "Устройство";
    [ObservableProperty] private DeviceKind _kind;
    [ObservableProperty] private bool _enabled = true;

    // Adalight
    [ObservableProperty] private string _portName = "";
    [ObservableProperty] private int _baudRate = 115200;

    // WLED
    [ObservableProperty] private string _host = "";
    [ObservableProperty] private WledProtocol _protocol = WledProtocol.Dnrgb;
    [ObservableProperty] private int _startIndex = 0;

    [ObservableProperty] private int _ledCount = 146;
    [ObservableProperty] private int _maxFps = 60;

    /// <summary>Имя монитора (\\.\DISPLAY1), пусто = основной.</summary>
    [ObservableProperty] private string _monitor = "";
    [ObservableProperty] private ZoneLayout _layout = ZoneLayout.Perimeter;
    [ObservableProperty] private ZoneColorMethod _zoneMethod = ZoneColorMethod.Average;

    public PerimeterLayout Perimeter { get; set; } = new();
    public ZoneRect Zone { get; set; } = new();
    public AccentSettings Accent { get; set; } = new();
    public ColorSettings Color { get; set; } = new();
    public ModeSettings Mode { get; set; } = new();
    public IdleSettings Idle { get; set; } = new();

    [JsonIgnore] public string KindTitle => Kind == DeviceKind.Adalight ? "Arduino · Adalight (USB)" : "WLED · Wi-Fi";
    [JsonIgnore] public string ConnectionKey => Kind == DeviceKind.Adalight ? $"A|{PortName}|{BaudRate}" : $"W|{Host}|{Protocol}";
}

public partial class HotkeySetting : ObservableObject
{
    [ObservableProperty] private bool _enabled = true;
    [ObservableProperty] private int _modifiers;   // MOD_ALT=1, MOD_CONTROL=2, MOD_SHIFT=4, MOD_WIN=8
    [ObservableProperty] private int _key;         // виртуальный код клавиши

    [JsonIgnore] public string Display => HotkeyText.Format(Modifiers, Key);
    partial void OnModifiersChanged(int value) => OnPropertyChanged(nameof(Display));
    partial void OnKeyChanged(int value) => OnPropertyChanged(nameof(Display));
}

public partial class GeneralSettings : ObservableObject
{
    [ObservableProperty] private bool _autoStart = false;
    [ObservableProperty] private bool _startMinimized = false;
    [ObservableProperty] private bool _closeToTray = true;
    [ObservableProperty] private CaptureMethod _capture = CaptureMethod.Auto;
    [ObservableProperty] private int _captureFps = 60;
    [ObservableProperty] private bool _offOnLock = true;
    [ObservableProperty] private bool _masterOn = true;
    [ObservableProperty] private bool _autoProfiles = true;
    public HotkeySetting HotkeyToggle { get; set; } = new() { Modifiers = 2 | 1, Key = 0x4C };      // Ctrl+Alt+L
    public HotkeySetting HotkeyNextProfile { get; set; } = new() { Modifiers = 2 | 1, Key = 0x50 }; // Ctrl+Alt+P
}

public class DeviceProfileData
{
    public ModeSettings Mode { get; set; } = new();
    public ColorSettings Color { get; set; } = new();
    public bool Enabled { get; set; } = true;
}

public partial class Profile : ObservableObject
{
    [ObservableProperty] private string _id = Guid.NewGuid().ToString("N")[..8];
    [ObservableProperty] private string _name = "Профиль";
    /// <summary>Имена процессов через запятую (game.exe, vlc.exe).</summary>
    [ObservableProperty] private string _processes = "";
    public Dictionary<string, DeviceProfileData> Devices { get; set; } = new();
}

public class AppSettings
{
    public int Version { get; set; } = 1;
    public ObservableCollection<DeviceConfig> Devices { get; set; } = new();
    public ObservableCollection<Profile> Profiles { get; set; } = new();
    public string DefaultProfileId { get; set; } = "";
    public string ActiveProfileId { get; set; } = "";
    public GeneralSettings General { get; set; } = new();

    public static AppSettings CreateDefault()
    {
        var s = new AppSettings();
        s.Devices.Add(new DeviceConfig
        {
            Name = "Монитор (Arduino)",
            Kind = DeviceKind.Adalight,
            LedCount = 146,
            Layout = ZoneLayout.Perimeter,
            MaxFps = 60,
        });
        var wled = new DeviceConfig
        {
            Name = "Полка (WLED)",
            Kind = DeviceKind.Wled,
            LedCount = 1,
            Layout = ZoneLayout.SingleZone,
            ZoneMethod = ZoneColorMethod.Vivid,
            MaxFps = 60,
        };
        wled.Color.Smoothing = 70;
        wled.Color.Saturation = 130;
        wled.Color.Gamma = 2.0;
        s.Devices.Add(wled);
        var def = new Profile { Name = "Основной" };
        s.Profiles.Add(def);
        s.DefaultProfileId = def.Id;
        s.ActiveProfileId = def.Id;
        return s;
    }
}
