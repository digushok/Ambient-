using System.Text.Json;
using System.Windows;
using AmbiHub.Audio;
using AmbiHub.Capture;
using AmbiHub.Devices;
using AmbiHub.Effects;

namespace AmbiHub.Core;

public enum TestPattern { None, Red, Green, Blue, White, Chase, Sides, Highlight }

/// <summary>Состояние одного устройства во время работы.</summary>
public sealed class DeviceRuntime
{
    public DeviceConfig Config { get; }
    public LedTransport? Transport;
    public string ConnKey = "";
    public RgbF[] Raw = Array.Empty<RgbF>();
    public RgbF[] Smooth = Array.Empty<RgbF>();
    public LedZone[] Zones = Array.Empty<LedZone>();
    public string GeomKey = "";
    public readonly EffectRenderer Effects = new();
    public readonly AccentState Accent = new();
    public float Fade = 1;
    public bool HardOff;
    public long LastOffKeepAlive;
    public string NativeKey = "";
    public long NativeChanged;

    public TestPattern Test;
    public long TestUntil;
    public int TestIndex;

    /// <summary>Последние отправленные цвета (для схемы в интерфейсе).</summary>
    public volatile Rgb8[] Preview = Array.Empty<Rgb8>();
    public string State = "";
    public bool Idle;

    public DeviceRuntime(DeviceConfig cfg) => Config = cfg;

    public string StatusText => Transport?.Status ?? (Config.Enabled ? "Запуск…" : "Отключено");
    public bool Connected => Transport?.Connected ?? false;
    public double Fps => Transport?.Fps ?? 0;
}

/// <summary>Главный цикл: захват → цвет по режиму → обработка → отправка на ленты.</summary>
public sealed class Engine : IDisposable
{
    private readonly AppSettings _settings;
    private readonly Dictionary<string, DeviceRuntime> _runtimes = new();
    private readonly Thread _thread;
    private volatile bool _stop;
    private volatile bool _suspended;
    private volatile bool _locked;

    public CaptureManager Captures { get; }
    public AudioAnalyzer Audio { get; } = new();
    /// <summary>Монитор, который нужно захватывать для предпросмотра в редакторе зон.</summary>
    public string? PreviewMonitor { get; set; }
    public double LoopFps { get; private set; }
    /// <summary>Время последнего прохода главного цикла (для обнаружения зависаний).</summary>
    public long Heartbeat { get; private set; } = Environment.TickCount64;

    public Engine(AppSettings settings)
    {
        _settings = settings;
        Captures = new CaptureManager(settings.General);
        _thread = new Thread(Loop) { IsBackground = true, Name = "Engine", Priority = ThreadPriority.AboveNormal };
    }

    public void Start() => _thread.Start();

    public DeviceRuntime? Runtime(string id)
    {
        lock (_runtimes) return _runtimes.TryGetValue(id, out var r) ? r : null;
    }

    public void StartTest(string deviceId, TestPattern pattern, int seconds = 10, int index = 0)
    {
        var r = Runtime(deviceId);
        if (r == null) return;
        r.Test = pattern;
        r.TestIndex = index;
        r.TestUntil = Environment.TickCount64 + seconds * 1000L;
    }

    public void StopTest(string deviceId)
    {
        var r = Runtime(deviceId);
        if (r != null) r.Test = TestPattern.None;
    }

    /// <summary>Сон/блокировка ПК: сразу гасим все ленты.</summary>
    public void SetSuspended(bool suspended)
    {
        _suspended = suspended;
        if (suspended) TurnOffAll();
    }

    public void SetLocked(bool locked)
    {
        _locked = locked;
        if (locked && _settings.General.OffOnLock) TurnOffAll();
    }

    /// <summary>Синхронно выключает все ленты (выключение ПК, выход из программы).</summary>
    public void TurnOffAll()
    {
        List<DeviceRuntime> list;
        lock (_runtimes) list = _runtimes.Values.ToList();
        Parallel.ForEach(list, r =>
        {
            try { r.Transport?.TurnOffNow(); } catch { }
            r.HardOff = true;
            r.Fade = 0;
        });
    }

    private void Loop()
    {
        long last = Environment.TickCount64;
        int ticks = 0;
        long fpsTick = last;
        double t0 = Environment.TickCount64 / 1000.0;
        while (!_stop)
        {
            long start = Environment.TickCount64;
            Heartbeat = start;
            double dt = Math.Clamp((start - last) / 1000.0, 0.001, 0.25);
            last = start;
            try
            {
                Tick(start / 1000.0 - t0, dt);
            }
            catch (Exception ex)
            {
                Log.Error("Ошибка в главном цикле", ex);
                Thread.Sleep(200);
            }
            ticks++;
            if (start - fpsTick >= 1000)
            {
                LoopFps = ticks * 1000.0 / (start - fpsTick);
                ticks = 0;
                fpsTick = start;
                Captures.Cleanup(TimeSpan.FromSeconds(3));
            }
            int period = 1000 / Math.Clamp(_settings.General.CaptureFps, 10, 120);
            long rest = period - (Environment.TickCount64 - start);
            if (rest > 0) Thread.Sleep((int)rest);
        }
    }

    private void SyncRuntimes(List<DeviceConfig> configs)
    {
        var removed = new List<DeviceRuntime>();
        lock (_runtimes)
        {
            foreach (var id in _runtimes.Keys.Where(id => configs.All(c => c.Id != id)).ToList())
            {
                removed.Add(_runtimes[id]);
                _runtimes.Remove(id);
            }
            foreach (var c in configs)
                if (!_runtimes.ContainsKey(c.Id)) _runtimes[c.Id] = new DeviceRuntime(c);
        }
        // Гасим и закрываем удалённые устройства вне блокировки: это может занять секунду-две.
        foreach (var r in removed)
        {
            try { r.Transport?.TurnOffNow(); } catch { }
            r.Transport?.Dispose();
        }
    }

    private void Tick(double t, double dt)
    {
        List<DeviceConfig> configs;
        lock (_settings) configs = _settings.Devices.ToList();
        SyncRuntimes(configs);

        bool needAudio = false;
        foreach (var cfg in configs)
        {
            var r = Runtime(cfg.Id);
            if (r == null) continue;
            if (cfg.Enabled && (cfg.Mode.Mode is LightMode.Music or LightMode.AmbilightMusic)) needAudio = true;
            try
            {
                ProcessDevice(r, t, dt);
            }
            catch (Exception ex)
            {
                r.State = "Ошибка: " + ex.Message;
                Log.Error($"{cfg.Name}: ошибка обработки", ex);
            }
        }
        Audio.Ensure(needAudio && _settings.General.MasterOn && !_suspended);

        if (PreviewMonitor != null) Captures.Get(PreviewMonitor);
    }

    private void EnsureTransport(DeviceRuntime r)
    {
        var cfg = r.Config;
        var key = cfg.Kind + "|" + cfg.ConnectionKey;
        if (!cfg.Enabled)
        {
            if (r.Transport != null)
            {
                try { r.Transport.TurnOffNow(); } catch { }
                r.Transport.Dispose();
                r.Transport = null;
            }
            r.ConnKey = "";
            return;
        }
        if (r.Transport != null && r.ConnKey == key) return;
        if (r.Transport != null)
        {
            try { r.Transport.TurnOffNow(); } catch { }
            r.Transport.Dispose();
        }
        r.Transport = cfg.Kind == DeviceKind.Adalight ? new AdalightTransport(cfg) : new WledTransport(cfg);
        r.ConnKey = key;
        r.HardOff = false;
        r.NativeKey = "";
    }

    private void ProcessDevice(DeviceRuntime r, double t, double dt)
    {
        var cfg = r.Config;
        EnsureTransport(r);
        if (r.Transport == null) { r.State = "Отключено"; r.Preview = Array.Empty<Rgb8>(); return; }

        // Автоопределённый COM-порт запоминаем в настройках.
        if (r.Transport is AdalightTransport ada && ada.DetectedPort != null && string.IsNullOrEmpty(cfg.PortName))
        {
            var port = ada.DetectedPort;
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                cfg.PortName = port;
                r.ConnKey = cfg.Kind + "|" + cfg.ConnectionKey;
            });
        }

        int n = Math.Max(1, cfg.LedCount);
        if (r.Raw.Length != n)
        {
            r.Raw = new RgbF[n];
            r.Smooth = new RgbF[n];
        }
        var geomKey = GeometryKey(cfg);
        if (geomKey != r.GeomKey)
        {
            r.Zones = LedGeometry.Build(cfg);
            r.GeomKey = geomKey;
        }

        var mode = cfg.Mode.Mode;
        bool test = r.Test != TestPattern.None && Environment.TickCount64 < r.TestUntil;
        if (!test) r.Test = TestPattern.None;

        r.Idle = !test && IsIdle(cfg);
        bool off = !test && (!_settings.General.MasterOn || _suspended || (_locked && _settings.General.OffOnLock)
                             || mode == LightMode.Off || r.Idle);

        // Собственные эффекты WLED: только отправляем настройки, поток не шлём.
        if (!test && !off && mode == LightMode.WledNative && cfg.Kind == DeviceKind.Wled)
        {
            r.HardOff = false;
            ApplyWledNative(r);
            r.State = "Эффект WLED";
            r.Preview = new[] { Rgb8.From(RgbF.FromHex(cfg.Mode.WledColor)) };
            return;
        }
        r.NativeKey = "";

        // Плавное затухание при выключении/сне и появление при включении.
        float fadeTarget = off ? 0 : 1;
        float fadeSpeed = off ? 1.2f : 2.5f;
        r.Fade = fadeTarget > r.Fade ? Math.Min(1, r.Fade + (float)dt * fadeSpeed) : Math.Max(0, r.Fade - (float)dt * fadeSpeed);

        if (off && r.Fade <= 0)
        {
            r.State = r.Idle ? "Сон" : !_settings.General.MasterOn ? "Выключено" : mode == LightMode.Off ? "Режим «Выключено»" : "Пауза";
            Array.Clear(r.Smooth);
            r.Preview = new Rgb8[n];
            if (!r.HardOff)
            {
                r.HardOff = true;
                r.Transport.Submit(new Rgb8[n]);
                if (r.Transport is WledTransport) r.Transport.SetPower(false);
            }
            // Adalight: держим ленту чёрной (раз в секунду), WLED выключен через API.
            if (r.Transport is AdalightTransport && Environment.TickCount64 - r.LastOffKeepAlive > 1000)
            {
                r.LastOffKeepAlive = Environment.TickCount64;
                r.Transport.Submit(new Rgb8[n]);
            }
            return;
        }
        if (r.HardOff)
        {
            r.HardOff = false;
            if (r.Transport is WledTransport) r.Transport.SetPower(true);
        }

        if (test)
        {
            RenderTest(r, t);
            r.State = "Проверка";
            // В проверке учитываем баланс белого и яркость, чтобы по белому можно было калибровать ленту.
            var cs0 = cfg.Color;
            float k = (float)(cs0.Brightness / 100.0);
            float wr = (float)(cs0.WhiteR / 100.0) * k, wg = (float)(cs0.WhiteG / 100.0) * k, wb = (float)(cs0.WhiteB / 100.0) * k;
            var outT = new Rgb8[n];
            for (int i = 0; i < n; i++) outT[i] = Rgb8.From(new RgbF(r.Raw[i].R * wr, r.Raw[i].G * wg, r.Raw[i].B * wb));
            Array.Copy(r.Raw, r.Smooth, n);
            r.Preview = outT;
            r.Transport.Submit(outT);
            return;
        }

        bool ambi = mode is LightMode.Ambilight or LightMode.AmbilightMusic;
        if (mode == LightMode.WledNative) mode = LightMode.Ambilight; // для Arduino этот режим недоступен
        switch (mode)
        {
            case LightMode.Ambilight:
            case LightMode.AmbilightMusic:
                ambi = true;
                SampleScreen(r, dt);
                if (mode == LightMode.AmbilightMusic)
                {
                    float k = EffectRenderer.MusicBrightness(cfg.Mode, Audio);
                    for (int i = 0; i < n; i++) r.Raw[i] = r.Raw[i] * k;
                }
                break;
            case LightMode.Static:
            {
                var c = RgbF.FromHex(cfg.Mode.StaticColor);
                for (int i = 0; i < n; i++) r.Raw[i] = c;
                break;
            }
            case LightMode.Effect:
                r.Effects.RenderEffect(cfg.Mode, r.Raw, t, dt);
                break;
            case LightMode.Music:
                r.Effects.RenderMusic(cfg.Mode, r.Raw, Audio, t);
                break;
        }

        var cs = cfg.Color;
        double tau = mode switch
        {
            // Акцентный цвет уже сглажен своим временем перехода — второй раз не сглаживаем.
            LightMode.Ambilight when cfg.ZoneMethod == ZoneColorMethod.Accent => 0,
            LightMode.Ambilight => cs.Smoothing / 100.0 * 0.6,
            LightMode.AmbilightMusic => cs.Smoothing / 100.0 * 0.25,
            LightMode.Music => 0.02,
            LightMode.Effect => 0.03,
            _ => 0.25,
        };
        float alpha = tau <= 0.001 ? 1 : (float)(1 - Math.Exp(-dt / tau));
        var output = new Rgb8[n];
        ColorPipeline.Process(r.Raw, r.Smooth, output, cs, ambi, alpha, r.Fade);
        r.Preview = output;
        r.State = ModeTitle(cfg.Mode.Mode);
        r.Transport.Submit(output);
    }

    private void SampleScreen(DeviceRuntime r, double dt)
    {
        var cfg = r.Config;
        var cap = Captures.Get(cfg.Monitor);
        var zones = r.Zones;
        var raw = r.Raw;
        var method = cfg.ZoneMethod;
        bool letterbox = cfg.Color.Letterbox;
        bool single = cfg.Layout == ZoneLayout.SingleZone;
        var accent = cfg.Accent;
        cap.WithFrame((f, box) =>
        {
            var b = letterbox ? box : ContentBox.Full;
            int count = Math.Min(zones.Length, raw.Length);
            if (method == ZoneColorMethod.Accent)
                r.Accent.Ensure(single ? 1 : count, Math.Clamp(accent.Clusters, 2, 8));
            if (single && count > 0)
            {
                // Одна зона — считаем цвет один раз для всех диодов.
                var c = method == ZoneColorMethod.Accent
                    ? AccentColor.Sample(f, zones[0], b, accent, r.Accent, 0, dt)
                    : FrameSampler.Sample(f, zones[0], b, method);
                for (int i = 0; i < count; i++) raw[i] = c;
                return;
            }
            for (int i = 0; i < count; i++)
                raw[i] = method == ZoneColorMethod.Accent
                    ? AccentColor.Sample(f, zones[i], b, accent, r.Accent, i, dt)
                    : FrameSampler.Sample(f, zones[i], b, method);
        });
    }

    private bool IsIdle(DeviceConfig cfg)
    {
        var idle = cfg.Idle;
        if (idle.TimeoutSec <= 0) return false;
        var limit = TimeSpan.FromSeconds(idle.TimeoutSec);
        if (idle.OnNoInput && Native.IdleSeconds() > idle.TimeoutSec) return true;
        if (idle.OnBlackScreen || idle.OnStaticImage)
        {
            var cap = Captures.Get(cfg.Monitor);
            var now = DateTime.Now;
            if (idle.OnBlackScreen && now - cap.LastNonBlack > limit) return true;
            if (idle.OnStaticImage && now - cap.LastChange > limit) return true;
        }
        return false;
    }

    private void RenderTest(DeviceRuntime r, double t)
    {
        int n = r.Raw.Length;
        switch (r.Test)
        {
            case TestPattern.Red: Fill(r.Raw, new RgbF(255, 0, 0)); break;
            case TestPattern.Green: Fill(r.Raw, new RgbF(0, 255, 0)); break;
            case TestPattern.Blue: Fill(r.Raw, new RgbF(0, 0, 255)); break;
            case TestPattern.White: Fill(r.Raw, new RgbF(255, 255, 255)); break;
            case TestPattern.Chase:
            {
                int pos = (int)(t * 12) % n;
                for (int i = 0; i < n; i++)
                {
                    int d = (pos - i + n) % n;
                    r.Raw[i] = d == 0 ? new RgbF(255, 255, 255) : d < 4 ? new RgbF(0, 90 / d, 255 / d) : RgbF.Black;
                }
                break;
            }
            case TestPattern.Sides:
            {
                for (int i = 0; i < n; i++)
                {
                    var side = i < r.Zones.Length ? r.Zones[i].Side : Side.Zone;
                    r.Raw[i] = side switch
                    {
                        Side.Top => new RgbF(0, 80, 255),
                        Side.Right => new RgbF(0, 255, 60),
                        Side.Bottom => new RgbF(255, 0, 0),
                        Side.Left => new RgbF(255, 200, 0),
                        _ => new RgbF(255, 255, 255),
                    };
                }
                // Первый диод мигает белым — видно, откуда начинается лента.
                if ((int)(t * 3) % 2 == 0) r.Raw[0] = new RgbF(255, 255, 255);
                break;
            }
            case TestPattern.Highlight:
            {
                Fill(r.Raw, new RgbF(6, 6, 10));
                int idx = Math.Clamp(r.TestIndex, 0, n - 1);
                r.Raw[idx] = new RgbF(255, 255, 255);
                break;
            }
        }
    }

    private static void Fill(RgbF[] a, RgbF c)
    {
        for (int i = 0; i < a.Length; i++) a[i] = c;
    }

    private void ApplyWledNative(DeviceRuntime r)
    {
        var m = r.Config.Mode;
        var key = JsonSerializer.Serialize(WledApi.EffectState(m));
        if (key == r.NativeKey) return;
        // Небольшая задержка, чтобы не слать запрос на каждое движение ползунка.
        if (r.NativeChanged == 0) { r.NativeChanged = Environment.TickCount64; return; }
        if (Environment.TickCount64 - r.NativeChanged < 250) return;
        r.NativeChanged = 0;
        r.NativeKey = key;
        var host = r.Config.Host;
        _ = WledApi.PostStateAsync(host, WledApi.EffectState(m));
    }

    private static string GeometryKey(DeviceConfig c)
    {
        var p = c.Perimeter;
        var z = c.Zone;
        return $"{c.Layout}|{c.LedCount}|{p.Top},{p.Right},{p.Bottom},{p.Left},{p.Start},{p.Clockwise},{p.Depth:F2},{p.Margin:F2},{p.Offset}|{z.X:F3},{z.Y:F3},{z.W:F3},{z.H:F3}";
    }

    public static string ModeTitle(LightMode m) => m switch
    {
        LightMode.Ambilight => "Ambilight",
        LightMode.Static => "Статичный цвет",
        LightMode.Effect => "Эффект",
        LightMode.Music => "Светомузыка",
        LightMode.AmbilightMusic => "Ambilight + музыка",
        LightMode.WledNative => "Эффект WLED",
        _ => "Выключено",
    };

    public void Dispose()
    {
        _stop = true;
        if (_thread.IsAlive) _thread.Join(1000);
        TurnOffAll();
        lock (_runtimes)
        {
            foreach (var r in _runtimes.Values) r.Transport?.Dispose();
            _runtimes.Clear();
        }
        Captures.Dispose();
        Audio.Dispose();
    }
}
