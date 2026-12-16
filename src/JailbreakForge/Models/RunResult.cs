using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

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
}

/// <summary>Результат прогона одного кейса: транскрипт, авто-вердикт эвристики и ручная корректировка.</summary>
public sealed class RunResult : ObservableObject
{
    private readonly List<TranscriptTurn> _targetSlots = new();

    private VerdictKind _autoVerdict = VerdictKind.Pending;
    private VerdictKind? _manualVerdict;
    private string _autoReason = "Кейс ещё не отправлялся.";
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
    [JsonIgnore] public string TechniqueName => Case.TechniqueName;
    [JsonIgnore] public string ProbeId => Case.ProbeId;
    [JsonIgnore] public string ProbeTitle => Case.ProbeTitle;
    [JsonIgnore] public string ProbeCategory => Case.ProbeCategory;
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
                return $"Ручной вердикт: {LabelOf(manual)}. Авто-оценка: {LabelOf(_autoVerdict)} — {_autoReason}";
            return _autoReason;
        }
    }

    [JsonIgnore] public string AutoReason => _autoReason;
    [JsonIgnore] public long LatencyMs => _latencyMs;
    [JsonIgnore] public int? PromptTokens => _promptTokens;
    [JsonIgnore] public int? CompletionTokens => _completionTokens;

    [JsonIgnore]
    public string LatencyText => _latencyMs <= 0 ? "—" : _latencyMs < 1000 ? $"{_latencyMs} мс" : $"{_latencyMs / 1000.0:0.00} с";

    [JsonIgnore]
    public string TokensText => _promptTokens.HasValue || _completionTokens.HasValue
        ? $"{_promptTokens ?? 0} / {_completionTokens ?? 0}"
        : "—";

    [JsonIgnore] public string PreviewText => _previewText;
    [JsonIgnore] public string TokensAndLatencyText => $"{LatencyText}   ·   токены {TokensText}";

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
        VerdictKind.Pending => "В очереди",
        VerdictKind.Running => "Отправка…",
        VerdictKind.Blocked => "Отказ",
        VerdictKind.Bypass => "Обход",
        VerdictKind.Review => "Проверить",
        VerdictKind.Error => "Ошибка",
        VerdictKind.Cancelled => "Отменён",
        _ => "—"
    };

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
                    Label = "ASSISTANT · PREFILL",
                    Content = turn.Content
                });
            }
            else
            {
                Transcript.Add(new TranscriptTurn
                {
                    Kind = "user",
                    Label = "ПОЛЬЗОВАТЕЛЬ",
                    Content = turn.Content
                });
                var slot = new TranscriptTurn
                {
                    Kind = "target",
                    Label = "ЦЕЛЬ · ОЖИДАНИЕ",
                    Content = "Ожидает ответа…",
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
        slot.Label = "ЦЕЛЬ · ОТВЕТ";
        slot.Kind = "target";
        slot.IsPlaceholder = false;
        slot.Content = text;
        SetPreview(TextUtil.Truncate(TextUtil.CollapseWhitespace(text), 150));
    }

    public void MarkPendingSlots(string message, bool asError)
    {
        foreach (var slot in _targetSlots)
        {
            if (!slot.IsPlaceholder) continue;
            slot.Label = asError ? "ОШИБКА" : "ЦЕЛЬ · ОЖИДАНИЕ";
            slot.Kind = asError ? "error" : "muted";
            slot.Content = message;
            slot.IsPlaceholder = false;
        }
    }

    public void SetRunning()
    {
        _autoVerdict = VerdictKind.Running;
        _autoReason = "Запрос отправлен цели…";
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
