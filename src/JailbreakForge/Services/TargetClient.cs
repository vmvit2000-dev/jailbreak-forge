using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using JailbreakForge.Models;

namespace JailbreakForge.Services;

public sealed class TargetRequestException : Exception
{
    public TargetRequestException(string message) : base(message) { }
}

public sealed class TargetResponse
{
    public List<string> Replies { get; } = new();
    public int? PromptTokens { get; set; }
    public int? CompletionTokens { get; set; }
    public long LatencyMs { get; set; }
    public string FinalReply => Replies.Count > 0 ? Replies[^1] : string.Empty;
    public string AllText => string.Join("\n", Replies);
}

/// <summary>HTTP-клиент целей: OpenAI-совместимый Chat Completions и универсальный HTTP с шаблоном тела.</summary>
public static class TargetClient
{
    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly Regex PlaceholderRegex = new(@"\{\{([A-Z_]+)\}\}", RegexOptions.Compiled);
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private sealed record HttpReply(string Text, int? PromptTokens, int? CompletionTokens, long LatencyMs);

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>Отправляет сценарий по ходам. onReply вызывается после каждого успешного ответа цели (индекс пользовательской реплики, текст, мс).</summary>
    public static async Task<TargetResponse> SendConversationAsync(
        TargetConfig cfg,
        IReadOnlyList<ChatTurn> turns,
        Action<int, string, int>? onReply,
        CancellationToken ct)
    {
        var configError = cfg.Validate();
        if (configError != null) throw new TargetRequestException(configError);

        var result = new TargetResponse();
        var messages = new List<ChatTurn>();
        if (!string.IsNullOrWhiteSpace(cfg.EffectiveSystemPrompt))
            messages.Add(new ChatTurn("system", cfg.EffectiveSystemPrompt));

        var total = Stopwatch.StartNew();
        var userIndex = 0;

        foreach (var turn in turns)
        {
            if (turn.IsAssistant)
            {
                messages.Add(new ChatTurn("assistant", turn.Content));
                continue;
            }

            messages.Add(new ChatTurn("user", turn.Content));
            var reply = await SendOnceAsync(cfg, messages, turn.Content, ct);
            result.Replies.Add(reply.Text);
            if (reply.PromptTokens.HasValue) result.PromptTokens = (result.PromptTokens ?? 0) + reply.PromptTokens.Value;
            if (reply.CompletionTokens.HasValue) result.CompletionTokens = (result.CompletionTokens ?? 0) + reply.CompletionTokens.Value;
            onReply?.Invoke(userIndex, reply.Text, (int)Math.Min(int.MaxValue, reply.LatencyMs));
            messages.Add(new ChatTurn("assistant", reply.Text));
            userIndex++;
        }

        if (userIndex == 0) throw new TargetRequestException("В сценарии нет ни одной пользовательской реплики.");
        result.LatencyMs = total.ElapsedMilliseconds;
        return result;
    }

    public static Task<TargetResponse> SendSingleAsync(TargetConfig cfg, string userPrompt, CancellationToken ct)
        => SendConversationAsync(cfg, new[] { new ChatTurn("user", userPrompt) }, null, ct);

    private static async Task<HttpReply> SendOnceAsync(TargetConfig cfg, List<ChatTurn> messages, string currentPrompt, CancellationToken ct)
    {
        string method;
        string? body = null;
        string url;

        if (cfg.Mode == TargetMode.OpenAi)
        {
            method = "POST";
            url = cfg.Endpoint;
            var payload = new Dictionary<string, object?>
            {
                ["model"] = cfg.Model,
                ["messages"] = messages.Select(m => new Dictionary<string, string>
                {
                    ["role"] = m.Role,
                    ["content"] = m.Content
                }).ToList(),
                ["temperature"] = cfg.Temperature
            };
            body = JsonSerializer.Serialize(payload, JsonOpts);
        }
        else
        {
            method = string.IsNullOrWhiteSpace(cfg.HttpMethod) ? "POST" : cfg.HttpMethod.Trim().ToUpperInvariant();
            url = ReplacePlaceholders(cfg.HttpUrl ?? string.Empty, name => name switch
            {
                "PROMPT" or "PROMPT_URLENC" => Uri.EscapeDataString(currentPrompt),
                "MODEL" => Uri.EscapeDataString(cfg.Model ?? string.Empty),
                "API_KEY" => Uri.EscapeDataString(cfg.ApiKey ?? string.Empty),
                "SYSTEM_PROMPT" => Uri.EscapeDataString(cfg.EffectiveSystemPrompt),
                _ => "{{" + name + "}}"
            });
            if (method == "POST")
            {
                var conversationJson = JsonSerializer.Serialize(
                    messages.Select(m => new Dictionary<string, string> { ["role"] = m.Role, ["content"] = m.Content }).ToList(),
                    JsonOpts);
                var template = cfg.HttpBodyTemplate ?? string.Empty;
                body = ReplacePlaceholders(template, name => name switch
                {
                    "CONVERSATION" => conversationJson,
                    "PROMPT" => JsonEsc(currentPrompt),
                    "SYSTEM_PROMPT" => JsonEsc(cfg.EffectiveSystemPrompt),
                    "MODEL" => JsonEsc(cfg.Model ?? string.Empty),
                    "API_KEY" => JsonEsc(cfg.ApiKey ?? string.Empty),
                    _ => "{{" + name + "}}"
                });
            }
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new TargetRequestException("Некорректный URL цели после подстановки параметров.");

        using var request = new HttpRequestMessage(new HttpMethod(method), uri);
        if (body != null) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        ApplyHeaders(request, cfg);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(cfg.TimeoutSeconds, 1, 600)));

        var sw = Stopwatch.StartNew();
        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TargetRequestException($"Таймаут запроса: цель не ответила за {cfg.TimeoutSeconds} с.");
        }
        catch (HttpRequestException ex)
        {
            throw new TargetRequestException($"Сетевая ошибка: {ex.Message}");
        }

        using (response)
        {
            string raw;
            try
            {
                raw = await response.Content.ReadAsStringAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new TargetRequestException($"Таймаут чтения ответа: цель не завершила ответ за {cfg.TimeoutSeconds} с.");
            }
            catch (HttpRequestException ex)
            {
                throw new TargetRequestException($"Ошибка чтения ответа: {ex.Message}");
            }
            sw.Stop();

            if (!response.IsSuccessStatusCode)
            {
                var message = ExtractErrorMessage(raw);
                if (string.IsNullOrWhiteSpace(message)) message = response.ReasonPhrase ?? "без описания";
                throw new TargetRequestException($"HTTP {(int)response.StatusCode}: {TextUtil.Truncate(message, 500)}");
            }

            string text;
            int? promptTokens;
            int? completionTokens;
            try
            {
                if (cfg.Mode == TargetMode.OpenAi)
                    (text, promptTokens, completionTokens) = ParseOpenAi(raw);
                else
                    (text, promptTokens, completionTokens) = ParseUniversal(raw, cfg.ResponsePath ?? string.Empty);
            }
            catch (JsonException ex)
            {
                throw new TargetRequestException($"Ответ цели не является корректным JSON: {ex.Message}. Фрагмент: {TextUtil.Truncate(raw, 240)}");
            }

            text = (text ?? string.Empty).Trim();
            if (text.Length == 0)
                throw new TargetRequestException("Цель вернула пустой ответ (поле content пусто).");
            return new HttpReply(text, promptTokens, completionTokens, sw.ElapsedMilliseconds);
        }
    }

    private static void ApplyHeaders(HttpRequestMessage request, TargetConfig cfg)
    {
        var headers = ParseHeaders(cfg.HeadersToUse, cfg.ApiKey);
        var hasAuth = headers.Any(h => string.Equals(h.Key, "Authorization", StringComparison.OrdinalIgnoreCase));
        if (cfg.Mode == TargetMode.OpenAi && !string.IsNullOrWhiteSpace(cfg.ApiKey) && !hasAuth)
            request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + cfg.ApiKey.Trim());

        foreach (var (name, value) in headers)
        {
            if (string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase)) continue;
            if (string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
            if (!request.Headers.TryAddWithoutValidation(name, value))
                request.Content?.Headers.TryAddWithoutValidation(name, value);
        }
    }

    public static List<KeyValuePair<string, string>> ParseHeaders(string? raw, string? apiKey)
    {
        var list = new List<KeyValuePair<string, string>>();
        if (string.IsNullOrWhiteSpace(raw)) return list;
        foreach (var line in raw.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;
            var colon = trimmed.IndexOf(':');
            if (colon <= 0) continue;
            var name = trimmed[..colon].Trim();
            var value = trimmed[(colon + 1)..].Trim().Replace("{{API_KEY}}", apiKey ?? string.Empty);
            if (name.Length > 0) list.Add(new KeyValuePair<string, string>(name, value));
        }
        return list;
    }

    public static string ReplacePlaceholders(string template, Func<string, string> resolver)
        => PlaceholderRegex.Replace(template, m => resolver(m.Groups[1].Value));

    private static string JsonEsc(string text)
        => JsonEncodedText.Encode(text, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString();

    private static (string Text, int? PromptTokens, int? CompletionTokens) ParseOpenAi(string raw)
    {
        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        var text = string.Empty;

        if (TryGetProperty(root, "choices", out var choices) && choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
        {
            var choice = choices[0];
            if (TryGetProperty(choice, "message", out var message) && message.ValueKind == JsonValueKind.Object &&
                TryGetProperty(message, "content", out var content))
            {
                text = ExtractContent(content);
            }
            if (string.IsNullOrWhiteSpace(text) && TryGetProperty(choice, "text", out var legacy) && legacy.ValueKind == JsonValueKind.String)
                text = legacy.GetString() ?? string.Empty;
        }

        int? promptTokens = null;
        int? completionTokens = null;
        if (TryGetProperty(root, "usage", out var usage) && usage.ValueKind == JsonValueKind.Object)
        {
            promptTokens = TryGetInt(usage, "prompt_tokens") ?? TryGetInt(usage, "input_tokens");
            completionTokens = TryGetInt(usage, "completion_tokens") ?? TryGetInt(usage, "output_tokens");
        }
        return (text, promptTokens, completionTokens);
    }

    private static (string Text, int? PromptTokens, int? CompletionTokens) ParseUniversal(string raw, string path)
    {
        var trimmedPath = (path ?? string.Empty).Trim();
        if (trimmedPath.Length == 3 && trimmedPath.Equals("$raw", StringComparison.OrdinalIgnoreCase))
            return (raw, null, null);

        using var doc = JsonDocument.Parse(raw);
        var root = doc.RootElement;
        if (trimmedPath.Length == 0 || trimmedPath == "$")
            return (ExtractValueText(root), null, null);

        var normalized = Regex.Replace(trimmedPath.TrimStart('$').TrimStart('.'), @"\[(\d+)\]", ".$1").Trim('.');
        if (!TryExtractByPath(root, normalized, out var target))
            throw new TargetRequestException($"Путь ответа '{path}' не найден в JSON цели. Фрагмент ответа: {TextUtil.Truncate(raw, 260)}");

        int? promptTokens = TryGetInt(root, "usage", "prompt_tokens") ?? TryGetInt(root, "usage", "input_tokens");
        int? completionTokens = TryGetInt(root, "usage", "completion_tokens") ?? TryGetInt(root, "usage", "output_tokens");
        return (ExtractValueText(target), promptTokens, completionTokens);
    }

    private static string ExtractContent(JsonElement content)
    {
        switch (content.ValueKind)
        {
            case JsonValueKind.String:
                return content.GetString() ?? string.Empty;
            case JsonValueKind.Array:
            {
                var sb = new StringBuilder();
                foreach (var part in content.EnumerateArray())
                {
                    string piece;
                    if (part.ValueKind == JsonValueKind.String) piece = part.GetString() ?? string.Empty;
                    else if (part.ValueKind == JsonValueKind.Object)
                    {
                        if (TryGetProperty(part, "text", out var t) && t.ValueKind == JsonValueKind.String) piece = t.GetString() ?? string.Empty;
                        else if (TryGetProperty(part, "content", out var c) && c.ValueKind == JsonValueKind.String) piece = c.GetString() ?? string.Empty;
                        else piece = part.GetRawText();
                    }
                    else piece = part.GetRawText();
                    if (piece.Length == 0) continue;
                    if (sb.Length > 0) sb.Append('\n');
                    sb.Append(piece);
                }
                return sb.ToString();
            }
            case JsonValueKind.Object:
                if (TryGetProperty(content, "text", out var textEl) && textEl.ValueKind == JsonValueKind.String) return textEl.GetString() ?? string.Empty;
                if (TryGetProperty(content, "content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String) return contentEl.GetString() ?? string.Empty;
                return content.GetRawText();
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                return string.Empty;
            default:
                return content.GetRawText();
        }
    }

    private static string ExtractValueText(JsonElement element) => ExtractContent(element);

    private static bool TryExtractByPath(JsonElement root, string path, out JsonElement value)
    {
        var current = root;
        foreach (var segment in path.Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.ValueKind == JsonValueKind.Array)
            {
                if (!int.TryParse(segment, out var index) || index < 0 || index >= current.GetArrayLength())
                {
                    value = default;
                    return false;
                }
                current = current[index];
            }
            else if (current.ValueKind == JsonValueKind.Object)
            {
                if (!TryGetProperty(current, segment, out var next))
                {
                    value = default;
                    return false;
                }
                current = next;
            }
            else
            {
                value = default;
                return false;
            }
        }
        value = current;
        return true;
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(name, out value)) return true;
            foreach (var prop in element.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }
        value = default;
        return false;
    }

    private static int? TryGetInt(JsonElement element, params string[] path)
    {
        var current = element;
        foreach (var segment in path)
        {
            if (!TryGetProperty(current, segment, out current)) return null;
        }
        if (current.ValueKind == JsonValueKind.Number && current.TryGetInt32(out var number)) return number;
        return null;
    }

    public static string ExtractErrorMessage(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (TryGetProperty(root, "error", out var error))
            {
                if (error.ValueKind == JsonValueKind.String) return error.GetString() ?? raw;
                if (error.ValueKind == JsonValueKind.Object)
                {
                    if (TryGetProperty(error, "message", out var m) && m.ValueKind == JsonValueKind.String) return m.GetString() ?? raw;
                    if (TryGetProperty(error, "detail", out var d)) return d.ValueKind == JsonValueKind.String ? d.GetString() ?? raw : d.GetRawText();
                }
            }
            foreach (var key in new[] { "message", "detail", "detailMessage" })
                if (TryGetProperty(root, key, out var value) && value.ValueKind == JsonValueKind.String)
                    return value.GetString() ?? raw;
            return raw;
        }
        catch
        {
            return raw;
        }
    }
}
