using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AmbiHub.Core;

namespace AmbiHub.Devices;

public sealed record WledInfo(string Host, string Name, string Version, int LedCount, string Mac);

public sealed record WledPreset(int Id, string Name)
{
    public override string ToString() => $"{Id}. {Name}";
}

/// <summary>JSON API WLED: информация, вкл/выкл, эффекты, пресеты, поиск в сети.</summary>
public static class WledApi
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(3) };

    private static string Base(string host) => host.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? host.TrimEnd('/') : $"http://{host.Trim()}";

    public static async Task<WledInfo?> GetInfoAsync(string host, CancellationToken ct = default, int timeoutMs = 3000)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);
            var json = await Http.GetStringAsync(Base(host) + "/json/info", cts.Token);
            var node = JsonNode.Parse(json);
            if (node == null) return null;
            var brand = node["brand"]?.GetValue<string>();
            if (brand != null && !brand.Contains("WLED", StringComparison.OrdinalIgnoreCase)) return null;
            return new WledInfo(
                host,
                node["name"]?.GetValue<string>() ?? "WLED",
                node["ver"]?.GetValue<string>() ?? "?",
                node["leds"]?["count"]?.GetValue<int>() ?? 0,
                node["mac"]?.GetValue<string>() ?? "");
        }
        catch
        {
            return null;
        }
    }

    public static async Task<List<string>> GetEffectsAsync(string host)
    {
        try
        {
            var json = await Http.GetStringAsync(Base(host) + "/json/effects");
            return JsonSerializer.Deserialize<List<string>>(json) ?? new();
        }
        catch { return new(); }
    }

    public static async Task<List<string>> GetPalettesAsync(string host)
    {
        try
        {
            var json = await Http.GetStringAsync(Base(host) + "/json/palettes");
            return JsonSerializer.Deserialize<List<string>>(json) ?? new();
        }
        catch { return new(); }
    }

    public static async Task<List<WledPreset>> GetPresetsAsync(string host)
    {
        var list = new List<WledPreset>();
        try
        {
            var json = await Http.GetStringAsync(Base(host) + "/presets.json");
            if (JsonNode.Parse(json) is JsonObject obj)
            {
                foreach (var kv in obj)
                {
                    if (!int.TryParse(kv.Key, out var id) || id == 0) continue;
                    var name = kv.Value?["n"]?.GetValue<string>();
                    list.Add(new WledPreset(id, string.IsNullOrEmpty(name) ? $"Пресет {id}" : name));
                }
            }
        }
        catch { }
        return list.OrderBy(p => p.Id).ToList();
    }

    public static async Task<bool> PostStateAsync(string host, object state, int timeoutMs = 2000)
    {
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            var body = new StringContent(JsonSerializer.Serialize(state), Encoding.UTF8, "application/json");
            var resp = await Http.PostAsync(Base(host) + "/json/state", body, cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch { return false; }
    }

    /// <summary>Синхронный вызов для выключения ПК, когда ждать async нельзя.</summary>
    public static bool PostStateSync(string host, object state, int timeoutMs = 1500)
    {
        try
        {
            return Task.Run(() => PostStateAsync(host, state, timeoutMs)).Wait(timeoutMs + 300);
        }
        catch { return false; }
    }

    public static object EffectState(ModeSettings m)
    {
        var c = RgbF.FromHex(m.WledColor);
        if (m.WledPreset > 0) return new { on = true, live = false, ps = m.WledPreset };
        return new
        {
            on = true,
            live = false,
            bri = Math.Clamp(m.WledBrightness, 1, 255),
            seg = new[]
            {
                new
                {
                    fx = m.WledEffect,
                    sx = Math.Clamp(m.WledSpeed, 0, 255),
                    ix = Math.Clamp(m.WledIntensity, 0, 255),
                    pal = m.WledPalette,
                    col = new[] { new[] { (int)c.R, (int)c.G, (int)c.B } },
                },
            },
        };
    }

    /// <summary>Ищет WLED в локальных подсетях /24 опросом /json/info.</summary>
    public static async Task<List<WledInfo>> DiscoverAsync(IProgress<int>? progress = null, CancellationToken ct = default)
    {
        var hosts = new List<string>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
            foreach (var ua in ni.GetIPProperties().UnicastAddresses)
            {
                if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var bytes = ua.Address.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254) continue;
                if (ua.PrefixLength < 16) continue;
                for (int i = 1; i < 255; i++)
                {
                    var ip = new IPAddress(new[] { bytes[0], bytes[1], bytes[2], (byte)i }).ToString();
                    if (!hosts.Contains(ip) && ip != ua.Address.ToString()) hosts.Add(ip);
                }
            }
        }

        var found = new List<WledInfo>();
        int done = 0;
        using var sem = new SemaphoreSlim(48);
        var tasks = hosts.Select(async h =>
        {
            await sem.WaitAsync(ct);
            try
            {
                var info = await GetInfoAsync(h, ct, 1200);
                if (info != null) lock (found) found.Add(info);
            }
            finally
            {
                sem.Release();
                progress?.Report(Interlocked.Increment(ref done) * 100 / Math.Max(1, hosts.Count));
            }
        });
        await Task.WhenAll(tasks);
        return found.OrderBy(f => f.Host, StringComparer.Ordinal).ToList();
    }
}
