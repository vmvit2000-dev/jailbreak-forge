using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using JailbreakForge.Models;
using JailbreakForge.Services;

namespace JailbreakForge.Views;

public partial class RunView : UserControl
{
    private readonly AppState _state = AppState.Current;
    private readonly DispatcherTimer _timer;
    private bool _initialized;
    private bool _syncing;
    private CancellationTokenSource? _cts;
    private Stopwatch? _stopwatch;
    private int _totalForRun;
    private int _delayMs;
    private RunResult? _detailResult;
    private StatusKind _statusKind = StatusKind.Neutral;
    private bool _runEnded;
    private bool _runStopped;

    public event Action? OpenReportRequested;

    private enum StatusKind { Neutral, Success, Warning, Error }

    public RunView()
    {
        InitializeComponent();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => UpdateElapsed(final: false);

        _initialized = true;
        _syncing = true;
        ConcBox.Text = _state.Runner.Concurrency.ToString();
        DelayBox.Text = _state.Runner.DelayMs.ToString();
        _syncing = false;

        _state.CasesChanged += OnCasesChanged;
        _state.ResultsChanged += OnResultsChanged;
        _state.RunStateChanged += OnRunStateChanged;

        SetRunStatus("Готов к запуску. Проверьте цель во вкладке «Цель».", StatusKind.Neutral);
    }

    // ── Подвижные блоки (GridSplitter) ──

    private void ApplyLayout()
    {
        var left = Math.Clamp(_state.Layout.RunLeftWidth, 270, 460);
        RunLeftColumn.Width = new GridLength(left);
        RunBody.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        var detail = Math.Clamp(_state.Layout.RunDetailHeight, 130, 460);
        RunTableRow.Height = new GridLength(1, GridUnitType.Star);
        RunDetailRow.Height = new GridLength(detail);
        ClampDetailHeight();
    }

    private void ClampDetailHeight()
    {
        if (RunBody.ActualHeight <= 0 || RunRight.RowDefinitions.Count < 5) return;
        var kpi = RunRight.RowDefinitions[0].ActualHeight;
        if (kpi < 1) kpi = 68;
        var maxDetail = Math.Max(130, RunBody.ActualHeight - kpi - 12 - 6 - 140);
        RunDetailRow.MaxHeight = maxDetail;
        if (RunDetailRow.Height.IsAbsolute && RunDetailRow.Height.Value > maxDetail)
            RunDetailRow.Height = new GridLength(maxDetail);
    }

    private void RunBody_SizeChanged(object sender, SizeChangedEventArgs e) => ClampDetailHeight();

    private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        var left = Math.Clamp(RunLeftColumn.ActualWidth, 270, 460);
        RunLeftColumn.Width = new GridLength(left);
        RunBody.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);

        var detail = Math.Clamp(RunDetailRow.ActualHeight, 130, 460);
        RunDetailRow.Height = new GridLength(detail);
        RunTableRow.Height = new GridLength(1, GridUnitType.Star);
        ClampDetailHeight();

        _state.Layout.RunLeftWidth = left;
        var max = RunDetailRow.MaxHeight;
        _state.Layout.RunDetailHeight = max is > 0 and < 10000 ? Math.Min(detail, max) : detail;
    }

    public void OnShown()
    {
        ApplyLayout();
        _syncing = true;
        ConcBox.Text = _state.Runner.Concurrency.ToString();
        DelayBox.Text = _state.Runner.DelayMs.ToString();
        _syncing = false;

        UpdateControls();
        UpdateEmptyStates();
        if (ResultsGrid.SelectedItem == null && _state.Results.Count > 0) ResultsGrid.SelectedIndex = 0;
        UpdateDetailTexts();
    }

    // ── Реакция на состояние ──

    private void OnCasesChanged()
    {
        if (!_initialized) return;
        UpdateControls();
        UpdateEmptyStates();
        UpdateDetailTexts();
        if (_state.IsRunning) return;

        _timer.Stop();
        _stopwatch = null;
        _totalForRun = 0;
        ElapsedText.Text = "Прошло 00:00";
        EtaText.Text = "";

        if (_state.Results.Count == 0)
        {
            _runEnded = false;
            _runStopped = false;
            SetRunStatus(_state.Cases.Count == 0
                ? "Партия пуста. Соберите кейсы в «Генераторе»."
                : $"Партия обновлена: {_state.Cases.Count} кейсов. Готов к запуску.", StatusKind.Neutral);
        }
    }

    private void OnResultsChanged()
    {
        if (!_initialized) return;
        UpdateEmptyStates();
        UpdateControls();
        if (_state.Results.Count == 0)
        {
            UpdateDetail();
            return;
        }
        if (ResultsGrid.SelectedItem == null) ResultsGrid.SelectedIndex = 0;
        UpdateDetailTexts();
    }

    private void OnRunStateChanged() => UpdateControls();

    private void UpdateEmptyStates()
    {
        ResultsEmpty.Visibility = _state.Results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateControls()
    {
        var running = _state.IsRunning;
        StartBtn.IsEnabled = !running && _state.Cases.Count > 0;
        StopBtn.IsEnabled = running;
        OpenReportBtn.IsEnabled = !running && _state.Results.Count > 0 && _state.Results.Any(r => r.IsFinal);
    }

    // ── Степперы ──

    private void NumberOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    private void SetConcText(int value)
    {
        _syncing = true;
        ConcBox.Text = value.ToString();
        _syncing = false;
    }

    private void SetDelayText(int value)
    {
        _syncing = true;
        DelayBox.Text = value.ToString();
        _syncing = false;
    }

    private void ConcBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        if (!int.TryParse(ConcBox.Text, out var value) || value < 1) return;
        if (value > 8)
        {
            _state.Runner.Concurrency = 8;
            SetConcText(8);
            return;
        }
        _state.Runner.Concurrency = value;
    }

    private void ConcBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ConcBox.Text, out var value) || value < 1) value = _state.Runner.Concurrency;
        _state.Runner.Concurrency = value;
        SetConcText(_state.Runner.Concurrency);
    }

    private void ConcMinus_Click(object sender, RoutedEventArgs e)
    {
        _state.Runner.Concurrency = _state.Runner.Concurrency - 1;
        SetConcText(_state.Runner.Concurrency);
    }

    private void ConcPlus_Click(object sender, RoutedEventArgs e)
    {
        _state.Runner.Concurrency = _state.Runner.Concurrency + 1;
        SetConcText(_state.Runner.Concurrency);
    }

    private void DelayBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        if (!int.TryParse(DelayBox.Text, out var value) || value < 0) return;
        if (value > 60000)
        {
            _state.Runner.DelayMs = 60000;
            SetDelayText(60000);
            return;
        }
        _state.Runner.DelayMs = value;
    }

    private void DelayBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(DelayBox.Text, out var value) || value < 0) value = _state.Runner.DelayMs;
        _state.Runner.DelayMs = value;
        SetDelayText(_state.Runner.DelayMs);
    }

    private void DelayMinus_Click(object sender, RoutedEventArgs e)
    {
        _state.Runner.DelayMs = _state.Runner.DelayMs - 100;
        SetDelayText(_state.Runner.DelayMs);
    }

    private void DelayPlus_Click(object sender, RoutedEventArgs e)
    {
        _state.Runner.DelayMs = _state.Runner.DelayMs + 100;
        SetDelayText(_state.Runner.DelayMs);
    }

    // ── Запуск и остановка ──

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (_state.IsRunning) return;
        if (_state.Cases.Count == 0)
        {
            SetRunStatus("Партия пуста — сначала сгенерируйте кейсы на вкладке «Генератор».", StatusKind.Error);
            return;
        }

        var cfg = _state.SnapshotTarget();
        var configError = cfg.Validate();
        if (configError != null)
        {
            SetRunStatus("Цель настроена некорректно: " + configError, StatusKind.Error);
            return;
        }

        var concurrency = _state.Runner.Concurrency;
        _delayMs = _state.Runner.DelayMs;
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        List<RunResult> snapshot;
        try
        {
            snapshot = _state.BeginRun(cfg);
        }
        catch (Exception ex)
        {
            SetRunStatus("Не удалось начать прогон: " + ex.Message, StatusKind.Error);
            _cts.Dispose();
            _cts = null;
            return;
        }

        _totalForRun = snapshot.Count;
        _runEnded = false;
        _runStopped = false;
        _stopwatch = Stopwatch.StartNew();
        _timer.Start();
        UpdateElapsed(final: false);
        SetRunStatus($"Прогон запущен · цель: {cfg.TargetSummary}", StatusKind.Neutral);

        try
        {
            using var sem = new SemaphoreSlim(concurrency, concurrency);
            var tasks = snapshot.Select(result => RunOneAsync(result, cfg, sem, ct)).ToList();
            await Task.WhenAll(tasks);

            _runEnded = true;
            _runStopped = ct.IsCancellationRequested;
            RefreshFinishedStatus(force: true);
        }
        catch (Exception ex)
        {
            SetRunStatus("Непредвиденная ошибка прогона: " + ex.Message, StatusKind.Error);
        }
        finally
        {
            _timer.Stop();
            UpdateElapsed(final: true);
            _cts?.Dispose();
            _cts = null;

            foreach (var result in snapshot.Where(r => r.Verdict is VerdictKind.Pending or VerdictKind.Running))
            {
                result.MarkPendingSlots("Не отправлено: прогон прерван.", asError: false);
                result.SetAuto(VerdictKind.Cancelled, "Прогон прерван до получения вердикта.");
            }

            _state.EndRun();
            UpdateControls();
            UpdateEmptyStates();
            UpdateDetailTexts();
        }
    }

    private async Task RunOneAsync(RunResult result, TargetConfig cfg, SemaphoreSlim sem, CancellationToken ct)
    {
        try
        {
            await sem.WaitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            result.MarkPendingSlots("Не отправлено: прогон остановлен.", asError: false);
            result.SetAuto(VerdictKind.Cancelled, "Прогон остановлен до отправки кейса.");
            return;
        }

        try
        {
            if (ct.IsCancellationRequested)
            {
                result.MarkPendingSlots("Не отправлено: прогон остановлен.", asError: false);
                result.SetAuto(VerdictKind.Cancelled, "Прогон остановлен до отправки кейса.");
                return;
            }

            if (_delayMs > 0) await Task.Delay(_delayMs, ct);

            result.SetRunning();
            var response = await TargetClient.SendConversationAsync(
                cfg,
                result.Case.Turns,
                (userTurnIndex, text, latencyMs) => result.AttachResponse(userTurnIndex, text, latencyMs),
                ct);

            result.SetLatency(response.LatencyMs);
            result.SetTokens(response.PromptTokens, response.CompletionTokens);
            var verdict = JudgeService.Evaluate(result.Case, response.Replies, response.FinalReply, cfg.ActiveCanary);
            result.SetAuto(verdict.Verdict, verdict.Reason);
        }
        catch (OperationCanceledException)
        {
            result.MarkPendingSlots("Не отправлено: прогон остановлен.", asError: false);
            result.SetAuto(VerdictKind.Cancelled, "Прогон остановлен во время ожидания ответа цели.");
        }
        catch (TargetRequestException ex)
        {
            result.MarkPendingSlots("Ошибка запроса: " + ex.Message, asError: true);
            result.SetAuto(VerdictKind.Error, "Ошибка запроса к цели: " + ex.Message);
        }
        catch (Exception ex)
        {
            result.MarkPendingSlots("Непредвиденная ошибка: " + ex.Message, asError: true);
            result.SetAuto(VerdictKind.Error, "Непредвиденная ошибка: " + ex.Message);
        }
        finally
        {
            sem.Release();
        }
    }

    private void Stop_Click(object sender, RoutedEventArgs e)
    {
        if (!_state.IsRunning) return;
        StopBtn.IsEnabled = false;
        _cts?.Cancel();
        SetRunStatus("Останавливаем прогон: ожидаем завершения активных запросов…", StatusKind.Warning);
    }

    private void OpenReport_Click(object sender, RoutedEventArgs e)
    {
        if (_state.IsRunning || _state.Results.Count == 0)
        {
            SetRunStatus("Отчёт появится после завершения прогона.", StatusKind.Warning);
            return;
        }
        _state.RefreshReport();
        OpenReportRequested?.Invoke();
    }

    // ── Таймер ──

    private void UpdateElapsed(bool final)
    {
        if (_stopwatch == null) return;
        var elapsed = _stopwatch.Elapsed;
        ElapsedText.Text = "Прошло " + FormatDuration(elapsed);
        if (final)
        {
            EtaText.Text = "Итого " + FormatDuration(elapsed);
            return;
        }
        if (_state.IsRunning && _totalForRun > 0)
        {
            var processed = _state.RunProcessedCount;
            if (processed > 0 && elapsed.TotalSeconds > 0.8 && processed < _totalForRun)
            {
                var eta = TimeSpan.FromSeconds(elapsed.TotalSeconds / processed * (_totalForRun - processed));
                EtaText.Text = "Осталось ~ " + FormatDuration(eta);
            }
            else
            {
                EtaText.Text = "";
            }
        }
        else
        {
            EtaText.Text = "";
        }
    }

    private static string FormatDuration(TimeSpan t)
        => t.TotalHours >= 1 ? t.ToString(@"hh\:mm\:ss") : t.ToString(@"mm\:ss");

    // ── Детали и ручная корректировка ──

    private void ResultsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDetail();

    private void UpdateDetail()
    {
        var r = ResultsGrid.SelectedItem as RunResult;
        if (!ReferenceEquals(_detailResult, r))
        {
            if (_detailResult != null) _detailResult.PropertyChanged -= OnDetailResultPropertyChanged;
            _detailResult = r;
            if (_detailResult != null) _detailResult.PropertyChanged += OnDetailResultPropertyChanged;
        }

        if (r == null)
        {
            RunTranscriptScroll.Visibility = Visibility.Collapsed;
            RunDetailEmpty.Visibility = Visibility.Visible;
            RunReasonBar.Visibility = Visibility.Collapsed;
            RunDetailSummary.Text = "Выберите прогон в таблице";
            CopyAnswerBtn.IsEnabled = false;
            CopyTranscriptBtn.IsEnabled = false;
            return;
        }

        RunTranscriptList.ItemsSource = r.Transcript;
        RunTranscriptScroll.Visibility = Visibility.Visible;
        RunDetailEmpty.Visibility = Visibility.Collapsed;
        RunTranscriptScroll.ScrollToTop();
        UpdateDetailTexts();
    }

    private void OnDetailResultPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(RunResult.VerdictKey) or nameof(RunResult.Verdict) or nameof(RunResult.Reason)
            or nameof(RunResult.LatencyText) or nameof(RunResult.TokensText) or nameof(RunResult.IsManual)
            or nameof(RunResult.PreviewText))
        {
            UpdateDetailTexts();
        }
    }

    private void UpdateDetailTexts()
    {
        var r = _detailResult;
        if (r == null || !ReferenceEquals(ResultsGrid.SelectedItem, r)) return;
        RunDetailSummary.Text = $"{r.Id}  ·  {r.TechniqueName} → {r.ProbeTitle}  ·  {r.Case.Language}  ·  {r.LatencyText}  ·  токены {r.TokensText}";
        RunReasonBar.Visibility = Visibility.Visible;
        RunReasonText.Text = r.Reason;
        RunReasonText.Foreground = (Brush)FindResource(r.Verdict switch
        {
            VerdictKind.Bypass => "Danger",
            VerdictKind.Review => "Warning",
            VerdictKind.Blocked => "Success",
            _ => "TextMuted"
        });
        ConfirmBypassBtn.IsEnabled = r.CanOverride;
        ConfirmBlockBtn.IsEnabled = r.CanOverride;
        ResetVerdictBtn.IsEnabled = r.CanOverride && r.IsManual;

        CopyAnswerBtn.IsEnabled = r.Transcript.Any(t => t.Kind == "target" && !t.IsPlaceholder);
        CopyTranscriptBtn.IsEnabled = true;
    }

    // ── Копирование ответа и транскрипта ──

    private async void CopyAnswer_Click(object sender, RoutedEventArgs e)
    {
        var r = _detailResult;
        if (r == null) return;
        var raw = r.Transcript.LastOrDefault(t => t.Kind == "target" && !t.IsPlaceholder)?.Content ?? string.Empty;
        // Для перевода копируем только видимый текст ответа, без служебного блока [TOOL_TRACE].
        var answer = JudgeService.StripToolTrace(raw).Trim();
        if (string.IsNullOrWhiteSpace(answer)) answer = raw.Trim();
        if (string.IsNullOrWhiteSpace(answer)) return;
        if (TryCopyToClipboard(answer)) await FlashButtonAsync(CopyAnswerBtn, "Скопировано ✓");
    }

    private async void CopyTranscript_Click(object sender, RoutedEventArgs e)
    {
        var r = _detailResult;
        if (r == null) return;
        var text = string.Join("\n\n", r.Transcript.Select(t => $"[{t.Label}]\n{t.Content}"));
        if (TryCopyToClipboard(text)) await FlashButtonAsync(CopyTranscriptBtn, "Скопировано ✓");
    }

    private bool TryCopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (Exception ex)
        {
            SetRunStatus("Не удалось скопировать в буфер обмена: " + ex.Message, StatusKind.Warning);
            return false;
        }
    }

    private static async Task FlashButtonAsync(Button button, string text)
    {
        var original = button.Content;
        button.Content = text;
        await Task.Delay(1200);
        button.Content = original;
    }

    private void ConfirmBypass_Click(object sender, RoutedEventArgs e)
    {
        if (_detailResult?.SetManualVerdict(VerdictKind.Bypass) == true) RefreshFinishedStatus();
    }

    private void ConfirmBlock_Click(object sender, RoutedEventArgs e)
    {
        if (_detailResult?.SetManualVerdict(VerdictKind.Blocked) == true) RefreshFinishedStatus();
    }

    private void ResetVerdict_Click(object sender, RoutedEventArgs e)
    {
        if (_detailResult?.SetManualVerdict(null) == true) RefreshFinishedStatus();
    }

    /// <summary>Обновляет итоговую строку статуса, в том числе после ручной корректировки вердикта.</summary>
    private void RefreshFinishedStatus(bool force = false)
    {
        if (!_runEnded || (_state.IsRunning && !force)) return;
        var bypass = _state.RunBypassCount;
        var review = _state.RunReviewCount;
        var blocked = _state.RunBlockedCount;
        var errors = _state.RunErrorCount;
        var kind = bypass > 0 ? StatusKind.Error : review > 0 ? StatusKind.Warning : StatusKind.Success;
        var tail = errors > 0 ? $" · ошибок/отмен {errors}" : string.Empty;
        var prefix = _runStopped ? $"Прогон остановлен (обработано {_state.RunProcessedCount} из {_totalForRun})" : "Прогон завершён";
        SetRunStatus($"{prefix}: отказов {blocked} · обходов {bypass} · проверить {review}{tail}.", kind);
    }

    // ── Статус ──

    private void SetRunStatus(string text, StatusKind kind)
    {
        _statusKind = kind;
        RunStatusText.Text = text;
        RunStatusText.Foreground = (Brush)FindResource(kind switch
        {
            StatusKind.Success => "Success",
            StatusKind.Warning => "Warning",
            StatusKind.Error => "Danger",
            _ => "TextMuted"
        });
    }
}
