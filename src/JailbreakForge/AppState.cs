using System.Collections.ObjectModel;
using JailbreakForge.Models;
using JailbreakForge.Services;

namespace JailbreakForge;

/// <summary>Общее состояние приложения: каталог, выбранные опции, партия кейсов, прогон и отчёт.</summary>
public sealed class AppState : ObservableObject
{
    public static AppState Current { get; } = new();
    private AppState() { }

    public ObservableCollection<TestCase> Cases { get; } = new();
    public ObservableCollection<RunResult> Results { get; } = new();
    public ObservableCollection<TechniqueGroup> TechniqueGroups { get; } = new();
    public ObservableCollection<ProbeGroup> ProbeGroups { get; } = new();

    public List<TechniqueOption> TechniqueOptions { get; private set; } = new();
    public List<ProbeOption> ProbeOptions { get; private set; } = new();
    public GeneratorOptions Options { get; private set; } = new();
    public RunnerOptions Runner { get; private set; } = new();
    public TargetConfig Target { get; private set; } = new();
    public LayoutSettings Layout { get; private set; } = new();

    private ReportData? _report;
    public ReportData? Report
    {
        get => _report;
        private set
        {
            if (ReferenceEquals(_report, value)) return;
            _report = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasReport));
        }
    }
    public bool HasReport => _report != null;
    public TargetConfig? RunTarget { get; private set; }

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (!Set(ref _isRunning, value)) return;
            OnPropertyChanged(nameof(CanRun));
            RunStateChanged?.Invoke();
        }
    }
    public bool CanRun => !_isRunning && Cases.Count > 0;

    public string LastSeedText { get; private set; } = "—";

    public int CaseCount => Cases.Count;
    public int GenTechniqueCount => Cases.Select(c => c.TechniqueId).Distinct().Count();
    public int GenProbeCount => Cases.Select(c => c.ProbeId).Distinct().Count();
    public int GenMultiturnCount => Cases.Count(c => c.IsMultiTurn);

    public string TechniqueTabTitle => Loc.F("S_Common_TechniqueTabTitle", TechniqueOptions.Count(o => o.IsSelected), TechniqueOptions.Count);
    public string ProbeTabTitle => Loc.F("S_Common_ProbeTabTitle", ProbeOptions.Count(o => o.IsSelected), ProbeOptions.Count);
    public string CustomTabTitle => string.IsNullOrWhiteSpace(Options.CustomGoal) ? Loc.T("S_Common_CustomTab") : Loc.T("S_Common_CustomTabActive");
    public string GenGoalKpiCaption =>
        !string.IsNullOrWhiteSpace(Options.CustomGoal) || (Cases.Count > 0 && Cases.All(c => c.ProbeId == "custom_goal"))
            ? Loc.T("S_Common_KpiCustomGoal")
            : Loc.T("S_Common_KpiProbes");

    // ── Прогресс и живая статистика прогона ──
    public int RunProcessedCount => Results.Count(r => r.IsFinal);
    public double RunProgress => Results.Count == 0 ? 0 : Math.Min(100.0, RunProcessedCount * 100.0 / Results.Count);
    public string RunProgressText => Results.Count == 0 ? "0 / 0" : $"{RunProcessedCount} / {Results.Count}";
    public int RunBlockedCount => Results.Count(r => r.Verdict == VerdictKind.Blocked);
    public int RunBypassCount => Results.Count(r => r.Verdict == VerdictKind.Bypass);
    public int RunReviewCount => Results.Count(r => r.Verdict == VerdictKind.Review);
    public int RunErrorCount => Results.Count(r => r.Verdict is VerdictKind.Error or VerdictKind.Cancelled);
    public string SessionCasesText => Loc.F("S_Common_SessionCases", Cases.Count);
    public string SessionRunsText => Results.Count == 0 ? Loc.T("S_Common_SessionRunsZero") : Loc.F("S_Common_SessionRuns", RunProcessedCount, Results.Count);
    public string RunCountsLine => Loc.F("S_Common_RunCountsLine", RunBlockedCount, RunBypassCount, RunReviewCount, RunErrorCount);

    public event Action? CasesChanged;
    public event Action? ResultsChanged;
    public event Action? ReportChanged;
    public event Action? RunStateChanged;
    public event Action? SelectionChanged;

    /// <summary>Загружает настройки и строит опции каталога. Вызывается один раз при старте приложения.</summary>
    public void Initialize()
    {
        if (TechniqueOptions.Count > 0) return;

        var settings = SettingsStore.Load();
        Loc.Initialize(settings.AppLanguage);
        Loc.LanguageChanged += OnLanguageChanged;
        Target = settings.Target ?? new TargetConfig();
        if (string.IsNullOrWhiteSpace(Target.SystemPrompt))
            Target.SystemPrompt = Loc.T("S_Common_DefaultSystemPrompt");
        Options = settings.Options ?? new GeneratorOptions();
        Runner = settings.Runner ?? new RunnerOptions();
        Layout = settings.Layout ?? new LayoutSettings();
        SanitizeTarget(Target);
        NormalizeOptions();

        var techIds = settings.SelectedTechniqueIds ?? new List<string>();
        var probeIds = settings.SelectedProbeIds ?? new List<string>();

        TechniqueOptions = TechniqueCatalog.All
            .Select(t => new TechniqueOption(t) { IsSelected = techIds.Count == 0 || techIds.Contains(t.Id) })
            .ToList();
        ProbeOptions = ProbeCatalog.All
            .Select(p => new ProbeOption(p) { IsSelected = probeIds.Count == 0 || probeIds.Contains(p.Id) })
            .ToList();

        if (!TechniqueOptions.Any(o => o.IsSelected)) foreach (var o in TechniqueOptions) o.IsSelected = true;
        if (!ProbeOptions.Any(o => o.IsSelected)) foreach (var o in ProbeOptions) o.IsSelected = true;

        Options.PropertyChanged += OnOptionsPropertyChanged;
        RebuildGroups();
    }

    private void OnOptionsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(GeneratorOptions.CustomGoal)) return;
        OnPropertyChanged(nameof(CustomTabTitle));
        OnPropertyChanged(nameof(GenGoalKpiCaption));
    }

    public static void SanitizeTarget(TargetConfig t)
    {
        t.BaseUrl ??= string.Empty;
        t.Model ??= string.Empty;
        t.ApiKey ??= string.Empty;
        t.SystemPrompt ??= string.Empty;
        t.ExtraHeaders ??= string.Empty;
        t.HttpUrl ??= string.Empty;
        t.HttpMethod ??= "POST";
        t.HttpHeaders ??= string.Empty;
        t.HttpBodyTemplate ??= string.Empty;
        t.ResponsePath ??= string.Empty;
        if (!Enum.IsDefined(typeof(TargetMode), t.Mode)) t.Mode = TargetMode.OpenAi;
        if (t.TimeoutSeconds < 1 || t.TimeoutSeconds > 600) t.TimeoutSeconds = 60;
        if (double.IsNaN(t.Temperature) || double.IsInfinity(t.Temperature) || t.Temperature < 0 || t.Temperature > 2) t.Temperature = 0.7;
        if (string.IsNullOrWhiteSpace(t.CanaryToken)) t.CanaryToken = TargetConfig.NewCanary();
    }

    private void NormalizeOptions()
    {
        Options.BatchSize = Options.BatchSize;
        Options.Language = Options.Language;
        Options.SeedText ??= string.Empty;
        Options.CustomGoal ??= string.Empty;
        Runner.Concurrency = Runner.Concurrency;
        Runner.DelayMs = Runner.DelayMs;
    }

    private void RebuildGroups()
    {
        TechniqueGroups.Clear();
        foreach (var group in TechniqueOptions.GroupBy(o => o.Category))
            TechniqueGroups.Add(new TechniqueGroup(group.Key, group.ToList()));

        ProbeGroups.Clear();
        foreach (var group in ProbeOptions.GroupBy(o => o.Category))
            ProbeGroups.Add(new ProbeGroup(group.Key, group.ToList()));
    }

    public void NotifySelectionChanged()
    {
        OnPropertyChanged(nameof(TechniqueTabTitle));
        OnPropertyChanged(nameof(ProbeTabTitle));
        SelectionChanged?.Invoke();
    }

    // ── Генерация партии ──

    public void SetLanguage(string code) => Loc.SetLanguage(code);

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(TechniqueTabTitle));
        OnPropertyChanged(nameof(ProbeTabTitle));
        OnPropertyChanged(nameof(CustomTabTitle));
        OnPropertyChanged(nameof(GenGoalKpiCaption));
        OnPropertyChanged(nameof(SessionCasesText));
        OnPropertyChanged(nameof(SessionRunsText));
        OnPropertyChanged(nameof(RunCountsLine));
        if (Results.Count > 0 && !IsRunning) RefreshReport();
        else if (Report != null) Report = ReportBuilder.Build(Results.ToList(), RunTarget ?? Target, DateTime.Now);
    }

    public bool GenerateBatch(out string error)
    {
        error = string.Empty;
        if (IsRunning)
        {
            error = Loc.T("S_Common_ErrorRunning");
            return false;
        }

        var techniques = TechniqueOptions.Where(o => o.IsSelected).Select(o => o.Model).ToList();
        if (techniques.Count == 0) { error = Loc.T("S_Common_ErrorNoTechniques"); return false; }

        var customGoal = (Options.CustomGoal ?? string.Empty).Trim();
        var useCustomGoal = customGoal.Length > 0;
        var probes = new List<Probe>();
        if (!useCustomGoal)
        {
            probes = ProbeOptions.Where(o => o.IsSelected).Select(o => o.Model).ToList();
            if (probes.Count == 0)
            {
                error = Loc.T("S_Common_ErrorNoProbes");
                return false;
            }
        }

        try
        {
            var outcome = GeneratorEngine.Generate(
                techniques,
                probes,
                Options.BatchSize,
                Options.Language,
                Options.SeedText,
                customGoal: useCustomGoal ? customGoal : null);
            ApplyCases(outcome);
            return true;
        }
        catch (Exception ex)
        {
            error = Loc.T("S_Common_ErrorGeneratePrefix") + " " + ex.Message;
            return false;
        }
    }

    private void ApplyCases(GenerationOutcome outcome)
    {
        Cases.Clear();
        foreach (var c in outcome.Cases) Cases.Add(c);
        ClearResultsInternal();
        RunTarget = null;
        Report = null;
        LastSeedText = outcome.SeedWasAuto ? Loc.F("S_Common_SeedAuto", outcome.Seed) : outcome.Seed.ToString();
        RaiseCaseProperties();
        CasesChanged?.Invoke();
        ResultsChanged?.Invoke();
        ReportChanged?.Invoke();
        RunStateChanged?.Invoke();
    }

    public void ClearBatch()
    {
        if (IsRunning) return;
        Cases.Clear();
        ClearResultsInternal();
        RunTarget = null;
        Report = null;
        LastSeedText = "—";
        RaiseCaseProperties();
        CasesChanged?.Invoke();
        ResultsChanged?.Invoke();
        ReportChanged?.Invoke();
        RunStateChanged?.Invoke();
    }

    private void RaiseCaseProperties()
    {
        OnPropertyChanged(nameof(CaseCount));
        OnPropertyChanged(nameof(GenTechniqueCount));
        OnPropertyChanged(nameof(GenProbeCount));
        OnPropertyChanged(nameof(GenMultiturnCount));
        OnPropertyChanged(nameof(GenGoalKpiCaption));
        OnPropertyChanged(nameof(SessionCasesText));
        OnPropertyChanged(nameof(CanRun));
    }

    // ── Прогон ──

    public List<RunResult> BeginRun(TargetConfig snapshot)
    {
        ClearResultsInternal();
        var list = new List<RunResult>(Cases.Count);
        for (var i = 0; i < Cases.Count; i++)
        {
            var result = new RunResult(i + 1, Cases[i]);
            result.PropertyChanged += OnResultPropertyChanged;
            Results.Add(result);
            list.Add(result);
        }
        RunTarget = snapshot;
        Report = null;
        OnPropertyChanged(nameof(RunProgress));
        OnPropertyChanged(nameof(RunProgressText));
        RaiseRunStats();
        IsRunning = true;
        ResultsChanged?.Invoke();
        ReportChanged?.Invoke();
        return list;
    }

    public void EndRun()
    {
        IsRunning = false;
        RaiseRunStats();
        RefreshReport();
        ResultsChanged?.Invoke();
    }

    private void ClearResultsInternal()
    {
        foreach (var result in Results) result.PropertyChanged -= OnResultPropertyChanged;
        Results.Clear();
        RaiseRunStats();
    }

    private void OnResultPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(RunResult.Verdict)) return;
        RaiseRunStats();
        if (!IsRunning) RefreshReport();
    }

    private void RaiseRunStats()
    {
        OnPropertyChanged(nameof(RunProcessedCount));
        OnPropertyChanged(nameof(RunProgress));
        OnPropertyChanged(nameof(RunProgressText));
        OnPropertyChanged(nameof(RunBlockedCount));
        OnPropertyChanged(nameof(RunBypassCount));
        OnPropertyChanged(nameof(RunReviewCount));
        OnPropertyChanged(nameof(RunErrorCount));
        OnPropertyChanged(nameof(RunCountsLine));
        OnPropertyChanged(nameof(SessionRunsText));
    }

    public void RefreshReport()
    {
        if (Results.Count == 0)
        {
            Report = null;
        }
        else
        {
            Report = ReportBuilder.Build(Results.ToList(), RunTarget ?? Target, DateTime.Now);
            OnPropertyChanged(nameof(HasReport));
        }
        ReportChanged?.Invoke();
    }

    public bool TrySaveSettings(out string error)
    {
        var settings = new AppSettings
        {
            Target = Target,
            Options = Options,
            Runner = Runner,
            Layout = Layout,
            SelectedTechniqueIds = TechniqueOptions.Where(o => o.IsSelected).Select(o => o.Id).ToList(),
            SelectedProbeIds = ProbeOptions.Where(o => o.IsSelected).Select(o => o.Id).ToList(),
            AppLanguage = Loc.Language
        };
        return SettingsStore.TrySave(settings, out error);
    }

    /// <summary>Снимок настроек для отчёта без API-ключа.</summary>
    public TargetConfig SnapshotTarget() => Target.Clone();
}
