using AmbiHub.Core;

namespace AmbiHub.Capture;

/// <summary>Поток захвата одного монитора с автоматическим переключением способа захвата.</summary>
public sealed class MonitorCapture : IDisposable
{
    private readonly string _deviceName;
    private readonly GeneralSettings _general;
    private readonly Thread _thread;
    private readonly object _sync = new();
    private volatile bool _stop;
    private Frame? _published;
    private ContentBox _box = ContentBox.Full;
    private ContentBox _candidateBox = ContentBox.Full;
    private int _candidateCount;

    public string MethodName { get; private set; } = "—";
    public string? LastError { get; private set; }
    public double Fps { get; private set; }
    public DateTime LastChange { get; private set; } = DateTime.Now;
    public DateTime LastNonBlack { get; private set; } = DateTime.Now;
    public DateTime LastUse { get; set; } = DateTime.Now;
    public MonitorInfo? Monitor { get; private set; }

    public MonitorCapture(string deviceName, GeneralSettings general)
    {
        _deviceName = deviceName;
        _general = general;
        _thread = new Thread(Run) { IsBackground = true, Name = "Capture " + deviceName, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    /// <summary>Выполняет действие с последним кадром под блокировкой (кадр не меняется во время чтения).</summary>
    public bool WithFrame(Action<Frame, ContentBox> action)
    {
        lock (_sync)
        {
            if (_published == null) return false;
            action(_published, _box);
            return true;
        }
    }

    public Frame? CopyFrame()
    {
        lock (_sync)
        {
            if (_published == null) return null;
            var f = new Frame(_published.Width, _published.Height);
            Buffer.BlockCopy(_published.Pixels, 0, f.Pixels, 0, f.Pixels.Length);
            return f;
        }
    }

    private IEnumerable<CaptureMethod> Order()
    {
        return _general.Capture switch
        {
            CaptureMethod.Dxgi => new[] { CaptureMethod.Dxgi },
            CaptureMethod.Wgc => new[] { CaptureMethod.Wgc },
            CaptureMethod.Gdi => new[] { CaptureMethod.Gdi },
            _ => new[] { CaptureMethod.Dxgi, CaptureMethod.Wgc, CaptureMethod.Gdi },
        };
    }

    private static IScreenCapture Create(CaptureMethod m, MonitorInfo mon) => m switch
    {
        CaptureMethod.Wgc => new WgcCapture(mon),
        CaptureMethod.Gdi => new GdiCapture(mon),
        _ => new DxgiCapture(mon),
    };

    private void Run()
    {
        IScreenCapture? cap = null;
        CaptureMethod current = CaptureMethod.Dxgi;
        CaptureMethod requested = _general.Capture;
        int failures = 0;
        long fallbackSince = 0;
        Frame? work = null;
        int frames = 0;
        long fpsTick = Environment.TickCount64;

        while (!_stop)
        {
            try
            {
                if (requested != _general.Capture)
                {
                    requested = _general.Capture;
                    cap?.Dispose(); cap = null; failures = 0;
                }

                // В авто-режиме периодически пробуем вернуться на DXGI.
                if (cap != null && _general.Capture == CaptureMethod.Auto && current != CaptureMethod.Dxgi
                    && Environment.TickCount64 - fallbackSince > 30000)
                {
                    try
                    {
                        var mon = MonitorInfo.Find(_deviceName);
                        if (mon != null)
                        {
                            var dx = new DxgiCapture(mon);
                            cap.Dispose();
                            cap = dx;
                            current = CaptureMethod.Dxgi;
                            MethodName = cap.Name;
                            Log.Info($"Захват {_deviceName}: вернулись на {cap.Name}");
                        }
                    }
                    catch { fallbackSince = Environment.TickCount64; }
                }

                if (cap == null)
                {
                    Monitor = MonitorInfo.Find(_deviceName);
                    if (Monitor == null) { MethodName = "монитор не найден"; Thread.Sleep(1000); continue; }
                    var methods = Order().ToArray();
                    // После нескольких неудач подряд переходим к следующему способу.
                    int idx = Math.Min(failures / 3, methods.Length - 1);
                    current = methods[idx];
                    try
                    {
                        cap = Create(current, Monitor);
                        MethodName = cap.Name;
                        LastError = null;
                        if (idx > 0) fallbackSince = Environment.TickCount64;
                        Log.Info($"Захват {Monitor.DeviceName}: {cap.Name}");
                    }
                    catch (Exception ex)
                    {
                        failures++;
                        LastError = ex.Message;
                        if (failures % 3 == 1) Log.Warn($"Захват {current}: {ex.Message}");
                        if (failures >= methods.Length * 3) failures = methods.Length * 3 - 1;
                        Thread.Sleep(300);
                        continue;
                    }
                }

                int fps = Math.Clamp(_general.CaptureFps, 10, 144);
                long start = Environment.TickCount64;
                bool updated = cap.Capture(Math.Max(5, 1000 / fps), ref work);
                if (updated && work != null)
                {
                    failures = 0;
                    work.ComputeStats();
                    work.Time = DateTime.Now;
                    lock (_sync)
                    {
                        if (_published == null || work.Signature != _published.Signature) LastChange = DateTime.Now;
                        if (work.AvgLuma > 3) LastNonBlack = DateTime.Now;
                        UpdateLetterbox(work);
                        (_published, work) = (work, _published);
                    }
                    frames++;
                }

                // Картинка не менялась, но она не чёрная — это не «чёрный экран».
                if (!updated)
                {
                    lock (_sync)
                        if (_published != null && _published.AvgLuma > 3) LastNonBlack = DateTime.Now;
                }

                long now = Environment.TickCount64;
                if (now - fpsTick >= 1000)
                {
                    Fps = frames * 1000.0 / (now - fpsTick);
                    frames = 0;
                    fpsTick = now;
                }
                long spent = Environment.TickCount64 - start;
                long rest = 1000 / fps - spent;
                if (rest > 1) Thread.Sleep((int)rest);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Log.Warn($"Захват {_deviceName}: {ex.Message}");
                cap?.Dispose();
                cap = null;
                failures++;
                Thread.Sleep(200);
            }
        }
        cap?.Dispose();
    }

    /// <summary>Чёрные полосы меняем только если они стабильны несколько кадров подряд.</summary>
    private void UpdateLetterbox(Frame f)
    {
        var b = FrameSampler.DetectLetterbox(f);
        if (Close(b, _candidateBox)) _candidateCount++;
        else { _candidateBox = b; _candidateCount = 0; }
        if (_candidateCount > 20 && !Close(_candidateBox, _box)) _box = _candidateBox;
    }

    private static bool Close(ContentBox a, ContentBox b) =>
        Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01 && Math.Abs(a.W - b.W) < 0.02 && Math.Abs(a.H - b.H) < 0.02;

    public ContentBox Box => _box;

    public void Dispose()
    {
        _stop = true;
        _thread.Join(1500);
    }
}

/// <summary>Держит потоки захвата только для тех мониторов, которые сейчас нужны.</summary>
public sealed class CaptureManager : IDisposable
{
    private readonly GeneralSettings _general;
    private readonly Dictionary<string, MonitorCapture> _captures = new(StringComparer.OrdinalIgnoreCase);

    public CaptureManager(GeneralSettings general) => _general = general;

    public static string Normalize(string monitor) =>
        string.IsNullOrEmpty(monitor) ? (MonitorInfo.Find("")?.DeviceName ?? "") : monitor;

    public MonitorCapture Get(string monitor)
    {
        var key = Normalize(monitor);
        lock (_captures)
        {
            if (!_captures.TryGetValue(key, out var c))
            {
                c = new MonitorCapture(key, _general);
                _captures[key] = c;
            }
            c.LastUse = DateTime.Now;
            return c;
        }
    }

    public IReadOnlyList<MonitorCapture> Active
    {
        get { lock (_captures) return _captures.Values.ToList(); }
    }

    /// <summary>Останавливает захват мониторов, которые давно никто не запрашивал.</summary>
    public void Cleanup(TimeSpan idle)
    {
        List<MonitorCapture> remove;
        lock (_captures)
        {
            remove = _captures.Values.Where(c => DateTime.Now - c.LastUse > idle).ToList();
            foreach (var c in remove)
                foreach (var kv in _captures.Where(kv => kv.Value == c).ToList()) _captures.Remove(kv.Key);
        }
        foreach (var c in remove) c.Dispose();
    }

    public void Dispose()
    {
        lock (_captures)
        {
            foreach (var c in _captures.Values) c.Dispose();
            _captures.Clear();
        }
    }
}
