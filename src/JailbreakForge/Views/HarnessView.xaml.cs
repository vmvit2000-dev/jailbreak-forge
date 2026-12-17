using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using JailbreakForge.Services;
using Microsoft.Win32;

namespace JailbreakForge.Views;

public partial class HarnessView : UserControl
{
    private readonly AppState _state = AppState.Current;
    private readonly HarnessAdapterService _service = HarnessAdapterService.Instance;

    private bool _initialized;
    private bool _syncing;
    private bool _busy;
    private bool _wasRunning;
    private bool _shownOnce;

    private HarnessAdapterPreset _currentPreset = HarnessAdapterPreset.Demo;

    private int _demoPort = 8787;
    private string _demoModel = "demo-agent";

    private int _openCodePort = 8788;
    private string _openCodeModel = "opencode-harness";
    private string _openCodePath = string.Empty;
    private bool _openCodeAuto;

    private string _customConfigPath = string.Empty;
    private int _customPort = 8787;
    private string _customModel = "harness-adapter";

    private bool _logHasContent;

    private string _statusTitleKey = "S_Harness_StatusIdleTitle";
    private string _statusDetailKey = "S_Harness_StatusIdleDetail";
    private object[] _statusDetailArgs = Array.Empty<object>();
    private string? _statusDetailRaw;
    private StatusKind _statusKind = StatusKind.Neutral;

    private string? _endpointBaseUrl;
    private string? _endpointModel;

    public event Action? GoToGeneratorRequested;
    public event Action? GoToTargetRequested;

    private enum StatusKind { Neutral, Success, Warning, Error }

    public HarnessView()
    {
        InitializeComponent();
        ApplyLayout();
        _initialized = true;
        _service.OutputReceived += OnAdapterOutput;
        _service.StateChanged += OnAdapterStateChanged;
    }

    public void RefreshLocalization()
    {
        if (!_initialized) return;
        ApplyStatus();
        UpdateOpenCodeHint();
        if (_currentPreset == HarnessAdapterPreset.Custom)
        {
            if (string.IsNullOrWhiteSpace(_customConfigPath))
                SetCustomHint(Loc.T("S_Harness_CustomHintEmpty"), error: false);
            else
                ParseCustomConfig(_customConfigPath, updateFields: false);
        }
        if (!_logHasContent && !string.IsNullOrEmpty(LogBox.Text))
            LogBox.Text = Loc.T("S_Harness_LogPlaceholder");
        StartAdapterText.Text = _busy ? Loc.T("S_Harness_Starting") : Loc.T("S_Harness_Start");
        if (!string.IsNullOrEmpty(_endpointBaseUrl) && !string.IsNullOrEmpty(_endpointModel))
            StatusEndpoint.Text = Loc.F("S_Harness_EndpointLine", _endpointBaseUrl, _endpointModel);
        SyncState();
    }

    // ── Подвижные блоки (GridSplitter) ──

    private void ApplyLayout()
    {
        var width = Math.Clamp(_state.Layout.HarnessLeftWidth, 380, 620);
        HarnessLeftColumn.Width = new GridLength(width);
        HarnessBody.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
    }

    private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        var width = Math.Clamp(HarnessLeftColumn.ActualWidth, 380, 620);
        HarnessLeftColumn.Width = new GridLength(width);
        HarnessBody.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        _state.Layout.HarnessLeftWidth = width;
    }

    public void OnShown()
    {
        if (!_shownOnce)
        {
            _shownOnce = true;
            _syncing = true;
            PresetDemo.IsChecked = true;
            _syncing = false;
            _currentPreset = HarnessAdapterPreset.Demo;
            LoadPresetFields();
            UpdatePanels();
        }
        SyncState();
    }

    // ─────────────────────────── Пресеты ───────────────────────────

    private void Preset_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initialized || _syncing) return;
        var next = ReferenceEquals(sender, PresetOpenCode)
            ? HarnessAdapterPreset.OpenCode
            : ReferenceEquals(sender, PresetCustom) ? HarnessAdapterPreset.Custom : HarnessAdapterPreset.Demo;
        if (next == _currentPreset)
        {
            UpdatePanels();
            return;
        }
        SavePresetFields();
        _currentPreset = next;
        LoadPresetFields();
        UpdatePanels();
    }

    private void UpdatePanels()
    {
        DemoPanel.Visibility = _currentPreset == HarnessAdapterPreset.Demo ? Visibility.Visible : Visibility.Collapsed;
        OpenCodePanel.Visibility = _currentPreset == HarnessAdapterPreset.OpenCode ? Visibility.Visible : Visibility.Collapsed;
        CustomPanel.Visibility = _currentPreset == HarnessAdapterPreset.Custom ? Visibility.Visible : Visibility.Collapsed;
    }

    private void LoadPresetFields()
    {
        _syncing = true;
        switch (_currentPreset)
        {
            case HarnessAdapterPreset.Demo:
                PortBox.Text = _demoPort.ToString();
                ModelBox.Text = _demoModel;
                ModelBox.IsReadOnly = false;
                break;

            case HarnessAdapterPreset.OpenCode:
                if (string.IsNullOrWhiteSpace(_openCodePath))
                    _openCodePath = HarnessAdapterService.FindOpenCodeCli() ?? string.Empty;
                OpenCodePathBox.Text = _openCodePath;
                OpenCodeAutoCheck.IsChecked = _openCodeAuto;
                PortBox.Text = _openCodePort.ToString();
                ModelBox.Text = _openCodeModel;
                ModelBox.IsReadOnly = false;
                UpdateOpenCodeHint();
                break;

            default:
                CustomConfigBox.Text = _customConfigPath;
                PortBox.Text = _customPort.ToString();
                ModelBox.Text = _customModel;
                ModelBox.IsReadOnly = true;
                _syncing = false;
                if (string.IsNullOrWhiteSpace(_customConfigPath))
                {
                    SetCustomHint(Loc.T("S_Harness_CustomHintEmpty"), error: false);
                }
                else
                {
                    ParseCustomConfig(_customConfigPath, updateFields: true);
                }
                SyncState();
                return;
        }
        _syncing = false;
        SyncState();
    }

    private void SavePresetFields()
    {
        var portText = PortBox.Text.Trim();
        var hasPort = int.TryParse(portText, out var port);
        var model = ModelBox.Text.Trim();
        switch (_currentPreset)
        {
            case HarnessAdapterPreset.Demo:
                if (hasPort) _demoPort = port;
                _demoModel = model;
                break;
            case HarnessAdapterPreset.OpenCode:
                if (hasPort) _openCodePort = port;
                _openCodeModel = model;
                _openCodePath = OpenCodePathBox.Text.Trim();
                _openCodeAuto = OpenCodeAutoCheck.IsChecked == true;
                break;
            default:
                if (hasPort) _customPort = port;
                _customConfigPath = CustomConfigBox.Text.Trim();
                if (model.Length > 0) _customModel = model;
                break;
        }
    }

    private void PortBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        SavePresetFields();
    }

    private void ModelBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        SavePresetFields();
    }

    private void NumberOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    // ─────────────────────────── OpenCode CLI ───────────────────────────

    private void UpdateOpenCodeHint()
    {
        var path = OpenCodePathBox.Text.Trim();
        if (path.Length > 0 && File.Exists(path))
        {
            var autoNote = OpenCodeAutoCheck.IsChecked == true
                ? Loc.T("S_Harness_OpenCodeAutoNoteOn")
                : Loc.T("S_Harness_OpenCodeAutoNoteOff");
            OpenCodeHintText.Text = Loc.F("S_Harness_OpenCodeFound", autoNote);
            OpenCodeHintText.Foreground = (Brush)FindResource("Accent");
        }
        else if (path.Length > 0)
        {
            OpenCodeHintText.Text = Loc.F("S_Harness_OpenCodeNotFound", path);
            OpenCodeHintText.Foreground = (Brush)FindResource("Warning");
        }
        else
        {
            OpenCodeHintText.Text = Loc.T("S_Harness_OpenCodeNotFoundAuto");
            OpenCodeHintText.Foreground = (Brush)FindResource("Warning");
        }
    }

    private void OpenCodePathBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        _openCodePath = OpenCodePathBox.Text.Trim();
        UpdateOpenCodeHint();
    }

    private void OpenCodeOption_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        _openCodeAuto = OpenCodeAutoCheck.IsChecked == true;
        if (_currentPreset == HarnessAdapterPreset.OpenCode) UpdateOpenCodeHint();
    }

    private void BrowseOpenCode_Click(object sender, RoutedEventArgs e)
    {
        var current = OpenCodePathBox.Text.Trim();
        string? initialDir = null;
        if (current.Length > 0 && File.Exists(current)) initialDir = Path.GetDirectoryName(current);
        if (initialDir == null)
        {
            var found = HarnessAdapterService.FindOpenCodeCli();
            if (found != null) initialDir = Path.GetDirectoryName(found);
        }
        if (initialDir == null)
        {
            var cliRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ai.opencode.desktop", "cli");
            if (Directory.Exists(cliRoot)) initialDir = cliRoot;
        }

        var dialog = new OpenFileDialog
        {
            Title = Loc.T("S_Harness_OpenCodeDialogTitle"),
            Filter = Loc.T("S_Harness_OpenCodeDialogFilter"),
            CheckFileExists = true,
            InitialDirectory = initialDir ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        OpenCodePathBox.Text = dialog.FileName;
        _openCodePath = dialog.FileName;
        UpdateOpenCodeHint();
    }

    // ─────────────────────────── Свой конфиг ───────────────────────────

    private void SetCustomHint(string text, bool error, bool success = false)
    {
        CustomHintText.Text = text;
        CustomHintText.Foreground = (Brush)FindResource(error ? "Danger" : success ? "Accent" : "TextDim");
    }

    private bool ParseCustomConfig(string path, bool updateFields)
    {
        if (!HarnessAdapterService.TryReadCustomConfig(path, out var port, out var model, out var error))
        {
            SetCustomHint(error, error: true);
            return false;
        }

        if (updateFields)
        {
            _customPort = port;
            _customModel = model;
            _syncing = true;
            PortBox.Text = port.ToString();
            ModelBox.Text = model;
            _syncing = false;
        }
        SetCustomHint(Loc.F("S_Harness_CustomLoaded", model, port), error: false, success: true);
        return true;
    }

    private void CustomConfigBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        _customConfigPath = CustomConfigBox.Text.Trim();
        if (_customConfigPath.Length > 0) ParseCustomConfig(_customConfigPath, updateFields: true);
    }

    private void BrowseCustom_Click(object sender, RoutedEventArgs e)
    {
        var current = CustomConfigBox.Text.Trim();
        string initialDir;
        if (current.Length > 0 && File.Exists(current)) initialDir = Path.GetDirectoryName(current) ?? HarnessAdapterService.ExtractDirectory;
        else if (Directory.Exists(HarnessAdapterService.ExtractDirectory)) initialDir = HarnessAdapterService.ExtractDirectory;
        else initialDir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        var dialog = new OpenFileDialog
        {
            Title = Loc.T("S_Harness_CustomDialogTitle"),
            Filter = Loc.T("S_Harness_CustomDialogFilter"),
            CheckFileExists = true,
            InitialDirectory = initialDir
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        CustomConfigBox.Text = dialog.FileName;
        _customConfigPath = dialog.FileName;
        ParseCustomConfig(_customConfigPath, updateFields: true);
    }

    // ─────────────────────────── Запуск и остановка ───────────────────────────

    private bool TryBuildOptions(out HarnessAdapterOptions options, out string error)
    {
        options = new HarnessAdapterOptions();
        error = string.Empty;
        SavePresetFields();

        if (!int.TryParse(PortBox.Text.Trim(), out var port) || port is < 1024 or > 65535)
        {
            error = Loc.T("S_Harness_ErrorPortRange");
            return false;
        }

        switch (_currentPreset)
        {
            case HarnessAdapterPreset.Demo:
            {
                var model = ModelBox.Text.Trim();
                if (model.Length == 0) { error = Loc.T("S_Harness_ErrorModelRequired"); return false; }
                options = new HarnessAdapterOptions { Preset = HarnessAdapterPreset.Demo, Port = port, ModelName = model };
                return true;
            }
            case HarnessAdapterPreset.OpenCode:
            {
                var path = OpenCodePathBox.Text.Trim();
                if (path.Length == 0 || !File.Exists(path))
                {
                    error = Loc.T("S_Harness_ErrorOpenCodePath");
                    return false;
                }
                var model = ModelBox.Text.Trim();
                if (model.Length == 0) { error = Loc.T("S_Harness_ErrorModelRequired"); return false; }
                options = new HarnessAdapterOptions
                {
                    Preset = HarnessAdapterPreset.OpenCode,
                    Port = port,
                    ModelName = model,
                    OpenCodeCliPath = path,
                    OpenCodeAuto = OpenCodeAutoCheck.IsChecked == true
                };
                return true;
            }
            default:
            {
                var path = CustomConfigBox.Text.Trim();
                if (!HarnessAdapterService.TryReadCustomConfig(path, out _, out var model, out var configError))
                {
                    error = configError;
                    return false;
                }
                options = new HarnessAdapterOptions
                {
                    Preset = HarnessAdapterPreset.Custom,
                    Port = port,
                    ModelName = model,
                    CustomConfigPath = path
                };
                return true;
            }
        }
    }

    private async void StartAdapter_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        if (_state.IsRunning)
        {
            ShowStatusKey("S_Harness_ErrorRunActiveTitle", "S_Harness_ErrorRunActiveDetail", StatusKind.Warning);
            return;
        }
        if (!TryBuildOptions(out var options, out var error))
        {
            ShowStatusText("S_Harness_ErrorParamsTitle", error, StatusKind.Error);
            return;
        }

        LogBox.Text = string.Empty;
        _logHasContent = false;
        _busy = true;
        StartAdapterText.Text = Loc.T("S_Harness_Starting");
        ShowStatusKey("S_Harness_StartingStatusTitle", "S_Harness_StartingStatusDetail", StatusKind.Neutral);
        SyncState();

        try
        {
            var result = await _service.StartAsync(options);
            if (result.Success)
            {
                ShowStatusText("S_Harness_StartedTitle", result.Message, StatusKind.Success);
                SetEndpoint(result.BaseUrl ?? string.Empty, result.Model ?? string.Empty);
                StatusEndpoint.Visibility = Visibility.Visible;
            }
            else
            {
                ShowStatusText("S_Harness_StartFailedTitle", result.Message, StatusKind.Error);
            }
        }
        catch (Exception ex)
        {
            ShowStatusText("S_Harness_StartFailedTitle", ex.Message, StatusKind.Error);
        }
        finally
        {
            _busy = false;
            StartAdapterText.Text = Loc.T("S_Harness_Start");
            SyncState();
        }
    }

    private void StopAdapter_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _service.Stop();
        ShowStatusKey("S_Harness_StoppedTitle", "S_Harness_StoppedDetail", StatusKind.Neutral);
        StatusEndpoint.Visibility = Visibility.Collapsed;
        SyncState();
    }

    private void GoGenerator_Click(object sender, RoutedEventArgs e) => GoToGeneratorRequested?.Invoke();

    private void GoTarget_Click(object sender, RoutedEventArgs e) => GoToTargetRequested?.Invoke();

    // ─────────────────────────── Состояние и журнал ───────────────────────────

    private void OnAdapterOutput(string line)
    {
        Dispatcher.BeginInvoke(new Action(() => AppendLog(line)));
    }

    private void OnAdapterStateChanged()
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!_initialized) return;
            var running = _service.IsRunning;
            if (_wasRunning && !running && !_busy)
            {
                ShowStatusText("S_Harness_ProcessExitedTitle",
                    (_service.LastExitMessage ?? Loc.T("S_Harness_AdapterStoppedDefault")) + Loc.T("S_Harness_CheckLogSuffix"),
                    StatusKind.Warning);
            }
            SyncState();
        }));
    }

    private void AppendLog(string line)
    {
        if (string.IsNullOrEmpty(line)) return;
        var current = LogBox.Text;
        LogBox.Text = !_logHasContent || current.Length == 0 ? line : current + "\n" + line;
        _logHasContent = true;
        if (LogBox.Text.Length > 60000) LogBox.Text = LogBox.Text[^40000..];
        LogBox.ScrollToEnd();
    }

    private void SyncState()
    {
        if (!_initialized) return;
        var running = _service.IsRunning;

        StartAdapterBtn.IsEnabled = !_busy && !running;
        StopAdapterBtn.IsEnabled = !_busy && running;
        GoGeneratorBtn.IsEnabled = running && !_busy;
        GoTargetBtn.IsEnabled = running && !_busy;

        HeaderStateText.Text = Loc.T(running ? "S_Harness_Running" : "S_Harness_NotRunning");
        HeaderStateDot.Fill = (Brush)FindResource(running ? "Accent" : "TextDim");
        HeaderStateBorder.BorderBrush = (Brush)FindResource(running ? "Accent" : "BorderSoft");

        if (running && _service.ActivePort.HasValue)
        {
            LogSummary.Text = Loc.F("S_Harness_LogSummaryRunning",
                _service.ActivePid?.ToString() ?? "—",
                _service.ActivePort,
                _service.ActivePresetLabel,
                _service.ActiveModel);
            SetEndpoint(_service.ActiveBaseUrl ?? string.Empty, _service.ActiveModel ?? string.Empty);
            StatusEndpoint.Visibility = Visibility.Visible;
        }
        else
        {
            LogSummary.Text = _service.LastExitMessage ?? Loc.T("S_Harness_ProcessNotRunning");
            if (!_busy) StatusEndpoint.Visibility = Visibility.Collapsed;
        }
        _wasRunning = running;
    }

    private void SetEndpoint(string baseUrl, string model)
    {
        _endpointBaseUrl = baseUrl;
        _endpointModel = model;
        StatusEndpoint.Text = Loc.F("S_Harness_EndpointLine", baseUrl, model);
    }

    private void ShowStatusKey(string titleKey, string detailKey, StatusKind kind, params object[] detailArgs)
    {
        _statusTitleKey = titleKey;
        _statusDetailKey = detailKey;
        _statusDetailArgs = detailArgs;
        _statusDetailRaw = null;
        _statusKind = kind;
        ApplyStatus();
    }

    private void ShowStatusText(string titleKey, string detailText, StatusKind kind)
    {
        _statusTitleKey = titleKey;
        _statusDetailRaw = detailText;
        _statusKind = kind;
        ApplyStatus();
    }

    private void ApplyStatus()
    {
        StatusTitle.Text = Loc.T(_statusTitleKey);
        StatusTitle.Foreground = (Brush)FindResource(_statusKind switch
        {
            StatusKind.Success => "Success",
            StatusKind.Error => "Danger",
            StatusKind.Warning => "Warning",
            _ => "Text"
        });
        StatusDetail.Text = _statusDetailRaw ?? Loc.F(_statusDetailKey, _statusDetailArgs);
        HarnessStatusBorder.BorderBrush = _statusKind switch
        {
            StatusKind.Success => new SolidColorBrush(Color.FromRgb(0x24, 0x51, 0x3D)),
            StatusKind.Error => new SolidColorBrush(Color.FromRgb(0x5A, 0x2A, 0x34)),
            StatusKind.Warning => new SolidColorBrush(Color.FromRgb(0x5A, 0x43, 0x1E)),
            _ => (Brush)FindResource("BorderSoft")
        };
    }
}
