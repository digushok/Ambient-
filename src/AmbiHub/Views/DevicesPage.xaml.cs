using System.IO.Ports;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AmbiHub.Core;
using AmbiHub.Devices;

namespace AmbiHub.Views;

public partial class DevicesPage : UserControl
{
    private readonly DispatcherTimer _hintTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private MainViewModel Vm => (MainViewModel)DataContext;
    private DeviceConfig? Current => Vm.Selected?.Config;

    public DevicesPage()
    {
        InitializeComponent();
        _hintTimer.Tick += (_, _) => UpdateSerialHint();
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) _hintTimer.Start();
            else _hintTimer.Stop();
        };
    }

    private void UpdateSerialHint()
    {
        var d = Current;
        if (d == null || d.Kind != DeviceKind.Adalight) return;
        double fps = d.BaudRate / 10.0 / (6 + d.LedCount * 3) / 1.1;
        SerialHint.Text = $"Количество диодов должно совпадать с NUM_LEDS в прошивке. При {d.BaudRate} бод и {d.LedCount} диодах предел ≈ {fps:0} кадров/с " +
                          "(чтобы было больше, увеличьте serialRate в прошивке и здесь). Пустой порт — автоматический поиск Arduino.";
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var menu = AddButton.ContextMenu!;
        menu.PlacementTarget = AddButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
        menu.IsOpen = true;
    }

    private void AddAdalight_Click(object sender, RoutedEventArgs e) => AddDevice(new DeviceConfig
    {
        Name = "Arduino " + (App.Settings.Devices.Count(d => d.Kind == DeviceKind.Adalight) + 1),
        Kind = DeviceKind.Adalight,
        LedCount = 60,
        Layout = ZoneLayout.Perimeter,
        Perimeter = { Top = 20, Right = 10, Bottom = 20, Left = 10 },
    });

    private void AddWled_Click(object sender, RoutedEventArgs e)
    {
        var d = new DeviceConfig
        {
            Name = "WLED " + (App.Settings.Devices.Count(x => x.Kind == DeviceKind.Wled) + 1),
            Kind = DeviceKind.Wled,
            LedCount = 1,
            Layout = ZoneLayout.SingleZone,
            ZoneMethod = ZoneColorMethod.Vivid,
        };
        d.Color.Smoothing = 70;
        d.Color.Saturation = 130;
        d.Color.Gamma = 2.0;
        AddDevice(d);
    }

    private void AddDevice(DeviceConfig d)
    {
        lock (App.Settings) App.Settings.Devices.Add(d);
        Vm.Selected = Vm.Devices.FirstOrDefault(x => x.Config == d);
        Log.Info($"Добавлено устройство «{d.Name}»");
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        var d = Current;
        if (d == null) return;
        var res = System.Windows.MessageBox.Show($"Удалить устройство «{d.Name}»?", "AmbiHub", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;
        lock (App.Settings) App.Settings.Devices.Remove(d);
        foreach (var p in App.Settings.Profiles) p.Devices.Remove(d.Id);
        Log.Info($"Удалено устройство «{d.Name}»");
    }

    private void PortBox_DropDownOpened(object? sender, EventArgs e)
    {
        var current = PortBox.Text;
        PortBox.ItemsSource = SerialPort.GetPortNames().Distinct().OrderBy(p => p).ToList();
        PortBox.Text = current;
    }

    private async void DetectPort_Click(object sender, RoutedEventArgs e)
    {
        var d = Current;
        if (d == null) return;
        var btn = (FrameworkElement)sender;
        btn.IsEnabled = false;
        SerialHint.Text = "Поиск Arduino… (порты по очереди открываются, это займёт несколько секунд)";
        // Освобождаем порт: на время поиска выключаем устройство.
        bool wasEnabled = d.Enabled;
        d.Enabled = false;
        await Task.Delay(600);
        var port = await Task.Run(() => AdalightTransport.Detect(d.BaudRate));
        if (port != null) d.PortName = port;
        d.Enabled = wasEnabled;
        btn.IsEnabled = true;
        SerialHint.Text = port != null ? $"Arduino найдена на {port}" : "Arduino не найдена. Проверьте кабель (нужен кабель с передачей данных) и закройте AmbiBox/Arduino IDE.";
    }

    private async void Scan_Click(object sender, RoutedEventArgs e)
    {
        ScanButton.IsEnabled = false;
        ScanPanel.Visibility = Visibility.Visible;
        ScanResults.ItemsSource = null;
        ScanStatus.Text = "Поиск WLED в локальной сети…";
        var progress = new Progress<int>(p => ScanProgress.Value = p);
        try
        {
            var found = await WledApi.DiscoverAsync(progress);
            ScanResults.ItemsSource = found;
            ScanStatus.Text = found.Count == 0 ? "WLED не найден. Убедитесь, что ESP32 и компьютер в одной сети, или введите IP вручную." : $"Найдено: {found.Count}";
        }
        catch (Exception ex)
        {
            ScanStatus.Text = "Ошибка поиска: " + ex.Message;
        }
        ScanProgress.Value = 0;
        ScanButton.IsEnabled = true;
    }

    private void PickWled_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not WledInfo info || Current == null) return;
        Current.Host = info.Host;
        if (info.LedCount > 0) Current.LedCount = info.LedCount;
        if (Current.Name.StartsWith("WLED")) Current.Name = info.Name;
        ScanPanel.Visibility = Visibility.Collapsed;
    }

    private async void WledCount_Click(object sender, RoutedEventArgs e)
    {
        var d = Current;
        if (d == null || string.IsNullOrWhiteSpace(d.Host)) return;
        var info = await WledApi.GetInfoAsync(d.Host);
        if (info != null && info.LedCount > 0) d.LedCount = info.LedCount;
        else System.Windows.MessageBox.Show("WLED не отвечает", "AmbiHub");
    }

    private void Test_Click(object sender, RoutedEventArgs e)
    {
        var d = Current;
        if (d == null) return;
        var pattern = Enum.Parse<TestPattern>((string)((FrameworkElement)sender).Tag);
        if (pattern == TestPattern.None) App.Engine.StopTest(d.Id);
        else App.Engine.StartTest(d.Id, pattern, pattern is TestPattern.Chase or TestPattern.Sides ? 30 : 8);
    }
}
