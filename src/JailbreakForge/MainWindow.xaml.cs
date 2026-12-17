using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using JailbreakForge.Services;

namespace JailbreakForge;

public partial class MainWindow : Window
{
    private readonly AppState _state = AppState.Current;
    private bool _initialized;
    private bool _syncingUiLang;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _state;
        SidebarColumn.Width = new GridLength(Math.Clamp(_state.Layout.SidebarWidth, 190, 340));
        _syncingUiLang = true;
        UiLangRu.IsChecked = Loc.Language == "RU";
        UiLangEn.IsChecked = Loc.Language == "EN";
        _syncingUiLang = false;
        _initialized = true;
        Loc.LanguageChanged += OnLanguageChanged;

        RunPage.OpenReportRequested += () => Navigate("report");
        ReportPage.GoToRunRequested += () => Navigate("run");
        ReportPage.GoToGeneratorRequested += () => Navigate("generate");
        HarnessPage.GoToGeneratorRequested += () => Navigate("generate");
        HarnessPage.GoToTargetRequested += () => Navigate("target");

        Closing += (_, _) =>
        {
            _state.TrySaveSettings(out _);
            HarnessAdapterService.Instance.Stop();
        };
        ShowPage("generate");
    }

    public void Navigate(string key)
    {
        var radio = key switch
        {
            "generate" => NavGenerate,
            "target" => NavTarget,
            "harness" => NavHarness,
            "run" => NavRun,
            "report" => NavReport,
            "method" => NavMethod,
            _ => NavGenerate
        };
        if (radio.IsChecked == true) ShowPage(key);
        else radio.IsChecked = true;
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        if (sender is RadioButton { Tag: string key }) ShowPage(key);
    }

    private void ShowPage(string key)
    {
        GeneratePage.Visibility = key == "generate" ? Visibility.Visible : Visibility.Collapsed;
        TargetPage.Visibility = key == "target" ? Visibility.Visible : Visibility.Collapsed;
        HarnessPage.Visibility = key == "harness" ? Visibility.Visible : Visibility.Collapsed;
        RunPage.Visibility = key == "run" ? Visibility.Visible : Visibility.Collapsed;
        ReportPage.Visibility = key == "report" ? Visibility.Visible : Visibility.Collapsed;
        MethodPage.Visibility = key == "method" ? Visibility.Visible : Visibility.Collapsed;

        switch (key)
        {
            case "generate": GeneratePage.OnShown(); break;
            case "target": TargetPage.OnShown(); break;
            case "harness": HarnessPage.OnShown(); break;
            case "run": RunPage.OnShown(); break;
            case "report": ReportPage.OnShown(); break;
            case "method": MethodPage.OnShown(); break;
        }
    }

    private void UiLang_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingUiLang || !_initialized) return;
        var code = ReferenceEquals(sender, UiLangEn) ? "EN" : "RU";
        if (code == Loc.Language) return;
        _state.SetLanguage(code);
        _state.TrySaveSettings(out _);
    }

    private void OnLanguageChanged()
    {
        _syncingUiLang = true;
        UiLangRu.IsChecked = Loc.Language == "RU";
        UiLangEn.IsChecked = Loc.Language == "EN";
        _syncingUiLang = false;
        MaximizeBtn.ToolTip = Loc.T(WindowState == WindowState.Maximized ? "S_Main_RestoreTip" : "S_Main_MaximizeTip");
        GeneratePage.RefreshLocalization();
        TargetPage.RefreshLocalization();
        HarnessPage.RefreshLocalization();
        RunPage.RefreshLocalization();
        ReportPage.RefreshLocalization();
        MethodPage.RefreshLocalization();
    }

    private void SidebarSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        var width = Math.Clamp(SidebarColumn.ActualWidth, 190, 340);
        SidebarColumn.Width = new GridLength(width);
        _state.Layout.SidebarWidth = width;
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        if (MaxGlyph == null) return;
        MaxGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        MaximizeBtn.ToolTip = Loc.T(WindowState == WindowState.Maximized ? "S_Main_RestoreTip" : "S_Main_MaximizeTip");
    }
}
