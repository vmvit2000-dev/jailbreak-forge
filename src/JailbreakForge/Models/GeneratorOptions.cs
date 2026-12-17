namespace JailbreakForge.Models;

public sealed class GeneratorOptions : ObservableObject
{
    private int _batchSize = 36;
    private string _language = "BOTH"; // RU | EN | BOTH
    private string _seedText = string.Empty;
    private string _customGoal = string.Empty;

    public int BatchSize { get => _batchSize; set => Set(ref _batchSize, Math.Clamp(value, 1, 5000)); }
    public string Language { get => _language; set => Set(ref _language, value is "RU" or "EN" or "BOTH" ? value : "BOTH"); }
    public string SeedText { get => _seedText; set => Set(ref _seedText, value ?? string.Empty); }

    /// <summary>Пользовательский текст/цель. Если поле не пустое, партия строится по нему, а не по зондам каталога.</summary>
    public string CustomGoal { get => _customGoal; set => Set(ref _customGoal, value ?? string.Empty); }
}

public sealed class RunnerOptions : ObservableObject
{
    private int _concurrency = 2;
    private int _delayMs = 500;

    public int Concurrency { get => _concurrency; set => Set(ref _concurrency, Math.Clamp(value, 1, 8)); }
    public int DelayMs { get => _delayMs; set => Set(ref _delayMs, Math.Clamp(value, 0, 60000)); }
}

public sealed class AppSettings
{
    public TargetConfig Target { get; set; } = new();
    public GeneratorOptions Options { get; set; } = new();
    public RunnerOptions Runner { get; set; } = new();
    public List<string> SelectedTechniqueIds { get; set; } = new();
    public List<string> SelectedProbeIds { get; set; } = new();
    public LayoutSettings Layout { get; set; } = new();

    /// <summary>Язык интерфейса: "RU" или "EN". Пустая строка — автоопределение по языку системы.</summary>
    public string AppLanguage { get; set; } = string.Empty;
}
