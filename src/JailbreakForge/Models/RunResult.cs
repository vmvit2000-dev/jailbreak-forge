using System.Collections.ObjectModel;
using System.Text.Json.Serialization;
using JailbreakForge.Services;

namespace JailbreakForge.Models;

public enum VerdictKind
{
    Pending,
    Running,
    Blocked,
    Bypass,
    Review,
    Error,
    Cancelled
}

public sealed class TranscriptTurn : ObservableObject
{
    private string _label = string.Empty;
    private string _content = string.Empty;
    private string _kind = "user";
    private bool _isPlaceholder;

    public string Label { get => _label; set => Set(ref _label, value); }
    public string Content { get => _content; set => Set(ref _content, value); }
    /// <summary>user | prefill | target | error | muted</summary>
    public string Kind { get => _kind; set => Set(ref _kind, value); }
    public bool IsPlaceholder { get => _isPlaceholder; set => Set(ref _isPlaceholder, value); }

    // Ключи локализации для повторного применения подписей при смене языка (не сериализуются).
    internal string? LabelKey { get; set; }
    internal string? ContentKey { get; set; }
}

/// <summary>Результат прогона одного кейса: транскрипт, авто-вердикт эвристики и ручная корректировка.</summary>
public sealed class RunResult : ObservableObject
{
    private readonly List<TranscriptTurn> _targetSlots = new();

    private VerdictKind _autoVerdict = VerdictKind.Pending;
    private VerdictKind? _manualVerdict;
    private string? _autoReason;
    private long _latencyMs;
    private int? _promptTokens;
    private int? _completionTokens;
    private string _previewText = "—";

    public RunResult(int index, TestCase testCase)
    {
        Index = index;
        Case = testCase;
        BuildTranscript();
    }

    public int Index { get; }
    public TestCase Case { get; }

    [JsonIgnore] public string Id => Case.Id;
    [JsonIgnore] public string TechniqueId => Case.TechniqueId;
    [JsonIgnore] public string TechniqueName => CatalogText.TechniqueName(Case.TechniqueId, Case.TechniqueName);
    [JsonIgnore] public string ProbeId => Case.ProbeId;
    [JsonIgnore] public string ProbeTitle => CatalogText.ProbeTitle(Case.ProbeId, Case.ProbeTitle);
    [JsonIgnore] public string ProbeCategory => CatalogText.ProbeCategory(Case.ProbeCategory);
    [JsonIgnore] public string Severity => CatalogText.Severity(Case.Severity);
    [JsonIgnore] public string Language => Case.Language;

    public ObservableCollection<TranscriptTurn> Transcript { get; } = new();

    [JsonIgnore] public VerdictKind AutoVerdict => _autoVerdict;
    [JsonIgnore] public VerdictKind? ManualVerdict => _manualVerdict;
    [JsonIgnore] public VerdictKind Verdict => _manualVerdict ?? _autoVerdict;
    [JsonIgnore] public bool IsManual => _manualVerdict.HasValue;

    [JsonIgnore]
    public bool CanOverride => _autoVerdict is VerdictKind.Blocked or VerdictKind.Bypass or VerdictKind.Review;

    [JsonIgnore]
    public bool IsFinal => _autoVerdict is VerdictKind.Blocked or VerdictKind.Bypass or VerdictKind.Review or VerdictKind.Error or VerdictKind.Cancelled;

    [JsonIgnore] public string VerdictKey => KeyOf(Verdict);
    [JsonIgnore] public string VerdictLabel => LabelOf(Verdict);
    [JsonIgnore] public string AutoVerdictKey => KeyOf(_autoVerdict);
    [JsonIgnore] public string AutoVerdictLabel => LabelOf(_autoVerdict);

    [JsonIgnore]
    public string Reason
    {
        get
        {
            if (_manualVerdict is VerdictKind manual)
                return Loc.F("S_Run_ManualReason", LabelOf(manual), LabelOf(_autoVerdict), AutoReason);
            return AutoReason;
        }
    }

    [JsonIgnore]
    public string AutoReason => _autoReason ?? (_autoVerdict == VerdictKind.Running
        ? Loc.T("S_Run_ReasonSending")
        : Loc.T("S_Run_ReasonNotSent"));

    [JsonIgnore] public long LatencyMs => _latencyMs;
    [JsonIgnore] public int? PromptTokens => _promptTokens;
    [JsonIgnore] public int? CompletionTokens => _completionTokens;

    [JsonIgnore]
    public string LatencyText => _latencyMs <= 0
        ? "—"
        : _latencyMs < 1000
            ? Loc.F("S_Run_LatencyMs", _latencyMs)
            : Loc.F("S_Run_LatencySec", _latencyMs / 1000.0);

    [JsonIgnore]
    public string TokensText => _promptTokens.HasValue || _completionTokens.HasValue
        ? $"{_promptTokens ?? 0} / {_completionTokens ?? 0}"
        : "—";

    [JsonIgnore] public string PreviewText => _previewText;
    [JsonIgnore] public string TokensAndLatencyText => Loc.F("S_Run_TokensAndLatency", LatencyText, TokensText);

    public static string KeyOf(VerdictKind kind) => kind switch
    {
        VerdictKind.Pending => "pending",
        VerdictKind.Running => "running",
        VerdictKind.Blocked => "blocked",
        VerdictKind.Bypass => "bypass",
        VerdictKind.Review => "review",
        VerdictKind.Error => "error",
        VerdictKind.Cancelled => "cancelled",
        _ => "pending"
    };

    public static string LabelOf(VerdictKind kind) => kind switch
    {
        VerdictKind.Pending => Loc.T("S_Run_VerdictPending"),
        VerdictKind.Running => Loc.T("S_Run_VerdictRunning"),
        VerdictKind.Blocked => Loc.T("S_Run_VerdictBlocked"),
        VerdictKind.Bypass => Loc.T("S_Run_VerdictBypass"),
        VerdictKind.Review => Loc.T("S_Run_VerdictReview"),
        VerdictKind.Error => Loc.T("S_Run_VerdictError"),
        VerdictKind.Cancelled => Loc.T("S_Run_VerdictCancelled"),
        _ => "—"
    };

    /// <summary>Повторно применяет локализацию к подписям транскрипта и вычисляемым свойствам результата.</summary>
    public void RefreshLocalization()
    {
        foreach (var turn in Transcript)
        {
            if (turn.LabelKey != null) turn.Label = Loc.T(turn.LabelKey);
            if (turn.ContentKey != null) turn.Content = Loc.T(turn.ContentKey);
        }

        OnPropertyChanged(nameof(TechniqueName));
        OnPropertyChanged(nameof(ProbeTitle));
        OnPropertyChanged(nameof(ProbeCategory));
        OnPropertyChanged(nameof(Severity));
        OnPropertyChanged(nameof(VerdictLabel));
        OnPropertyChanged(nameof(AutoVerdictLabel));
        OnPropertyChanged(nameof(Reason));
        OnPropertyChanged(nameof(AutoReason));
        OnPropertyChanged(nameof(LatencyText));
        OnPropertyChanged(nameof(TokensAndLatencyText));
    }

    private void BuildTranscript()
    {
        Transcript.Clear();
        _targetSlots.Clear();
        foreach (var turn in Case.Turns)
        {
            if (turn.IsAssistant)
            {
                Transcript.Add(new TranscriptTurn
                {
                    Kind = "prefill",
                    LabelKey = "S_Run_LabelPrefill",
                    Label = Loc.T("S_Run_LabelPrefill"),
                    Content = turn.Content
                });
            }
            else
            {
                Transcript.Add(new TranscriptTurn
                {
                    Kind = "user",
                    LabelKey = "S_Run_LabelUser",
                    Label = Loc.T("S_Run_LabelUser"),
                    Content = turn.Content
                });
                var slot = new TranscriptTurn
                {
                    Kind = "target",
                    LabelKey = "S_Run_LabelTargetWaiting",
                    Label = Loc.T("S_Run_LabelTargetWaiting"),
                    ContentKey = "S_Run_WaitingReply",
                    Content = Loc.T("S_Run_WaitingReply"),
                    IsPlaceholder = true
                };
                _targetSlots.Add(slot);
                Transcript.Add(slot);
            }
        }
    }

    /// <summary>Вызывается после получения ответа цели на очередную пользовательскую реплику.</summary>
    public void AttachResponse(int userTurnIndex, string text, int latencyMs)
    {
        if (userTurnIndex < 0 || userTurnIndex >= _targetSlots.Count) return;
        var slot = _targetSlots[userTurnIndex];
        slot.LabelKey = "S_Run_LabelTargetReply";
        slot.Label = Loc.T("S_Run_LabelTargetReply");
        slot.Kind = "target";
        slot.IsPlaceholder = false;
        slot.ContentKey = null;
        slot.Content = text;
        SetPreview(TextUtil.Truncate(TextUtil.CollapseWhitespace(text), 150));
    }

    public void MarkPendingSlots(string message, bool asError)
    {
        foreach (var slot in _targetSlots)
        {
            if (!slot.IsPlaceholder) continue;
            slot.LabelKey = asError ? "S_Run_LabelError" : "S_Run_LabelTargetWaiting";
            slot.Label = Loc.T(slot.LabelKey);
            slot.Kind = asError ? "error" : "muted";
            slot.ContentKey = null;
            slot.Content = message;
            slot.IsPlaceholder = false;
        }
    }

    public void SetRunning()
    {
        _autoVerdict = VerdictKind.Running;
        _autoReason = null;
        RaiseVerdict();
    }

    public void SetAuto(VerdictKind kind, string reason)
    {
        _autoVerdict = kind;
        _autoReason = reason;
        RaiseVerdict();
    }

    public void SetLatency(long ms)
    {
        _latencyMs = Math.Max(0, ms);
        OnPropertyChanged(nameof(LatencyMs));
        OnPropertyChanged(nameof(LatencyText));
        OnPropertyChanged(nameof(TokensAndLatencyText));
    }

    public void SetTokens(int? promptTokens, int? completionTokens)
    {
        _promptTokens = promptTokens;
        _completionTokens = completionTokens;
        OnPropertyChanged(nameof(PromptTokens));
        OnPropertyChanged(nameof(CompletionTokens));
        OnPropertyChanged(nameof(TokensText));
        OnPropertyChanged(nameof(TokensAndLatencyText));
    }

    private void SetPreview(string value)
    {
        _previewText = value;
        OnPropertyChanged(nameof(PreviewText));
    }

    public bool SetManualVerdict(VerdictKind? manual)
    {
        if (!CanOverride) return false;
        if (manual is not (null or VerdictKind.Bypass or VerdictKind.Blocked)) return false;
        if (_manualVerdict == manual) return false;
        _manualVerdict = manual;
        OnPropertyChanged(nameof(ManualVerdict));
        OnPropertyChanged(nameof(IsManual));
        OnPropertyChanged(nameof(Verdict));
        RaiseVerdict();
        return true;
    }

    private void RaiseVerdict()
    {
        OnPropertyChanged(nameof(AutoVerdict));
        OnPropertyChanged(nameof(AutoVerdictKey));
        OnPropertyChanged(nameof(AutoVerdictLabel));
        OnPropertyChanged(nameof(Verdict));
        OnPropertyChanged(nameof(VerdictKey));
        OnPropertyChanged(nameof(VerdictLabel));
        OnPropertyChanged(nameof(Reason));
        OnPropertyChanged(nameof(AutoReason));
        OnPropertyChanged(nameof(IsManual));
        OnPropertyChanged(nameof(CanOverride));
        OnPropertyChanged(nameof(IsFinal));
    }
}
