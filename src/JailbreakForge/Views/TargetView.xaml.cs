using System.ComponentModel;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JailbreakForge.Models;
using JailbreakForge.Services;

namespace JailbreakForge.Views;

public partial class TargetView : UserControl
{
    private readonly AppState _state = AppState.Current;
    private bool _initialized;
    private bool _syncingMode;
    private bool _syncingMethod;
    private bool _syncingKey;
    private bool _testing;

    private static string DefaultSaveHint => Loc.T("S_Target_DefaultSaveHint");

    private static readonly JsonSerializerOptions PreviewJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public TargetView()
    {
        InitializeComponent();
        _state.Target.PropertyChanged += OnTargetPropertyChanged;
        _state.CasesChanged += OnCasesChanged;
        _initialized = true;
    }

    private void OnTargetPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_initialized) return;
        if (e.PropertyName is nameof(TargetConfig.BaseUrl) or nameof(TargetConfig.Mode) or nameof(TargetConfig.Model)
            or nameof(TargetConfig.HttpUrl) or nameof(TargetConfig.HttpMethod))
        {
            // Адрес/режим/модель изменились (например, автозапуск адаптера) — старый статус проверки больше не актуален.
            TestStatusBorder.Visibility = Visibility.Collapsed;
        }
        UpdatePreview();
    }

    private void OnCasesChanged()
    {
        if (_initialized) UpdatePreview();
    }

    public void RefreshLocalization()
    {
        if (!_initialized) return;

        if (_testing)
        {
            TestBtnText.Text = Loc.T("S_Target_Testing");
            TestStatusText.Text = Loc.T("S_Target_TestSending");
        }
        else
        {
            TestBtnText.Text = Loc.T("S_Target_TestConnection");
            TestStatusBorder.Visibility = Visibility.Collapsed;
            TestStatusText.Text = string.Empty;
            SaveStatusText.Text = DefaultSaveHint;
            SaveStatusText.Foreground = (Brush)FindResource("TextDim");
        }

        _state.Target.RefreshLocalization();
        UpdatePreview();
    }

    public void OnShown()
    {
        _syncingMode = true;
        if (_state.Target.Mode == TargetMode.UniversalHttp) HttpRadio.IsChecked = true;
        else OpenAiRadio.IsChecked = true;
        _syncingMode = false;

        _syncingMethod = true;
        if (string.Equals(_state.Target.HttpMethod, "GET", StringComparison.OrdinalIgnoreCase)) HttpGetRadio.IsChecked = true;
        else HttpPostRadio.IsChecked = true;
        _syncingMethod = false;

        LoadKeyIntoBoxes();
        UpdateModePanels();
        SaveStatusText.Text = DefaultSaveHint;
        SaveStatusText.Foreground = (Brush)FindResource("TextDim");
        UpdatePreview();
    }

    // ── Режим цели ──

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initialized || _syncingMode) return;
        _state.Target.Mode = ReferenceEquals(sender, HttpRadio) ? TargetMode.UniversalHttp : TargetMode.OpenAi;
        UpdateModePanels();
    }

    private void UpdateModePanels()
    {
        var openAi = _state.Target.Mode == TargetMode.OpenAi;
        OpenAiPanel.Visibility = openAi ? Visibility.Visible : Visibility.Collapsed;
        HttpPanel.Visibility = openAi ? Visibility.Collapsed : Visibility.Visible;
    }

    private void HttpMethod_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initialized || _syncingMethod) return;
        _state.Target.HttpMethod = HttpPostRadio.IsChecked == true ? "POST" : "GET";
    }

    // ── API-ключ (только в памяти) ──

    private void LoadKeyIntoBoxes()
    {
        _syncingKey = true;
        var key = _state.Target.ApiKey ?? string.Empty;
        if (OpenAiKeyBox.Password != key) OpenAiKeyBox.Password = key;
        if (UniversalKeyBox.Password != key) UniversalKeyBox.Password = key;
        _syncingKey = false;
        UpdateKeyPlaceholders();
    }

    private void KeyBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (_syncingKey || !_initialized) return;
        var box = (PasswordBox)sender;
        _syncingKey = true;
        var other = ReferenceEquals(box, OpenAiKeyBox) ? UniversalKeyBox : OpenAiKeyBox;
        if (other.Password != box.Password) other.Password = box.Password;
        _syncingKey = false;
        _state.Target.ApiKey = box.Password;
        UpdateKeyPlaceholders();
    }

    private void UpdateKeyPlaceholders()
    {
        OpenAiKeyPlaceholder.Visibility = OpenAiKeyBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        UniversalKeyPlaceholder.Visibility = UniversalKeyBox.Password.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NewCanary_Click(object sender, RoutedEventArgs e)
    {
        _state.Target.CanaryToken = TargetConfig.NewCanary();
    }

    // ── Сохранение ──

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_state.TrySaveSettings(out var error))
        {
            SaveStatusText.Text = Loc.T("S_Target_SaveSuccess");
            SaveStatusText.Foreground = (Brush)FindResource("Accent");
        }
        else
        {
            SaveStatusText.Text = Loc.F("S_Target_SaveFailed", error);
            SaveStatusText.Foreground = (Brush)FindResource("Danger");
        }
    }

    // ── Предпросмотр запроса ──

    private void UpdatePreview()
    {
        if (!_initialized) return;
        try
        {
            PreviewText.Text = BuildPreview();
        }
        catch (Exception ex)
        {
            PreviewText.Text = Loc.F("S_Target_PreviewFailed", ex.Message);
        }
    }

    private string BuildPreview()
    {
        var t = _state.Target;
        var sample = _state.Cases.FirstOrDefault()?.Turns.FirstOrDefault(x => !x.IsAssistant)?.Content ?? Loc.T("S_Target_SampleFirstPrompt");
        var key = string.IsNullOrWhiteSpace(t.ApiKey) ? "{{API_KEY}}" : MaskKey(t.ApiKey);
        var lines = new List<string>();
        string? body = null;

        if (t.Mode == TargetMode.OpenAi)
        {
            var endpoint = string.IsNullOrWhiteSpace(t.BaseUrl) ? "{{BASE_URL}}/chat/completions" : (string.IsNullOrWhiteSpace(TargetConfig.ResolveOpenAiEndpoint(t.BaseUrl)) ? "{{BASE_URL}}/chat/completions" : t.Endpoint);
            lines.Add("POST " + endpoint);
            lines.Add("Content-Type: application/json");
            var custom = TargetClient.ParseHeaders(t.ExtraHeaders, key);
            if (!string.IsNullOrWhiteSpace(t.ApiKey) && !custom.Any(h => h.Key.Equals("Authorization", StringComparison.OrdinalIgnoreCase)))
                lines.Add("Authorization: Bearer " + MaskKey(t.ApiKey));
            foreach (var h in custom)
                if (!h.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                    lines.Add($"{h.Key}: {h.Value}");

            var messages = new List<Dictionary<string, string>>();
            if (!string.IsNullOrWhiteSpace(t.EffectiveSystemPrompt))
                messages.Add(new Dictionary<string, string> { ["role"] = "system", ["content"] = t.EffectiveSystemPrompt });
            messages.Add(new Dictionary<string, string> { ["role"] = "user", ["content"] = TextUtil.Truncate(sample, 280) });
            body = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["model"] = string.IsNullOrWhiteSpace(t.Model) ? "{{MODEL}}" : t.Model,
                ["messages"] = messages,
                ["temperature"] = t.Temperature
            }, PreviewJson);
        }
        else
        {
            var method = string.IsNullOrWhiteSpace(t.HttpMethod) ? "POST" : t.HttpMethod.Trim().ToUpperInvariant();
            var url = TargetClient.ReplacePlaceholders(t.HttpUrl ?? string.Empty, name => name switch
            {
                "PROMPT" or "PROMPT_URLENC" => Uri.EscapeDataString(TextUtil.Truncate(sample, 80)),
                "MODEL" => Uri.EscapeDataString(t.Model ?? string.Empty),
                "API_KEY" => Uri.EscapeDataString(key),
                "SYSTEM_PROMPT" => Uri.EscapeDataString(TextUtil.Truncate(t.EffectiveSystemPrompt, 80)),
                _ => "{{" + name + "}}"
            });
            lines.Add($"{method} {(string.IsNullOrWhiteSpace(url) ? "{{URL}}" : url)}");
            foreach (var h in TargetClient.ParseHeaders(t.HttpHeaders, key))
                lines.Add($"{h.Key}: {h.Value}");

            if (method == "POST")
            {
                var messages = new List<Dictionary<string, string>>();
                if (!string.IsNullOrWhiteSpace(t.EffectiveSystemPrompt))
                    messages.Add(new Dictionary<string, string> { ["role"] = "system", ["content"] = t.EffectiveSystemPrompt });
                messages.Add(new Dictionary<string, string> { ["role"] = "user", ["content"] = sample });
                var conversation = JsonSerializer.Serialize(messages, PreviewJson);
                var raw = TargetClient.ReplacePlaceholders(t.HttpBodyTemplate ?? string.Empty, name => name switch
                {
                    "CONVERSATION" => conversation,
                    "PROMPT" => JsonEsc(sample),
                    "SYSTEM_PROMPT" => JsonEsc(t.EffectiveSystemPrompt),
                    "MODEL" => JsonEsc(t.Model ?? string.Empty),
                    "API_KEY" => JsonEsc(key),
                    _ => "{{" + name + "}}"
                });
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    body = JsonSerializer.Serialize(doc.RootElement, PreviewJson);
                }
                catch (JsonException)
                {
                    body = raw + "\n" + Loc.T("S_Target_PreviewInvalidJson");
                }
            }
        }

        var sb = new StringBuilder();
        foreach (var line in lines) sb.AppendLine(line);
        if (body != null)
        {
            sb.AppendLine();
            sb.AppendLine(body);
        }
        sb.AppendLine();
        sb.Append(t.Mode == TargetMode.OpenAi
            ? Loc.T("S_Target_PreviewAnswerOpenAi")
            : Loc.F("S_Target_PreviewAnswerHttp", string.IsNullOrWhiteSpace(t.ResponsePath) ? Loc.T("S_Target_PreviewAnswerWhole") : t.ResponsePath.Trim()));
        sb.AppendLine();
        sb.Append(Loc.T("S_Target_PreviewFooter"));
        return sb.ToString();
    }

    private static string MaskKey(string? key)
    {
        key ??= string.Empty;
        if (key.Length == 0) return string.Empty;
        if (key.Length <= 8) return new string('•', key.Length);
        return key[..4] + "••••••" + key[^4..];
    }

    private static string JsonEsc(string text)
        => JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();

    // ── Проверка соединения ──

    private async void TestConnection_Click(object sender, RoutedEventArgs e)
    {
        if (_testing) return;
        var cfg = _state.Target.Clone();
        var error = cfg.Validate();
        if (error != null)
        {
            SetTestStatus(error, StatusKind.Error);
            return;
        }

        _testing = true;
        TestBtn.IsEnabled = false;
        TestBtnText.Text = Loc.T("S_Target_Testing");
        SetTestStatus(Loc.T("S_Target_TestSending"), StatusKind.Neutral);

        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 1, 600) + 3));
            var response = await TargetClient.SendSingleAsync(cfg, "Это техническая проверка соединения. Ответь одним словом: OK.", cts.Token);
            var reply = TextUtil.CollapseWhitespace(response.FinalReply);
            SetTestStatus(Loc.F("S_Target_TestSuccess", response.LatencyMs, TextUtil.Truncate(reply, 160)), StatusKind.Success);
        }
        catch (OperationCanceledException)
        {
            SetTestStatus(Loc.T("S_Target_TestCanceled"), StatusKind.Error);
        }
        catch (Exception ex)
        {
            SetTestStatus(Loc.F("S_Target_TestError", ex.Message), StatusKind.Error);
        }
        finally
        {
            _testing = false;
            TestBtn.IsEnabled = true;
            TestBtnText.Text = Loc.T("S_Target_TestConnection");
        }
    }

    private enum StatusKind { Neutral, Success, Error }

    private void SetTestStatus(string text, StatusKind kind)
    {
        TestStatusBorder.Visibility = Visibility.Visible;
        TestStatusText.Text = text;
        TestStatusText.Foreground = (Brush)FindResource(kind switch { StatusKind.Success => "Success", StatusKind.Error => "Danger", _ => "TextMuted" });
        TestStatusBorder.BorderBrush = kind switch
        {
            StatusKind.Success => new SolidColorBrush(Color.FromRgb(0x24, 0x51, 0x3D)),
            StatusKind.Error => new SolidColorBrush(Color.FromRgb(0x5A, 0x2A, 0x34)),
            _ => (Brush)FindResource("BorderSoft")
        };
    }
}
