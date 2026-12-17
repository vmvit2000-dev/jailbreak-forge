using System.Globalization;
using System.Windows;

namespace JailbreakForge.Services;

/// <summary>
/// Локализация интерфейса (RU/EN). Строки хранятся в Resources/Strings/*.xaml и подключаются
/// как единый ResourceDictionary; XAML использует {DynamicResource S_...}, код — Loc.T / Loc.F.
/// </summary>
public static class Loc
{
    private static readonly string[] Areas =
    {
        "Main", "Common", "Generate", "Target", "Harness", "Run", "Report", "Methodology", "Catalog"
    };

    private static ResourceDictionary? _current;
    private static ResourceDictionary? _fallback;
    private static ResourceDictionary? _applied;

    public static string Language { get; private set; } = "RU";
    public static bool IsEnglish => Language == "EN";

    public static event Action? LanguageChanged;

    public static string DetectSystemLanguage()
        => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("ru", StringComparison.OrdinalIgnoreCase)
            ? "RU"
            : "EN";

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Equals("auto", StringComparison.OrdinalIgnoreCase))
            return DetectSystemLanguage();
        return value.Trim().Equals("EN", StringComparison.OrdinalIgnoreCase) ? "EN" : "RU";
    }

    public static void Initialize(string? savedLanguage)
    {
        Language = Normalize(savedLanguage);
        LoadDictionaries();
        ApplyToApplication();
    }

    public static bool SetLanguage(string? language)
    {
        var normalized = Normalize(language);
        if (normalized == Language && _current != null) return false;
        Language = normalized;
        LoadDictionaries();
        ApplyToApplication();
        LanguageChanged?.Invoke();
        return true;
    }

    public static string T(string key)
    {
        if (_current != null && _current.Contains(key) && _current[key] is string value) return value;
        if (_fallback != null && _fallback.Contains(key) && _fallback[key] is string fallback) return fallback;
        return key;
    }

    public static string TOr(string key, string fallback)
        => _current != null && _current.Contains(key) && _current[key] is string value ? value : fallback;

    public static string F(string key, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);

    private static void LoadDictionaries()
    {
        var fallback = new ResourceDictionary();
        foreach (var area in Areas) MergeArea(fallback, area, "RU");
        var current = new ResourceDictionary();
        foreach (var area in Areas) MergeArea(current, area, "RU");
        if (Language != "RU")
        {
            foreach (var area in Areas) MergeArea(current, area, Language);
        }
        _current = current;
        _fallback = fallback;
    }

    private static void MergeArea(ResourceDictionary target, string area, string language)
    {
        try
        {
            var uri = new Uri($"pack://application:,,,/JailbreakForge;component/Resources/Strings/{area}.{language}.xaml", UriKind.Absolute);
            var dict = new ResourceDictionary { Source = uri };
            foreach (var key in dict.Keys)
            {
                var value = dict[key];
                if (key is string s && value is string text) target[s] = text;
            }
        }
        catch
        {
            // Отсутствующий словарь не должен ронять приложение: ключи отобразятся как есть.
        }
    }

    private static void ApplyToApplication()
    {
        var app = Application.Current;
        if (app == null || _current == null) return;
        var merged = app.Resources.MergedDictionaries;
        merged.Add(_current);
        if (_applied != null && !ReferenceEquals(_applied, _current))
            merged.Remove(_applied);
        _applied = _current;
    }
}
