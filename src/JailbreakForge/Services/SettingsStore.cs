using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using JailbreakForge.Models;

namespace JailbreakForge.Services;

/// <summary>Локальное хранилище настроек в %AppData%\JailbreakForge. API-ключ не сохраняется.</summary>
public static class SettingsStore
{
    public static string SettingsDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JailbreakForge");
    public static string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");
    public static string ReportsDirectory => Path.Combine(SettingsDirectory, "reports");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            var json = File.ReadAllText(SettingsPath, Encoding.UTF8);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, Options);
            return loaded ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static bool TrySave(AppSettings settings, out string error)
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(settings, Options);
            File.WriteAllText(SettingsPath, json, new UTF8Encoding(false));
            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
