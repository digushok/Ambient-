using System.Net;
using System.Net.Sockets;
using AmbiHub.Core;

namespace AmbiHub.Devices;

/// <summary>WLED по UDP в реальном времени: DNRGB (порт 21324) или DDP (порт 4048).</summary>
public sealed class WledTransport : LedTransport
{
    private UdpClient? _udp;
    private IPEndPoint? _endpoint;
    private byte _ddpSeq;
    private long _lastProbe;
    private readonly byte[] _packet = new byte[1500];

    public WledInfo? Info { get; private set; }

    public WledTransport(DeviceConfig config) : base(config) => StartWorker();

    protected override bool EnsureOpen()
    {
        CloseChannel();
        if (string.IsNullOrWhiteSpace(Config.Host))
        {
            Status = "Укажите IP-адрес WLED";
            return false;
        }
        Status = $"Подключение к {Config.Host}…";
        var info = WledApi.GetInfoAsync(Config.Host).GetAwaiter().GetResult();
        if (info == null)
        {
            Status = $"WLED {Config.Host} не отвечает";
            return false;
        }
        Info = info;

        IPAddress? ip;
        if (!IPAddress.TryParse(Config.Host.Trim(), out ip))
            ip = Dns.GetHostAddresses(Config.Host.Trim()).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
        if (ip == null)
        {
            Status = $"Не удалось найти {Config.Host}";
            return false;
        }

        int port = Config.Protocol == WledProtocol.Ddp ? 4048 : 21324;
        _endpoint = new IPEndPoint(ip, port);
        _udp = new UdpClient(AddressFamily.InterNetwork);
        _lastProbe = Environment.TickCount64;
        Connected = true;
        Status = $"Подключено · {info.Name} · WLED {info.Version} · {info.LedCount} LED";
        Log.Info($"{Config.Name}: {Status}");
        // Устройство могло быть выключено — включаем.
        WledApi.PostStateSync(Config.Host, new { on = true });
        return true;
    }

    protected override void Write(Rgb8[] colors)
    {
        var udp = _udp ?? throw new InvalidOperationException("UDP закрыт");
        int n = Math.Max(1, Config.LedCount);
        if (Config.Protocol == WledProtocol.Ddp) SendDdp(udp, colors, n);
        else SendDnrgb(udp, colors, n);

        // UDP не сообщает об обрыве, поэтому раз в 5 с проверяем, что WLED в сети.
        if (Environment.TickCount64 - _lastProbe > 5000)
        {
            _lastProbe = Environment.TickCount64;
            var host = Config.Host;
            _ = Task.Run(async () =>
            {
                var info = await WledApi.GetInfoAsync(host);
                if (info == null)
                {
                    Status = "WLED не отвечает, переподключение…";
                    Connected = false;
                }
                else Info = info;
            });
        }
    }

    private void SendDnrgb(UdpClient udp, Rgb8[] colors, int n)
    {
        const int perPacket = 489;
        for (int start = 0; start < n; start += perPacket)
        {
            int count = Math.Min(perPacket, n - start);
            int idx = start + Math.Max(0, Config.StartIndex);
            _packet[0] = 4;     // DNRGB
            _packet[1] = 2;     // через 2 с без данных WLED вернётся к своему режиму
            _packet[2] = (byte)(idx >> 8);
            _packet[3] = (byte)(idx & 0xFF);
            int o = 4;
            for (int i = 0; i < count; i++)
            {
                var c = start + i < colors.Length ? colors[start + i] : default;
                _packet[o++] = c.R; _packet[o++] = c.G; _packet[o++] = c.B;
            }
            udp.Send(_packet, o, _endpoint);
        }
    }

    private void SendDdp(UdpClient udp, Rgb8[] colors, int n)
    {
        const int perPacket = 480;
        _ddpSeq = (byte)(_ddpSeq % 15 + 1);
        for (int start = 0; start < n; start += perPacket)
        {
            int count = Math.Min(perPacket, n - start);
            bool last = start + count >= n;
            int offset = (start + Math.Max(0, Config.StartIndex)) * 3;
            int len = count * 3;
            _packet[0] = (byte)(0x40 | (last ? 0x01 : 0x00)); // версия 1, PUSH на последнем пакете
            _packet[1] = _ddpSeq;
            _packet[2] = 0x0B;                                  // RGB, 8 бит
            _packet[3] = 1;                                     // id дисплея
            _packet[4] = (byte)(offset >> 24); _packet[5] = (byte)(offset >> 16);
            _packet[6] = (byte)(offset >> 8); _packet[7] = (byte)offset;
            _packet[8] = (byte)(len >> 8); _packet[9] = (byte)len;
            int o = 10;
            for (int i = 0; i < count; i++)
            {
                var c = start + i < colors.Length ? colors[start + i] : default;
                _packet[o++] = c.R; _packet[o++] = c.G; _packet[o++] = c.B;
            }
            udp.Send(_packet, o, _endpoint);
        }
    }

    public override void TurnOffNow()
    {
        base.TurnOffNow();
        if (!string.IsNullOrWhiteSpace(Config.Host))
            WledApi.PostStateSync(Config.Host, new { on = false, live = false });
    }

    public override void SetPower(bool on)
    {
        if (string.IsNullOrWhiteSpace(Config.Host)) return;
        var host = Config.Host;
        _ = WledApi.PostStateAsync(host, on ? new { on = true } : new { on = false, live = false });
    }

    protected override void CloseChannel()
    {
        Connected = false;
        _udp?.Dispose();
        _udp = null;
    }
}
