using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using AmbiHub.Core;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using WinForms = System.Windows.Forms;

namespace AmbiHub;

public partial class App : Application
{
    private const string MutexName = "AmbiHub.SingleInstance";
    private const string ShowEventName = "AmbiHub.ShowWindow";
    private const string AckEventName = "AmbiHub.ShowAck";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private EventWaitHandle? _ackEvent;
    private WinForms.NotifyIcon? _tray;
    private HotkeyService? _hotkeys;
    private DispatcherTimer? _profileTimer;
    private bool _shuttingDown;

    /// <summary>Программа завершается — окно нельзя прятать в трей.</summary>
    public static bool IsExiting { get; private set; }

    public static AppSettings Settings { get; private set; } = null!;
    public static Engine Engine { get; private set; } = null!;
    public static ProfileService Profiles { get; private set; } = null!;
    public static MainViewModel Vm { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first && !TakeOverFromRunningInstance())
        {
            Shutdown();
            return;
        }

        base.OnStartup(e);
        Log.Init();
        Log.Info("AmbiHub запущен");
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Error("Необработанная ошибка интерфейса", ex.Exception);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            if (ex.ExceptionObject is Exception err) Log.Error("Критическая ошибка", err);
            try { Engine?.TurnOffAll(); } catch { }
        };

        ApplicationThemeManager.Apply(ApplicationTheme.Dark, Wpf.Ui.Controls.WindowBackdropType.Mica, true);
        ApplicationAccentColorManager.Apply(Color.FromRgb(0x4E, 0x8C, 0xFF), ApplicationTheme.Dark);

        Settings = SettingsStore.Load();
        SettingsStore.StartAutoSave(Settings);
        Profiles = new ProfileService(Settings);
        Engine = new Engine(Settings);
        Vm = new MainViewModel(Settings, Engine, Profiles);
        Engine.Start();

        AutoStart.Apply(Settings.General.AutoStart);
        Settings.General.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(GeneralSettings.AutoStart)) AutoStart.Apply(Settings.General.AutoStart);
            if (args.PropertyName == nameof(GeneralSettings.MasterOn)) UpdateTray();
        };

        var window = new MainWindow { DataContext = Vm };
        MainWindow = window;
        var hwnd = new WindowInteropHelper(window).EnsureHandle();
        _hotkeys = new HotkeyService(hwnd);
        RegisterHotkeys();

        CreateTray();

        bool startHidden = e.Args.Contains("--tray") || Settings.General.StartMinimized;
        if (!startHidden) window.Show();

        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _ackEvent = new EventWaitHandle(false, EventResetMode.ManualReset, AckEventName);
        var listener = new Thread(() =>
        {
            while (_showEvent.WaitOne())
            {
                if (_shuttingDown) break;
                // Подтверждаем только когда окно реально показано: так второй запуск поймёт, что мы живы.
                Dispatcher.BeginInvoke(() =>
                {
                    ShowMainWindow();
                    _ackEvent.Set();
                });
            }
        }) { IsBackground = true };
        listener.Start();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.DisplaySettingsChanged += (_, _) => Log.Info("Изменились параметры экрана");

        _profileTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        bool stallReported = false;
        _profileTimer.Tick += (_, _) =>
        {
            Profiles.CheckProcesses();
            bool stalled = Environment.TickCount64 - Engine.Heartbeat > 5000;
            if (stalled && !stallReported) Log.Error("Главный цикл не отвечает больше 5 секунд — подсветка не обновляется");
            stallReported = stalled;
        };
        _profileTimer.Start();
    }

    public void RegisterHotkeys()
    {
        if (_hotkeys == null) return;
        _hotkeys.Clear();
        _hotkeys.Register(Settings.General.HotkeyToggle, () => Settings.General.MasterOn = !Settings.General.MasterOn);
        _hotkeys.Register(Settings.General.HotkeyNextProfile, () =>
        {
            Profiles.Next();
            _tray?.ShowBalloonTip(1500, "AmbiHub", $"Профиль: {Profiles.Active?.Name}", WinForms.ToolTipIcon.None);
        });
    }

    private void CreateTray()
    {
        System.Drawing.Icon icon;
        try
        {
            var stream = GetResourceStream(new Uri("pack://application:,,,/Assets/app.ico"))!.Stream;
            icon = new System.Drawing.Icon(stream, new System.Drawing.Size(16, 16));
        }
        catch
        {
            icon = System.Drawing.SystemIcons.Application;
        }

        _tray = new WinForms.NotifyIcon { Icon = icon, Text = "AmbiHub", Visible = true };
        _tray.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) ShowMainWindow();
        };
        UpdateTray();
    }

    private void UpdateTray()
    {
        if (_tray == null) return;
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Открыть AmbiHub", null, (_, _) => ShowMainWindow());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        var toggle = new WinForms.ToolStripMenuItem(Settings.General.MasterOn ? "Выключить подсветку" : "Включить подсветку");
        toggle.Click += (_, _) => Dispatcher.Invoke(() => Settings.General.MasterOn = !Settings.General.MasterOn);
        menu.Items.Add(toggle);

        var profiles = new WinForms.ToolStripMenuItem("Профиль");
        foreach (var p in Settings.Profiles)
        {
            var item = new WinForms.ToolStripMenuItem(p.Name) { Checked = p.Id == Settings.ActiveProfileId };
            var profile = p;
            item.Click += (_, _) => Dispatcher.Invoke(() => Profiles.SwitchTo(profile));
            profiles.DropDownItems.Add(item);
        }
        menu.Items.Add(profiles);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => Dispatcher.Invoke(ExitApp));
        menu.Opening += (_, _) =>
        {
            // Пересобираем меню, чтобы список профилей и состояние были актуальны.
            toggle.Text = Settings.General.MasterOn ? "Выключить подсветку" : "Включить подсветку";
            profiles.DropDownItems.Clear();
            foreach (var p in Settings.Profiles)
            {
                var item = new WinForms.ToolStripMenuItem(p.Name) { Checked = p.Id == Settings.ActiveProfileId };
                var profile = p;
                item.Click += (_, _) => Dispatcher.Invoke(() => Profiles.SwitchTo(profile));
                profiles.DropDownItems.Add(item);
            }
        };
        var old = _tray.ContextMenuStrip;
        _tray.ContextMenuStrip = menu;
        old?.Dispose();
        _tray.Text = Settings.General.MasterOn ? "AmbiHub — подсветка включена" : "AmbiHub — подсветка выключена";
    }

    public void ShowMainWindow()
    {
        var w = MainWindow;
        if (w == null) return;
        if (!w.IsVisible) w.Show();
        if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal;
        w.Activate();
        w.Topmost = true;
        w.Topmost = false;
        w.Focus();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend)
        {
            Log.Info("Компьютер уходит в сон — гасим ленты");
            Engine.SetSuspended(true);
        }
        else if (e.Mode == PowerModes.Resume)
        {
            Log.Info("Компьютер проснулся");
            Engine.SetSuspended(false);
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.ConsoleDisconnect)
            Engine.SetLocked(true);
        else if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
            Engine.SetLocked(false);
    }

    /// <summary>Выключение/перезагрузка/выход из Windows: гасим ленты до завершения процесса.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        Log.Info($"Завершение сеанса Windows ({e.ReasonSessionEnding}) — гасим ленты");
        _shuttingDown = true;
        IsExiting = true;
        try { Engine.SetSuspended(true); } catch { }
        SettingsStore.Save();
        base.OnSessionEnding(e);
    }

    /// <summary>
    /// Программа уже запущена. Просим её показать окно; если она не ответила за несколько секунд,
    /// значит зависла — завершаем её и запускаемся сами.
    /// </summary>
    private bool TakeOverFromRunningInstance()
    {
        try
        {
            using var show = EventWaitHandle.OpenExisting(ShowEventName);
            using var ack = EventWaitHandle.OpenExisting(AckEventName);
            ack.Reset();
            show.Set();
            if (ack.WaitOne(4000)) return false;
        }
        catch
        {
            // Событий нет — старый экземпляр ещё запускается или уже повреждён.
        }

        var me = System.Diagnostics.Process.GetCurrentProcess();
        foreach (var p in System.Diagnostics.Process.GetProcessesByName(me.ProcessName))
        {
            if (p.Id == me.Id) continue;
            try
            {
                p.Kill(true);
                p.WaitForExit(5000);
            }
            catch { }
            finally { p.Dispose(); }
        }
        try
        {
            if (_mutex!.WaitOne(5000)) return true;
        }
        catch (AbandonedMutexException)
        {
            return true;   // старый процесс завершён принудительно — мьютекс теперь наш
        }
        MessageBox.Show("AmbiHub уже запущен и не отвечает. Завершите AmbiHub.exe в диспетчере задач (вкладка «Подробности»).", "AmbiHub");
        return false;
    }

    public void ExitApp()
    {
        if (IsExiting && _tray == null) return;
        _shuttingDown = true;
        IsExiting = true;
        Log.Info("Выход из программы");
        SettingsStore.Save();
        _profileTimer?.Stop();
        _hotkeys?.Dispose();
        if (_tray != null)
        {
            _tray.Visible = false;
            _tray.Dispose();
            _tray = null;
        }
        // Гасим ленты и останавливаем потоки, но не дольше 4 секунд — выход не должен зависать.
        var stop = Task.Run(() =>
        {
            try { Engine.Dispose(); } catch (Exception ex) { Log.Error("Ошибка при остановке", ex); }
        });
        if (!stop.Wait(4000)) Log.Warn("Остановка заняла слишком долго — принудительный выход");
        _showEvent?.Set();
        // Страховка: если какой-то поток всё же держит процесс, завершаем его.
        new Thread(() =>
        {
            Thread.Sleep(3000);
            Environment.Exit(0);
        }) { IsBackground = true }.Start();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
