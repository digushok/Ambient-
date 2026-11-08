using AmbiHub.Core;

namespace AmbiHub.Devices;

/// <summary>
/// Базовый класс канала связи с лентой: свой поток, всегда отправляется самый свежий кадр,
/// старые кадры отбрасываются (чтобы не копилась задержка).
/// </summary>
public abstract class LedTransport : IDisposable
{
    private readonly Thread _thread;
    private readonly AutoResetEvent _signal = new(false);
    private readonly object _sync = new();
    protected readonly object WriteLock = new();
    private Rgb8[]? _pending;
    private volatile bool _stop;
    private int _sent;
    private long _fpsTick = Environment.TickCount64;

    protected DeviceConfig Config { get; }

    public bool Connected { get; protected set; }
    public string Status { get; protected set; } = "Подключение…";
    public double Fps { get; private set; }

    protected LedTransport(DeviceConfig config)
    {
        Config = config;
        _thread = new Thread(Run) { IsBackground = true, Name = "LED " + config.Name };
    }

    protected void StartWorker() => _thread.Start();

    public void Submit(Rgb8[] colors)
    {
        lock (_sync) _pending = colors;
        _signal.Set();
    }

    /// <summary>Минимальный интервал между кадрами, мс (ограничение канала).</summary>
    protected virtual double MinIntervalMs => 1000.0 / Math.Clamp(Config.MaxFps, 1, 240);

    protected abstract bool EnsureOpen();
    protected abstract void Write(Rgb8[] colors);
    protected abstract void CloseChannel();

    private void Run()
    {
        long lastSend = 0;
        long lastRetry = -10000;
        while (!_stop)
        {
            _signal.WaitOne(250);
            if (_stop) break;

            if (!Connected)
            {
                if (Environment.TickCount64 - lastRetry < 2000) continue;
                lastRetry = Environment.TickCount64;
                try
                {
                    if (!EnsureOpen()) continue;
                }
                catch (Exception ex)
                {
                    Status = ex.Message;
                    Connected = false;
                    continue;
                }
            }

            Rgb8[]? frame;
            lock (_sync) { frame = _pending; _pending = null; }
            if (frame == null) continue;

            var wait = MinIntervalMs - (Environment.TickCount64 - lastSend);
            if (wait > 1) Thread.Sleep((int)wait);
            lock (_sync)
            {
                // За время ожидания мог прийти более свежий кадр.
                if (_pending != null) { frame = _pending; _pending = null; }
            }

            try
            {
                lock (WriteLock) Write(frame);
                lastSend = Environment.TickCount64;
                _sent++;
            }
            catch (Exception ex)
            {
                Log.Warn($"{Config.Name}: ошибка отправки — {ex.Message}");
                Status = "Связь потеряна, переподключение…";
                Connected = false;
                try { CloseChannel(); } catch { }
            }

            var now = Environment.TickCount64;
            if (now - _fpsTick >= 1000)
            {
                Fps = _sent * 1000.0 / (now - _fpsTick);
                _sent = 0;
                _fpsTick = now;
            }
        }
        try { CloseChannel(); } catch { }
    }

    /// <summary>Синхронно гасит ленту (при выключении/сне ПК).</summary>
    public virtual void TurnOffNow()
    {
        try
        {
            if (Connected) lock (WriteLock) Write(new Rgb8[Math.Max(1, Config.LedCount)]);
        }
        catch { }
    }

    /// <summary>Включение/выключение на уровне устройства (для WLED — JSON API).</summary>
    public virtual void SetPower(bool on) { }

    public virtual void Dispose()
    {
        _stop = true;
        _signal.Set();
        if (_thread.IsAlive) _thread.Join(1500);
    }
}
