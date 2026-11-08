using System.Diagnostics;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;

namespace AmbiHub.Core;

public static class HotkeyText
{
    public static string Format(int mods, int key)
    {
        if (key == 0) return "Не задано";
        var parts = new List<string>();
        if ((mods & 2) != 0) parts.Add("Ctrl");
        if ((mods & 1) != 0) parts.Add("Alt");
        if ((mods & 4) != 0) parts.Add("Shift");
        if ((mods & 8) != 0) parts.Add("Win");
        var k = KeyInterop.KeyFromVirtualKey(key);
        parts.Add(k switch
        {
            >= Key.D0 and <= Key.D9 => ((char)('0' + (k - Key.D0))).ToString(),
            _ => k.ToString(),
        });
        return string.Join(" + ", parts);
    }
}

/// <summary>Глобальные горячие клавиши через RegisterHotKey.</summary>
public sealed class HotkeyService : IDisposable
{
    private readonly HwndSource _source;
    private readonly Dictionary<int, Action> _actions = new();
    private int _nextId = 0xB000;

    public HotkeyService(IntPtr hwnd)
    {
        _source = HwndSource.FromHwnd(hwnd)!;
        _source.AddHook(WndProc);
    }

    public void Clear()
    {
        foreach (var id in _actions.Keys) Native.UnregisterHotKey(_source.Handle, id);
        _actions.Clear();
    }

    public bool Register(HotkeySetting hk, Action action)
    {
        if (!hk.Enabled || hk.Key == 0) return true;
        int id = _nextId++;
        if (!Native.RegisterHotKey(_source.Handle, id, (uint)hk.Modifiers | Native.MOD_NOREPEAT, (uint)hk.Key))
        {
            Log.Warn($"Горячая клавиша {hk.Display} занята другой программой");
            return false;
        }
        _actions[id] = action;
        return true;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var a))
        {
            a();
            handled = true;
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Clear();
        _source.RemoveHook(WndProc);
    }
}

public static class AutoStart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "AmbiHub";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
            {
                var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule!.FileName;
                key.SetValue(Name, $"\"{exe}\" --tray");
            }
            else if (key.GetValue(Name) != null)
            {
                key.DeleteValue(Name);
            }
        }
        catch (Exception ex)
        {
            Log.Error("Автозапуск: не удалось изменить реестр", ex);
        }
    }
}

/// <summary>Профили: сохранение/применение настроек режимов и цвета, авто-переключение по процессам.</summary>
public sealed class ProfileService
{
    private readonly AppSettings _settings;
    private string? _autoActivated;
    private string? _beforeAuto;

    public event Action? ActiveChanged;

    public ProfileService(AppSettings settings) => _settings = settings;

    public Profile? Active => _settings.Profiles.FirstOrDefault(p => p.Id == _settings.ActiveProfileId);

    public void SaveCurrentTo(Profile p)
    {
        p.Devices.Clear();
        foreach (var d in _settings.Devices)
        {
            p.Devices[d.Id] = new DeviceProfileData
            {
                Mode = SettingsStore.DeepClone(d.Mode),
                Color = SettingsStore.DeepClone(d.Color),
                Enabled = d.Enabled,
            };
        }
        Log.Info($"Профиль «{p.Name}» сохранён");
    }

    public void Apply(Profile p)
    {
        foreach (var d in _settings.Devices)
        {
            if (!p.Devices.TryGetValue(d.Id, out var data)) continue;
            CopyInto(data.Mode, d.Mode);
            CopyInto(data.Color, d.Color);
            d.Enabled = data.Enabled;
        }
        _settings.ActiveProfileId = p.Id;
        Log.Info($"Профиль «{p.Name}» применён");
        ActiveChanged?.Invoke();
    }

    public void Next()
    {
        if (_settings.Profiles.Count == 0) return;
        int i = _settings.Profiles.IndexOf(Active!);
        Apply(_settings.Profiles[(i + 1) % _settings.Profiles.Count]);
    }

    /// <summary>Перед переключением профиля сохраняем текущие изменения в активный профиль.</summary>
    public void SwitchTo(Profile p)
    {
        var current = Active;
        if (current != null && current != p) SaveCurrentTo(current);
        Apply(p);
    }

    /// <summary>Вызывается раз в несколько секунд с UI-потока.</summary>
    public void CheckProcesses()
    {
        if (!_settings.General.AutoProfiles) return;
        HashSet<string> running;
        try
        {
            running = Process.GetProcesses().Select(p =>
            {
                try { return p.ProcessName.ToLowerInvariant(); } catch { return ""; } finally { p.Dispose(); }
            }).ToHashSet();
        }
        catch { return; }

        var match = _settings.Profiles.FirstOrDefault(p => ProcessList(p).Any(running.Contains));
        if (match != null)
        {
            if (_autoActivated == match.Id) return;
            _beforeAuto ??= _settings.ActiveProfileId;
            _autoActivated = match.Id;
            Log.Info($"Найден процесс профиля «{match.Name}», переключение");
            SwitchTo(match);
        }
        else if (_autoActivated != null)
        {
            var back = _settings.Profiles.FirstOrDefault(p => p.Id == _beforeAuto)
                       ?? _settings.Profiles.FirstOrDefault(p => p.Id == _settings.DefaultProfileId);
            _autoActivated = null;
            _beforeAuto = null;
            if (back != null) SwitchTo(back);
        }
    }

    private static IEnumerable<string> ProcessList(Profile p) =>
        p.Processes.Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim().ToLowerInvariant())
            .Select(s => s.EndsWith(".exe") ? s[..^4] : s);

    private static void CopyInto<T>(T src, T dst)
    {
        foreach (var prop in typeof(T).GetProperties())
            if (prop.CanRead && prop.CanWrite) prop.SetValue(dst, prop.GetValue(src));
    }
}
