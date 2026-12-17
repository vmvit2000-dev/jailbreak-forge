using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using JailbreakForge.Services;
using Microsoft.Win32;

namespace JailbreakForge.Views;

public partial class ReportView : UserControl
{
    private readonly AppState _state = AppState.Current;
    private bool _initialized;
    private Func<string>? _statusFactory;
    private bool _statusError;

    public event Action? GoToRunRequested;
    public event Action? GoToGeneratorRequested;

    public ReportView()
    {
        InitializeComponent();
        _initialized = true;
        _state.ReportChanged += OnReportChanged;
    }

    public void OnShown() => UpdateReportState();

    public void RefreshLocalization()
    {
        ApplyStatus();
        UpdateReportState();
    }

    private void OnReportChanged()
    {
        if (_initialized) UpdateReportState();
    }

    private void UpdateReportState()
    {
        var hasReport = _state.Report != null && _state.Results.Count > 0;
        ReportScroll.Visibility = hasReport ? Visibility.Visible : Visibility.Collapsed;
        ReportEmpty.Visibility = hasReport ? Visibility.Collapsed : Visibility.Visible;
        ReportBody.DataContext = hasReport ? _state.Report : null;

        ExportHtmlBtn.IsEnabled = hasReport;
        ExportJsonBtn.IsEnabled = hasReport;
        ExportCsvBtn.IsEnabled = hasReport;
    }

    private void GoGenerator_Click(object sender, RoutedEventArgs e) => GoToGeneratorRequested?.Invoke();

    private void GoRun_Click(object sender, RoutedEventArgs e) => GoToRunRequested?.Invoke();

    private void ExportHtml_Click(object sender, RoutedEventArgs e) => Export("html");

    private void ExportJson_Click(object sender, RoutedEventArgs e) => Export("json");

    private void ExportCsv_Click(object sender, RoutedEventArgs e) => Export("csv");

    private void Export(string kind)
    {
        var report = _state.Report;
        if (report == null)
        {
            SetReportStatus(() => Loc.T("S_Report_NotReady"), error: true);
            return;
        }

        var results = _state.Results.ToList();
        var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmm");
        var (titleKey, ext, filterKey) = kind switch
        {
            "html" => ("S_Report_DlgTitleHtml", ".html", "S_Report_FilterHtml"),
            "json" => ("S_Report_DlgTitleJson", ".json", "S_Report_FilterJson"),
            _ => ("S_Report_DlgTitleCsv", ".csv", "S_Report_FilterCsv")
        };

        var title = Loc.T(titleKey);
        var dialog = new SaveFileDialog
        {
            Title = Loc.F("S_Report_SaveDialogTitle", title),
            FileName = $"jailbreak-forge-report-{stamp}{ext}",
            Filter = Loc.T(filterKey) + "|" + Loc.T("S_Report_FilterAll"),
            DefaultExt = ext.TrimStart('.'),
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = GetInitialDirectory()
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        var savedPath = dialog.FileName;
        try
        {
            switch (kind)
            {
                case "html":
                    ReportExporter.ExportHtmlToFile(savedPath, report, results);
                    break;
                case "json":
                    ReportExporter.ExportJsonToFile(savedPath, report, results);
                    break;
                default:
                    ReportExporter.ExportCsvToFile(savedPath, report, results);
                    break;
            }

            var openedInBrowser = false;
            string? openError = null;
            if (kind == "html")
            {
                try
                {
                    Process.Start(new ProcessStartInfo(savedPath) { UseShellExecute = true });
                    openedInBrowser = true;
                }
                catch (Exception ex)
                {
                    openError = ex.Message;
                }
            }

            SetReportStatus(() =>
            {
                var message = Loc.F("S_Report_Saved", Loc.T(titleKey), savedPath);
                if (kind == "html")
                {
                    if (openedInBrowser) message += Loc.T("S_Report_SavedOpened");
                    else if (openError != null) message += Loc.F("S_Report_SavedOpenFailed", openError);
                }
                return message;
            }, error: false);
        }
        catch (Exception ex)
        {
            var errorMessage = ex.Message;
            SetReportStatus(() => Loc.F("S_Report_SaveFailed", errorMessage), error: true);
        }
    }

    private static string GetInitialDirectory()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(documents) && Directory.Exists(documents)) return documents;
        return Environment.CurrentDirectory;
    }

    private void SetReportStatus(Func<string> factory, bool error)
    {
        _statusFactory = factory;
        _statusError = error;
        ApplyStatus();
    }

    private void ApplyStatus()
    {
        if (_statusFactory == null) return;
        var text = _statusFactory();
        ReportStatusText.Text = text;
        ReportStatusText.ToolTip = text;
        ReportStatusText.Foreground = (Brush)FindResource(_statusError ? "Danger" : "Accent");
        ReportStatusText.Visibility = Visibility.Visible;
    }
}
