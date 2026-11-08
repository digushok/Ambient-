using System.IO.Ports;
using System.Text;
using AmbiHub.Core;

namespace AmbiHub.Devices;

/// <summary>Arduino с прошивкой Adalight (заголовок "Ada" + hi + lo + chk + RGB...).</summary>
public sealed class AdalightTransport : LedTransport
{
    private SerialPort? _port;
    private byte[] _buffer = Array.Empty<byte>();

    /// <summary>Порт, найденный автоопределением (чтобы движок сохранил его в настройках).</summary>
    public string? DetectedPort { get; private set; }

    public AdalightTransport(DeviceConfig config) : base(config) => StartWorker();

    protected override double MinIntervalMs
    {
        get
        {
            // 10 бит на байт; оставляем 10% запаса, иначе кадры копятся в буфере драйвера.
            int bytes = 6 + Math.Max(1, Config.LedCount) * 3;
            double wire = bytes * 10.0 * 1000.0 / Math.Max(9600, Config.BaudRate) * 1.1;
            return Math.Max(wire, base.MinIntervalMs);
        }
    }

    protected override bool EnsureOpen()
    {
        CloseChannel();
        var name = Config.PortName;
        if (string.IsNullOrWhiteSpace(name))
        {
            Status = "Поиск Arduino…";
            name = Detect(Config.BaudRate);
            if (name == null)
            {
                Status = "Arduino не найдена. Проверьте кабель или выберите порт вручную";
                return false;
            }
            DetectedPort = name;
        }

        Status = $"Открытие {name}…";
        var port = new SerialPort(name, Config.BaudRate)
        {
            DtrEnable = true,
            WriteTimeout = 1000,
            ReadTimeout = 50,
            WriteBufferSize = 8192,
        };
        try
        {
            port.Open();
        }
        catch (UnauthorizedAccessException)
        {
            port.Dispose();
            Status = $"{name} занят другой программой (AmbiBox, Arduino IDE?)";
            return false;
        }
        catch (Exception ex)
        {
            port.Dispose();
            Status = $"{name}: {ex.Message}";
            return false;
        }

        // При открытии порта Arduino перезагружается и присылает "Ada".
        bool greeted = WaitForAda(port, 2500);
        _port = port;
        Connected = true;
        Status = greeted ? $"Подключено · {name}" : $"Подключено · {name} (без приветствия Ada)";
        Log.Info($"{Config.Name}: {Status}");
        return true;
    }

    private static bool WaitForAda(SerialPort port, int timeoutMs)
    {
        var sb = new StringBuilder();
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            try
            {
                if (port.BytesToRead > 0)
                {
                    sb.Append(port.ReadExisting());
                    if (sb.ToString().Contains("Ada")) return true;
                }
            }
            catch { }
            Thread.Sleep(20);
        }
        return false;
    }

    /// <summary>Перебирает COM-порты и ищет тот, что отвечает "Ada".</summary>
    public static string? Detect(int baud)
    {
        foreach (var name in SerialPort.GetPortNames().Distinct().OrderBy(n => n))
        {
            try
            {
                using var p = new SerialPort(name, baud) { DtrEnable = true, ReadTimeout = 50 };
                p.Open();
                if (WaitForAda(p, 2500))
                {
                    p.Close();
                    Thread.Sleep(100);
                    return name;
                }
            }
            catch { }
        }
        return null;
    }

    protected override void Write(Rgb8[] colors)
    {
        var port = _port ?? throw new InvalidOperationException("порт закрыт");
        int n = Math.Max(1, Config.LedCount);
        int len = 6 + n * 3;
        if (_buffer.Length != len) _buffer = new byte[len];
        var b = _buffer;
        b[0] = (byte)'A'; b[1] = (byte)'d'; b[2] = (byte)'a';
        b[3] = (byte)((n - 1) >> 8);
        b[4] = (byte)((n - 1) & 0xFF);
        b[5] = (byte)(b[3] ^ b[4] ^ 0x55);
        for (int i = 0, o = 6; i < n; i++, o += 3)
        {
            var c = i < colors.Length ? colors[i] : default;
            b[o] = c.R; b[o + 1] = c.G; b[o + 2] = c.B;
        }
        port.Write(b, 0, len);
    }

    public override void TurnOffNow()
    {
        base.TurnOffNow();
        try { _port?.BaseStream.Flush(); } catch { }
    }

    protected override void CloseChannel()
    {
        var p = _port;
        _port = null;
        Connected = false;
        if (p == null) return;
        try { p.Close(); } catch { }
        p.Dispose();
    }
}
