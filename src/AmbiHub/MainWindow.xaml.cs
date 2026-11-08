using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using AmbiHub.Views;
using Wpf.Ui.Controls;

namespace AmbiHub;

public sealed record NavEntry(string Title, string Icon, Func<UserControl> Factory);

public partial class MainWindow : FluentWindow
{
    private readonly Dictionary<NavEntry, UserControl> _pages = new();
    private readonly DispatcherTimer _live;

    public MainWindow()
    {
        InitializeComponent();
        Nav.ItemsSource = new[]
        {
            new NavEntry("Обзор", "", () => new OverviewPage()),
            new NavEntry("Устройства", "", () => new DevicesPage()),
            new NavEntry("Зоны захвата", "", () => new ZonesPage()),
            new NavEntry("Режимы", "", () => new ModesPage()),
            new NavEntry("Цвет", "", () => new ColorPage()),
            new NavEntry("Профили", "", () => new ProfilesPage()),
            new NavEntry("Настройки", "", () => new SettingsPage()),
        };
        Nav.SelectedIndex = 0;

        // Живые данные (статусы, цвета) обновляем ~15 раз в секунду, пока окно открыто.
        _live = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(66) };
        _live.Tick += (_, _) =>
        {
            if (!IsVisible || WindowState == WindowState.Minimized) return;
            App.Vm.RefreshLive();
        };
        _live.Start();
    }

    private void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Nav.SelectedItem is not NavEntry entry) return;
        if (!_pages.TryGetValue(entry, out var page))
        {
            page = entry.Factory();
            page.DataContext = DataContext ?? App.Vm;
            _pages[entry] = page;
        }
        PageHost.Content = page;
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (App.IsExiting)
        {
            base.OnClosing(e);
            return;
        }
        if (App.Settings.General.CloseToTray)
        {
            // Закрытие окна сворачивает программу в трей, подсветка продолжает работать.
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnClosing(e);
        ((App)Application.Current).ExitApp();
    }
}
