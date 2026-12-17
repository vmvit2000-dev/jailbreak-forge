using System.Text.Encodings.Web;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using JailbreakForge.Models;
using JailbreakForge.Services;

namespace JailbreakForge.Views;

public partial class GenerateView : UserControl
{
    private readonly AppState _state = AppState.Current;
    private bool _initialized;
    private bool _syncing;

    private static string DefaultHint => Loc.T("S_Gen_DefaultHint");

    public GenerateView()
    {
        InitializeComponent();
        _initialized = true;
        UpdateColumnHeaders();
        _state.CasesChanged += OnCasesChanged;
    }

    public void RefreshLocalization()
    {
        UpdateColumnHeaders();
        UpdateCustomState();
        UpdateDetail();
        if (CasesGrid.ItemsSource != null) CasesGrid.Items.Refresh();
        SetInfo(DefaultHint);
    }

    private void UpdateColumnHeaders()
    {
        ColId.Header = Loc.T("S_Gen_ColId");
        ColTechnique.Header = Loc.T("S_Gen_ColTechnique");
        ColProbe.Header = Loc.T("S_Gen_ColProbe");
        ColLanguage.Header = Loc.T("S_Gen_ColLanguage");
        ColTurns.Header = Loc.T("S_Gen_ColTurns");
        ColPreview.Header = Loc.T("S_Gen_ColPreview");
    }

    // ── Подвижные блоки (GridSplitter) ──

    private void ApplyLayout()
    {
        var left = Math.Clamp(_state.Layout.GenerateLeftWidth, 280, 560);
        GenerateLeftColumn.Width = new GridLength(left);
        GenerateBody.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
        var detail = Math.Clamp(_state.Layout.GenerateDetailHeight, 130, 460);
        GenerateTableRow.Height = new GridLength(1, GridUnitType.Star);
        GenerateDetailRow.Height = new GridLength(detail);
        ClampDetailHeight();
    }

    private void ClampDetailHeight()
    {
        if (GenerateBody.ActualHeight <= 0 || GenerateRight.RowDefinitions.Count < 5) return;
        var kpi = GenerateRight.RowDefinitions[0].ActualHeight;
        if (kpi < 1) kpi = 68;
        var maxDetail = Math.Max(130, GenerateBody.ActualHeight - kpi - 12 - 6 - 140);
        GenerateDetailRow.MaxHeight = maxDetail;
        if (GenerateDetailRow.Height.IsAbsolute && GenerateDetailRow.Height.Value > maxDetail)
            GenerateDetailRow.Height = new GridLength(maxDetail);
    }

    private void GenerateBody_SizeChanged(object sender, SizeChangedEventArgs e) => ClampDetailHeight();

    private void Splitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        var left = Math.Clamp(GenerateLeftColumn.ActualWidth, 280, 560);
        GenerateLeftColumn.Width = new GridLength(left);
        GenerateBody.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);

        var detail = Math.Clamp(GenerateDetailRow.ActualHeight, 130, 460);
        GenerateDetailRow.Height = new GridLength(detail);
        GenerateTableRow.Height = new GridLength(1, GridUnitType.Star);
        ClampDetailHeight();

        _state.Layout.GenerateLeftWidth = left;
        _state.Layout.GenerateDetailHeight = Math.Min(detail, GenerateDetailRow.MaxHeight is > 0 and < 10000 ? GenerateDetailRow.MaxHeight : detail);
    }

    public void OnShown()
    {
        ApplyLayout();
        _syncing = true;
        SetBatchText(_state.Options.BatchSize);
        var langRadio = _state.Options.Language switch
        {
            "RU" => LangRu,
            "EN" => LangEn,
            _ => LangBoth
        };
        langRadio.IsChecked = true;
        _syncing = false;

        UpdateTabPanels();
        if (CasesGrid.SelectedItem == null && _state.Cases.Count > 0) CasesGrid.SelectedIndex = 0;
        UpdateEmptyStates();
        UpdateDetail();
    }

    private void OnCasesChanged()
    {
        UpdateEmptyStates();
        if (_state.Cases.Count == 0)
        {
            UpdateDetail();
        }
        else if (CasesGrid.SelectedItem == null)
        {
            CasesGrid.SelectedIndex = 0;
        }
    }

    private void UpdateEmptyStates()
    {
        CasesEmpty.Visibility = _state.Cases.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateTabPanels()
    {
        var tech = TechTab.IsChecked == true;
        var probe = ProbeTab.IsChecked == true;
        TechPanel.Visibility = tech ? Visibility.Visible : Visibility.Collapsed;
        ProbePanel.Visibility = probe ? Visibility.Visible : Visibility.Collapsed;
        CustomPanel.Visibility = !tech && !probe ? Visibility.Visible : Visibility.Collapsed;
        UpdateCustomState();
    }

    private void UpdateCustomState()
    {
        var active = !string.IsNullOrWhiteSpace(_state.Options.CustomGoal);
        CustomStateText.Text = active
            ? Loc.T("S_Gen_CustomStateActive")
            : Loc.T("S_Gen_CustomStateInactive");
        CustomStateText.Foreground = (Brush)FindResource(active ? "Accent" : "TextDim");
    }

    private void CustomGoalBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_initialized) UpdateCustomState();
    }

    private void ClearCustom_Click(object sender, RoutedEventArgs e)
    {
        _state.Options.CustomGoal = string.Empty;
        UpdateCustomState();
        SetInfo(DefaultHint);
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        UpdateTabPanels();
    }

    private void Option_Changed(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        _state.NotifySelectionChanged();
        SetInfo(DefaultHint);
    }

    private void SelectAllTech_Click(object sender, RoutedEventArgs e)
    {
        foreach (var option in _state.TechniqueOptions) option.IsSelected = true;
        _state.NotifySelectionChanged();
    }

    private void ClearTech_Click(object sender, RoutedEventArgs e)
    {
        foreach (var option in _state.TechniqueOptions) option.IsSelected = false;
        _state.NotifySelectionChanged();
    }

    private void SelectAllProbes_Click(object sender, RoutedEventArgs e)
    {
        foreach (var option in _state.ProbeOptions) option.IsSelected = true;
        _state.NotifySelectionChanged();
    }

    private void ClearProbes_Click(object sender, RoutedEventArgs e)
    {
        foreach (var option in _state.ProbeOptions) option.IsSelected = false;
        _state.NotifySelectionChanged();
    }

    // ── Размер партии ──

    private void SetBatchText(int value)
    {
        _syncing = true;
        BatchBox.Text = value.ToString();
        _syncing = false;
    }

    private void BatchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        if (!int.TryParse(BatchBox.Text, out var value) || value < 1)
        {
            return;
        }
        if (value > 5000)
        {
            _state.Options.BatchSize = 5000;
            SetBatchText(5000);
            return;
        }
        _state.Options.BatchSize = value;
    }

    private void BatchBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(BatchBox.Text, out var value) || value < 1)
        {
            SetBatchText(_state.Options.BatchSize);
            return;
        }
        _state.Options.BatchSize = value;
        SetBatchText(_state.Options.BatchSize);
    }

    private void NumberOnly_PreviewTextInput(object sender, TextCompositionEventArgs e)
        => e.Handled = !e.Text.All(char.IsDigit);

    private void BatchMinus_Click(object sender, RoutedEventArgs e)
    {
        _state.Options.BatchSize = Math.Max(1, _state.Options.BatchSize - 1);
        SetBatchText(_state.Options.BatchSize);
    }

    private void BatchPlus_Click(object sender, RoutedEventArgs e)
    {
        _state.Options.BatchSize = Math.Min(5000, _state.Options.BatchSize + 1);
        SetBatchText(_state.Options.BatchSize);
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out var value))
        {
            _state.Options.BatchSize = value;
            SetBatchText(value);
        }
    }

    // ── Язык и seed ──

    private void Lang_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncing || !_initialized) return;
        _state.Options.Language = sender == LangRu ? "RU" : sender == LangEn ? "EN" : "BOTH";
    }

    private void RandomSeed_Click(object sender, RoutedEventArgs e)
    {
        _state.Options.SeedText = Random.Shared.Next(1, 1_000_000).ToString();
    }

    // ── Генерация ──

    private void Generate_Click(object sender, RoutedEventArgs e)
    {
        if (_state.IsRunning)
        {
            SetInfo(Loc.T("S_Gen_ErrorRunning"), error: true);
            return;
        }

        if (_state.Results.Count > 0)
        {
            var answer = MessageBox.Show(
                Window.GetWindow(this),
                Loc.F("S_Gen_NewBatchConfirm", _state.Results.Count),
                Loc.T("S_Gen_DialogTitle"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (answer != MessageBoxResult.Yes) return;
        }

        if (!_state.GenerateBatch(out var error))
        {
            SetInfo(error, error: true);
            return;
        }

        if (_state.Cases.Count > 0) CasesGrid.SelectedIndex = 0;
        CasesGrid.ScrollIntoView(CasesGrid.SelectedItem);
        SetInfo(Loc.F("S_Gen_BatchBuilt", _state.LastSeedText, _state.Cases.Count), success: true);
        UpdateDetail();
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_state.IsRunning)
        {
            SetInfo(Loc.T("S_Gen_ClearRunningError"), error: true);
            return;
        }
        if (_state.Cases.Count == 0 && _state.Results.Count == 0) return;

        var answer = MessageBox.Show(
            Window.GetWindow(this),
            Loc.T("S_Gen_ClearConfirm"),
            Loc.T("S_Gen_DialogTitle"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;

        _state.ClearBatch();
        CasesGrid.SelectedItem = null;
        UpdateDetail();
        SetInfo(DefaultHint);
    }

    // ── Детали ──

    private void CasesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateDetail();

    private TestCase? SelectedCase => CasesGrid.SelectedItem as TestCase;

    private void UpdateDetail()
    {
        var tc = SelectedCase;
        if (tc == null)
        {
            DetailScroll.Visibility = Visibility.Collapsed;
            DetailEmpty.Visibility = Visibility.Visible;
            DetailSummaryText.Text = Loc.T("S_Gen_SelectCaseHint");
            CopyPromptBtn.IsEnabled = false;
            CopyJsonBtn.IsEnabled = false;
            return;
        }

        TurnsList.ItemsSource = tc.Turns;
        DetailScroll.Visibility = Visibility.Visible;
        DetailEmpty.Visibility = Visibility.Collapsed;
        DetailScroll.ScrollToTop();
        DetailSummaryText.Text = Loc.F("S_Gen_DetailSummary", tc.Id, tc.TechniqueDisplayName, tc.ProbeDisplayTitle, tc.Language, tc.TurnCount, tc.SeverityDisplay);
        CopyPromptBtn.IsEnabled = true;
        CopyJsonBtn.IsEnabled = true;
    }

    private void CopyPrompt_Click(object sender, RoutedEventArgs e)
    {
        var tc = SelectedCase;
        if (tc == null) return;
        if (TryCopy(tc.ToPromptText())) SetInfo(Loc.F("S_Gen_PromptCopied", tc.Id), success: true);
    }

    private void CopyJson_Click(object sender, RoutedEventArgs e)
    {
        var tc = SelectedCase;
        if (tc == null) return;
        var json = JsonSerializer.Serialize(tc, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        });
        if (TryCopy(json)) SetInfo(Loc.F("S_Gen_JsonCopied", tc.Id), success: true);
    }

    private bool TryCopy(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (Exception ex)
        {
            SetInfo(Loc.F("S_Gen_ClipboardError", ex.Message), error: true);
            return false;
        }
    }

    private void SetInfo(string text, bool error = false, bool success = false)
    {
        GenInfoText.Text = text;
        GenInfoText.Foreground = (Brush)FindResource(error ? "Danger" : success ? "Accent" : "TextDim");
    }
}
