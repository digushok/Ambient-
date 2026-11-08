using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AmbiHub.Core;

/// <summary>Хранение настроек в %AppData%\AmbiHub\settings.json с автосохранением.</summary>
public static class SettingsStore
{
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "AmbiHub");

    public static string FilePath => Path.Combine(Folder, "settings.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private static string _lastSaved = "";
    private static System.Threading.Timer? _timer;
    private static AppSettings? _settings;

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                var s = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (s != null)
                {
                    if (s.Profiles.Count == 0)
                    {
                        var p = new Profile { Name = "Основной" };
                        s.Profiles.Add(p);
                        s.DefaultProfileId = p.Id;
                    }
                    if (s.Profiles.All(p => p.Id != s.DefaultProfileId)) s.DefaultProfileId = s.Profiles[0].Id;
                    if (s.Profiles.All(p => p.Id != s.ActiveProfileId)) s.ActiveProfileId = s.DefaultProfileId;
                    _lastSaved = json;
                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            Log.Error("Не удалось прочитать настройки, используются значения по умолчанию", ex);
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
        }
        return AppSettings.CreateDefault();
    }

    public static void StartAutoSave(AppSettings settings)
    {
        _settings = settings;
        _timer = new System.Threading.Timer(_ => Save(), null, 1500, 1500);
    }

    public static void Save()
    {
        if (_settings == null) return;
        try
        {
            string json;
            lock (_settings) json = JsonSerializer.Serialize(_settings, Options);
            if (json == _lastSaved) return;
            Directory.CreateDirectory(Folder);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, FilePath, true);
            _lastSaved = json;
        }
        catch (Exception ex)
        {
            Log.Error("Ошибка сохранения настроек", ex);
        }
    }

    public static T DeepClone<T>(T value) =>
        JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;
}
