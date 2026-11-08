using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace AmbiHub.Views;

public partial class OverviewPage : UserControl
{
    private readonly DispatcherTimer _timer;
    private int _tick;

    public OverviewPage()
    {
        InitializeComponent();
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
        _timer.Tick += (_, _) => Refresh();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _timer.Start();
            else _timer.Stop();
        };
    }

    private void Refresh()
    {
        var w = Window.GetWindow(this);
        if (w == null || w.WindowState == WindowState.Minimized) return;
        var engine = App.Engine;
        var devices = App.Settings.Devices.ToList();
        Stage.Refresh(engine, devices, _tick++ % 6 == 0);

        if (_tick % 10 == 0)
        {
            int on = devices.Count(d => d.Enabled);
            int connected = devices.Count(d => engine.Runtime(d.Id)?.Connected == true);
            Summary.Text = !App.Settings.General.MasterOn
                ? "Подсветка выключена"
                : $"Устройств: {devices.Count} · включено: {on} · на связи: {connected}";
            var caps = engine.Captures.Active;
            CaptureInfo.Text = caps.Count == 0
                ? "Захват экрана не используется"
                : string.Join("   ", caps.Select(c => $"{c.MethodName} · {c.Fps:0} к/с"));
        }
    }
}
