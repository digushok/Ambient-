using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AmbiHub.Core;

namespace AmbiHub.Views;

public partial class SettingsPage : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };

    public SettingsPage()
    {
        InitializeComponent();
        LogList.ItemsSource = Log.Recent;
        AboutText.Text = $"AmbiHub {typeof(App).Assembly.GetName().Version?.ToString(3)} · Ambilight для Arduino (Adalight) и WLED.\nНастройки: {SettingsStore.FilePath}";
        _timer.Tick += (_, _) => UpdateDiag();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) { UpdateDiag(); _timer.Start(); }
            else _timer.Stop();
        };
    }

    private void UpdateDiag()
    {
        var engine = App.Engine;
        var sb = new StringBuilder();
        sb.AppendLine($"Главный цикл: {engine.LoopFps:0} к/с · звук: {(engine.Audio.Running ? "захват идёт" : "не используется")}");
        foreach (var c in engine.Captures.Active)
            sb.AppendLine($"Захват {c.Monitor?.DeviceName ?? "?"}: {c.MethodName}, {c.Fps:0} к/с{(c.LastError != null ? " · " + c.LastError : "")}");
        foreach (var d in App.Settings.Devices)
        {
            var r = engine.Runtime(d.Id);
            sb.AppendLine($"{d.Name}: {r?.StatusText ?? "—"} · {r?.State} · {r?.Fps ?? 0:0} к/с");
        }
        DiagText.Text = sb.ToString().TrimEnd();
        CaptureStatus.Text = engine.Captures.Active.Count == 0
            ? "Сейчас захват не используется (нет устройств в режиме Ambilight)."
            : "Сейчас: " + string.Join(", ", engine.Captures.Active.Select(c => $"{c.MethodName} ({c.Fps:0} к/с)"));
    }

    private HotkeySetting Target(object sender) =>
        (string)((FrameworkElement)sender).Tag == "toggle" ? App.Settings.General.HotkeyToggle : App.Settings.General.HotkeyNextProfile;

    private void Hotkey_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Tab)
            return;
        int mods = 0;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= 1;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= 2;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= 4;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= 8;
        if (mods == 0) return; // без модификатора глобальная клавиша мешала бы работе
        var hk = Target(sender);
        hk.Modifiers = mods;
        hk.Key = KeyInterop.VirtualKeyFromKey(key);
        hk.Enabled = true;
        ((App)Application.Current).RegisterHotkeys();
    }

    private void HotkeyClear_Click(object sender, RoutedEventArgs e)
    {
        var hk = Target(sender);
        hk.Key = 0;
        hk.Modifiers = 0;
        ((App)Application.Current).RegisterHotkeys();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(SettingsStore.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", SettingsStore.Folder) { UseShellExecute = true });
    }

    private void CopyLog_Click(object sender, RoutedEventArgs e)
    {
        var text = DiagText.Text + Environment.NewLine + string.Join(Environment.NewLine,
            Log.Recent.Reverse().Select(l => $"{l.Time:HH:mm:ss} {l.Level} {l.Message}"));
        System.Windows.Clipboard.SetText(text);
    }
}
