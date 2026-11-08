using System.Collections.ObjectModel;
using System.IO;
using System.Windows;

namespace AmbiHub.Core;

public record LogEntry(DateTime Time, string Level, string Message)
{
    public string TimeText => Time.ToString("HH:mm:ss");
}

/// <summary>Простой лог: файл + последние записи в памяти для экрана диагностики.</summary>
public static class Log
{
    private static readonly object Sync = new();
    private static StreamWriter? _writer;
    public static ObservableCollection<LogEntry> Recent { get; } = new();

    public static string FilePath => Path.Combine(SettingsStore.Folder, "ambihub.log");

    public static void Init()
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 2_000_000)
                File.Move(FilePath, FilePath + ".old", true);
            _writer = new StreamWriter(FilePath, true) { AutoFlush = true };
        }
        catch { }
    }

    public static void Info(string msg) => Write("INFO", msg);
    public static void Warn(string msg) => Write("WARN", msg);
    public static void Error(string msg, Exception? ex = null) =>
        Write("ERROR", ex == null ? msg : $"{msg}: {ex.GetType().Name}: {ex.Message}", ex);

    private static void Write(string level, string msg, Exception? ex = null)
    {
        var entry = new LogEntry(DateTime.Now, level, msg);
        lock (Sync)
        {
            try
            {
                _writer?.WriteLine($"{entry.Time:yyyy-MM-dd HH:mm:ss.fff} [{level}] {msg}");
                if (ex != null) _writer?.WriteLine(ex.ToString());
            }
            catch { }
        }
        var app = Application.Current;
        if (app == null) return;
        app.Dispatcher.BeginInvoke(() =>
        {
            Recent.Insert(0, entry);
            while (Recent.Count > 300) Recent.RemoveAt(Recent.Count - 1);
        });
    }
}
