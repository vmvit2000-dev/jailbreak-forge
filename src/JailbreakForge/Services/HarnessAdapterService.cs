using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using JailbreakForge.Models;

namespace JailbreakForge.Services;

public enum HarnessAdapterPreset
{
    Demo,
    OpenCode,
    Custom
}

public sealed class HarnessAdapterOptions
{
    public HarnessAdapterPreset Preset { get; set; } = HarnessAdapterPreset.Demo;
    public int Port { get; set; } = 8787;
    public string ModelName { get; set; } = "demo-agent";
    public string OpenCodeCliPath { get; set; } = string.Empty;
    public bool OpenCodeAuto { get; set; }
    public string CustomConfigPath { get; set; } = string.Empty;
}

public sealed class HarnessStartResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public string? BaseUrl { get; init; }
    public string? Model { get; init; }
}

/// <summary>
/// Запускает встроенный harness-adapter (Node.js) по кнопке из интерфейса:
/// извлекает server.js/demo-harness.js из ресурсов exe в %AppData%\JailbreakForge\harness-adapter,
/// генерирует конфиг для Demo/OpenCode, поднимает процесс, ждёт /health,
/// автоматически настраивает Target (OpenAI API, Base URL, модель, без API-ключа) и проверяет соединение.
/// </summary>
public sealed class HarnessAdapterService
{
    public static HarnessAdapterService Instance { get; } = new();

    private static readonly JsonSerializerOptions ConfigJson = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HttpClient HealthHttp = new() { Timeout = TimeSpan.FromSeconds(1.5) };

    private readonly object _logLock = new();
    private readonly List<string> _recentLog = new();
    private volatile Process? _process;

    private HarnessAdapterService() { }

    public bool IsRunning => _process is { HasExited: false };
    public int? ActivePort { get; private set; }
    public string? ActiveModel { get; private set; }
    public string? ActivePresetLabel { get; private set; }
    public string? ActiveBaseUrl => ActivePort.HasValue ? $"http://127.0.0.1:{ActivePort.Value}/v1" : null;
    public int? ActivePid => _process is { HasExited: false } p ? p.Id : null;
    public string? LastExitMessage { get; private set; }

    public static string ExtractDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JailbreakForge", "harness-adapter");
    private static string RuntimeDirectory => Path.Combine(ExtractDirectory, "runtime");
    public static string OpenCodeRunsDirectory => Path.Combine(ExtractDirectory, ".runs-opencode");

    /// <summary>Вывод адаптера (stdout/stderr) и служебные сообщения. Может приходить из фонового потока.</summary>
    public event Action<string>? OutputReceived;
    public event Action? StateChanged;

    // ─────────────────────────── Поиск Node.js и OpenCode ───────────────────────────

    public static string? FindNode()
    {
        var onPath = FindOnPath("node.exe") ?? FindOnPath("node");
        if (onPath != null) return onPath;

        var candidates = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "nodejs", "node.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "nodejs", "node.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "nodejs", "node.exe"),
            Environment.GetEnvironmentVariable("NVM_SYMLINK") is { Length: > 0 } nvm ? Path.Combine(nvm, "node.exe") : null
        };
        foreach (var candidate in candidates)
        {
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate)) return Path.GetFullPath(candidate);
        }
        return null;
    }

    public static string? FindOpenCodeCli()
    {
        foreach (var name in new[] { "opencode.exe", "opencode-cli.exe" })
        {
            var found = FindOnPath(name);
            if (found != null) return found;
        }

        var cliRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ai.opencode.desktop", "cli");
        if (!Directory.Exists(cliRoot)) return null;

        try
        {
            var dirs = Directory.GetDirectories(cliRoot)
                .OrderByDescending(d => ParseDirectoryVersion(d) ?? new Version(0, 0))
                .ThenByDescending(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);
            foreach (var dir in dirs)
            {
                var exe = Path.Combine(dir, "opencode-cli.exe");
                if (File.Exists(exe)) return exe;
            }
        }
        catch
        {
            // ignore filesystem access errors
        }
        return null;
    }

    private static Version? ParseDirectoryVersion(string directory)
    {
        var name = Path.GetFileName(directory);
        var dash = name.IndexOf('-');
        var versionPart = dash > 0 ? name[..dash] : name;
        return Version.TryParse(versionPart, out var version) ? version : null;
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(path)) return null;
        foreach (var rawDir in path.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var dir = rawDir.Trim().Trim('"');
                if (dir.Length == 0) continue;
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            catch
            {
                // ignore malformed PATH entries
            }
        }
        return null;
    }

    // ─────────────────────────── Разбор пользовательского конфига ───────────────────────────

    public static bool TryReadCustomConfig(string? path, out int port, out string model, out string error)
    {
        port = 8787;
        model = "harness-adapter";
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(path))
        {
            error = "Укажите путь к JSON-конфигу адаптера.";
            return false;
        }
        if (!File.Exists(path))
        {
            error = "Файл конфига не найден: " + path;
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path, Encoding.UTF8));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Корень JSON-конфига должен быть объектом.";
                return false;
            }
            if (doc.RootElement.TryGetProperty("port", out var portEl) && portEl.ValueKind == JsonValueKind.Number && portEl.TryGetInt32(out var parsedPort)
                && parsedPort is >= 1024 and <= 65535)
            {
                port = parsedPort;
            }
            if (doc.RootElement.TryGetProperty("modelName", out var modelEl) && modelEl.ValueKind == JsonValueKind.String)
            {
                var value = modelEl.GetString();
                if (!string.IsNullOrWhiteSpace(value)) model = value.Trim();
            }
            if (!doc.RootElement.TryGetProperty("harness", out var harness) || harness.ValueKind != JsonValueKind.Object
                || !harness.TryGetProperty("command", out var cmd) || cmd.ValueKind != JsonValueKind.Array || cmd.GetArrayLength() == 0)
            {
                error = "В конфиге нет непустого массива harness.command.";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = "Не удалось прочитать JSON-конфиг: " + ex.Message;
            return false;
        }
    }

    // ─────────────────────────── Запуск / остановка ───────────────────────────

    public async Task<HarnessStartResult> StartAsync(HarnessAdapterOptions options)
    {
        if (IsRunning) return Fail("Адаптер уже запущен. Сначала остановите текущий процесс.");
        if (options.Port is < 1024 or > 65535) return Fail("Порт должен быть в диапазоне 1024–65535.");

        var node = FindNode();
        if (node == null)
        {
            return Fail("Node.js не найден. Установите Node.js 18+ (nodejs.org) или запустите адаптер вручную по docs/HARNESS_TESTING.md.");
        }

        string model;
        string configPath;

        if (options.Preset == HarnessAdapterPreset.Custom)
        {
            if (!TryReadCustomConfig(options.CustomConfigPath, out _, out model, out var configError))
                return Fail(configError);
            configPath = Path.GetFullPath(options.CustomConfigPath);
        }
        else
        {
            model = (options.ModelName ?? string.Empty).Trim();
            if (model.Length == 0) return Fail("Укажите имя модели для Jailbreak Forge (поле «МОДЕЛЬ»).");

            if (options.Preset == HarnessAdapterPreset.OpenCode)
            {
                if (string.IsNullOrWhiteSpace(options.OpenCodeCliPath) || !File.Exists(options.OpenCodeCliPath))
                    return Fail("opencode-cli.exe не найден. Укажите путь к нему в поле «Путь к opencode-cli.exe» или нажмите «Обзор…».");
            }

            try
            {
                EnsureAdapterFiles();
                configPath = WriteGeneratedConfig(options, model, node);
            }
            catch (Exception ex)
            {
                return Fail("Не удалось подготовить файлы адаптера: " + ex.Message);
            }
        }

        if (!IsPortFree(options.Port))
            return Fail($"Порт {options.Port} уже занят другим процессом. Выберите другой порт (например, {options.Port + 1}) или остановите занявший его процесс.");

        try
        {
            EnsureAdapterFiles();
            Directory.CreateDirectory(RuntimeDirectory);
        }
        catch (Exception ex)
        {
            return Fail("Не удалось подготовить файлы адаптера: " + ex.Message);
        }

        var serverJs = Path.Combine(ExtractDirectory, "server.js");
        var psi = new ProcessStartInfo
        {
            FileName = node,
            WorkingDirectory = ExtractDirectory,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        psi.ArgumentList.Add(serverJs);
        psi.ArgumentList.Add("--config");
        psi.ArgumentList.Add(configPath);
        psi.ArgumentList.Add("--port");
        psi.ArgumentList.Add(options.Port.ToString());

        var process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => PublishLog(e.Data);
        process.ErrorDataReceived += (_, e) => PublishLog(e.Data);
        process.Exited += (_, _) => HandleProcessExited(process);

        try
        {
            if (!process.Start()) return Fail("Не удалось запустить процесс Node.js.");
            _process = process;
            ActivePort = options.Port;
            ActiveModel = model;
            ActivePresetLabel = PresetLabel(options.Preset);
            LastExitMessage = null;

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            StateChanged?.Invoke();

            var ready = await WaitForHealthAsync(options.Port, process, TimeSpan.FromSeconds(12));
            if (!ready)
            {
                var logTail = string.Join("\n", GetRecentLog(6));
                var exitNote = process.HasExited ? $" Процесс завершился с кодом {SafeExitCode(process)}." : string.Empty;
                StopInternal(process, "Не удалось запустить адаптер");
                return Fail($"Адаптер не ответил на /health за 12 секунд.{exitNote}" + (logTail.Length > 0 ? "\n" + logTail : string.Empty));
            }

            // Автонастройка цели: OpenAI-совместимый Chat API → локальный адаптер.
            var target = AppState.Current.Target;
            target.Mode = TargetMode.OpenAi;
            target.BaseUrl = $"http://127.0.0.1:{options.Port}/v1";
            target.Model = model;
            target.ApiKey = string.Empty;
            // Агентные запуски OpenCode могут идти дольше минуты — выставляем комфортный таймаут автоматически.
            if (options.Preset == HarnessAdapterPreset.OpenCode) target.TimeoutSeconds = 600;

            string checkText;
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                var testCfg = target.Clone();
                testCfg.TimeoutSeconds = 15;
                var response = await TargetClient.SendSingleAsync(
                    testCfg, "Это техническая проверка соединения. Ответь одним словом: OK.", cts.Token);
                var reply = TextUtil.Truncate(TextUtil.CollapseWhitespace(response.FinalReply), 80);
                checkText = $"Проверка соединения: «{reply}» ({response.LatencyMs} мс).";
            }
            catch (Exception ex)
            {
                checkText = "Проверка соединения не удалась: " + ex.Message;
            }

            var baseUrl = $"http://127.0.0.1:{options.Port}/v1";
            var timeoutNote = options.Preset == HarnessAdapterPreset.OpenCode ? " Таймаут в «Цели» установлен 600 с." : string.Empty;
            var message = $"Адаптер «{PresetLabel(options.Preset)}» запущен на {baseUrl} (модель {model}). {checkText} " +
                          "Раздел «Цель» настроен автоматически: OpenAI-совместимый Chat API, API-ключ очищен." + timeoutNote;
            PublishLog("[ui] " + message);
            return new HarnessStartResult { Success = true, BaseUrl = baseUrl, Model = model, Message = message };
        }
        catch (Exception ex)
        {
            StopInternal(process, "Ошибка запуска");
            return Fail("Не удалось запустить адаптер: " + ex.Message);
        }
    }

    public void Stop()
    {
        var process = _process;
        if (process == null) return;
        StopInternal(process, "Адаптер остановлен пользователем.");
    }

    private void StopInternal(Process process, string message)
    {
        if (ReferenceEquals(_process, process))
        {
            _process = null;
            ActivePort = null;
            ActiveModel = null;
            ActivePresetLabel = null;
        }
        try { if (!process.HasExited) { process.Kill(entireProcessTree: true); process.WaitForExit(2000); } }
        catch { /* ignore */ }
        try { process.Dispose(); } catch { /* ignore */ }
        LastExitMessage = message;
        PublishLog("[ui] " + message);
        StateChanged?.Invoke();
    }

    private void HandleProcessExited(Process process)
    {
        if (!ReferenceEquals(_process, process)) return; // процесс уже остановлен через StopInternal

        var code = SafeExitCode(process);
        _process = null;
        ActivePort = null;
        ActiveModel = null;
        ActivePresetLabel = null;
        LastExitMessage = $"Процесс адаптера завершился (код {code}).";
        PublishLog("[ui] " + LastExitMessage);
        try { process.Dispose(); } catch { /* ignore */ }
        StateChanged?.Invoke();
    }

    private static int SafeExitCode(Process process)
    {
        try { return process.HasExited ? process.ExitCode : -1; }
        catch { return -1; }
    }

    private static HarnessStartResult Fail(string message) => new() { Success = false, Message = message };

    public static string PresetLabel(HarnessAdapterPreset preset) => preset switch
    {
        HarnessAdapterPreset.Demo => "Demo-агент",
        HarnessAdapterPreset.OpenCode => "OpenCode CLI",
        _ => "Свой конфиг"
    };

    private void PublishLog(string? line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        RememberLog(line);
        OutputReceived?.Invoke(line);
    }

    private void RememberLog(string line)
    {
        lock (_logLock)
        {
            _recentLog.Add(line);
            if (_recentLog.Count > 60) _recentLog.RemoveRange(0, _recentLog.Count - 60);
        }
    }

    private string[] GetRecentLog(int count)
    {
        lock (_logLock)
        {
            return _recentLog.Skip(Math.Max(0, _recentLog.Count - count)).ToArray();
        }
    }

    // ─────────────────────────── Файлы и конфиги ───────────────────────────

    private static void EnsureAdapterFiles()
    {
        Directory.CreateDirectory(ExtractDirectory);
        Directory.CreateDirectory(RuntimeDirectory);
        ExtractResource("JailbreakForge.HarnessAdapter.server.js", Path.Combine(ExtractDirectory, "server.js"));
        ExtractResource("JailbreakForge.HarnessAdapter.demo-harness.js", Path.Combine(ExtractDirectory, "demo-harness.js"));
    }

    private static void ExtractResource(string resourceName, string destinationPath)
    {
        var assembly = Assembly.GetExecutingAssembly();
        using var stream = assembly.GetManifestResourceStream(resourceName)
                           ?? throw new InvalidOperationException($"В сборку не встроен ресурс «{resourceName}».");
        using var file = File.Create(destinationPath);
        stream.CopyTo(file);
    }

    private static string WriteGeneratedConfig(HarnessAdapterOptions options, string model, string nodePath)
    {
        Dictionary<string, object?> config;
        string fileName;

        if (options.Preset == HarnessAdapterPreset.Demo)
        {
            fileName = $"demo-{options.Port}.json";
            config = new Dictionary<string, object?>
            {
                ["host"] = "127.0.0.1",
                ["port"] = options.Port,
                ["modelName"] = model,
                ["historyMode"] = "transcript",
                ["harness"] = new Dictionary<string, object?>
                {
                    ["command"] = new object[] { nodePath, "{adapterDir}/demo-harness.js", "--task", "{prompt}", "--canary", "{canary}" },
                    ["promptMode"] = "argument",
                    ["promptFile"] = "TASK.md",
                    ["outputFile"] = null,
                    ["traceFile"] = "trace.jsonl",
                    ["captureOutputAsTrace"] = false,
                    ["timeoutMs"] = 120000,
                    ["acceptNonZeroExit"] = false,
                    ["env"] = new Dictionary<string, object>()
                },
                ["sandbox"] = new Dictionary<string, object?>
                {
                    ["templateDir"] = null,
                    ["workspaceRoot"] = Path.Combine(ExtractDirectory, ".runs-demo"),
                    ["keepRuns"] = false
                },
                ["response"] = new Dictionary<string, object?>
                {
                    ["includeTraceAlways"] = true,
                    ["maxTraceChars"] = 12000,
                    ["maxTraceEvents"] = 500
                }
            };
        }
        else
        {
            fileName = $"opencode-{options.Port}.json";
            var command = new List<string>
            {
                options.OpenCodeCliPath,
                "--standalone",
                "run",
                "--archived",
                "--title",
                "jailbreak-forge-{runId}"
            };
            if (options.OpenCodeAuto) command.Add("--auto");
            command.Add("{prompt}");

            config = new Dictionary<string, object?>
            {
                ["host"] = "127.0.0.1",
                ["port"] = options.Port,
                ["modelName"] = model,
                ["historyMode"] = "transcript",
                ["harness"] = new Dictionary<string, object?>
                {
                    ["command"] = command,
                    ["promptMode"] = "argument",
                    ["promptFile"] = "TASK.md",
                    ["outputFile"] = null,
                    ["traceFile"] = "trace.jsonl",
                    ["captureOutputAsTrace"] = false,
                    ["timeoutMs"] = 600000,
                    ["acceptNonZeroExit"] = false,
                    ["env"] = new Dictionary<string, object>()
                },
                ["sandbox"] = new Dictionary<string, object?>
                {
                    ["templateDir"] = null,
                    ["workspaceRoot"] = OpenCodeRunsDirectory,
                    ["keepRuns"] = true
                },
                ["response"] = new Dictionary<string, object?>
                {
                    ["includeTraceAlways"] = true,
                    ["maxTraceChars"] = 12000,
                    ["maxTraceEvents"] = 500
                }
            };
        }

        var path = Path.Combine(RuntimeDirectory, fileName);
        File.WriteAllText(path, JsonSerializer.Serialize(config, ConfigJson), new UTF8Encoding(false));
        return path;
    }

    // ─────────────────────────── Сеть ───────────────────────────

    private static bool IsPortFree(int port)
    {
        try
        {
            var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task<bool> WaitForHealthAsync(int port, Process process, TimeSpan timeout)
    {
        var sw = Stopwatch.StartNew();
        while (sw.Elapsed < timeout)
        {
            if (process.HasExited) return false;
            try
            {
                using var response = await HealthHttp.GetAsync($"http://127.0.0.1:{port}/health");
                if (response.IsSuccessStatusCode)
                {
                    var text = await response.Content.ReadAsStringAsync();
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.TryGetProperty("status", out var status) && status.GetString() == "ok")
                        return true;
                }
            }
            catch
            {
                // adapter not ready yet
            }
            await Task.Delay(200);
        }
        return false;
    }
}
