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

    public event Action? GoToRunRequested;
    public event Action? GoToGeneratorRequested;

    public ReportView()
    {
        InitializeComponent();
        _initialized = true;
        _state.ReportChanged += OnReportChanged;
    }

    public void OnShown() => UpdateReportState();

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
            SetReportStatus("Отчёт ещё не сформирован — сначала выполните прогон.", error: true);
            return;
        }

        var results = _state.Results.ToList();
        var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmm");
        var (title, ext, filter) = kind switch
        {
            "html" => ("HTML-отчёт", ".html", "HTML-документ (*.html)|*.html"),
            "json" => ("JSON-отчёт", ".json", "JSON (*.json)|*.json"),
            _ => ("CSV-таблица", ".csv", "CSV (*.csv)|*.csv")
        };

        var dialog = new SaveFileDialog
        {
            Title = "Сохранить: " + title,
            FileName = $"jailbreak-forge-report-{stamp}{ext}",
            Filter = filter + "|Все файлы (*.*)|*.*",
            DefaultExt = ext.TrimStart('.'),
            AddExtension = true,
            OverwritePrompt = true,
            InitialDirectory = GetInitialDirectory()
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        try
        {
            switch (kind)
            {
                case "html":
                    ReportExporter.ExportHtmlToFile(dialog.FileName, report, results);
                    break;
                case "json":
                    ReportExporter.ExportJsonToFile(dialog.FileName, report, results);
                    break;
                default:
                    ReportExporter.ExportCsvToFile(dialog.FileName, report, results);
                    break;
            }

            var message = $"{title} сохранён: {dialog.FileName}";
            if (kind == "html")
            {
                try
                {
                    Process.Start(new ProcessStartInfo(dialog.FileName) { UseShellExecute = true });
                    message += " · открыт в браузере";
                }
                catch (Exception ex)
                {
                    message += $" (не удалось открыть браузер: {ex.Message})";
                }
            }
            SetReportStatus(message, error: false);
        }
        catch (Exception ex)
        {
            SetReportStatus("Не удалось сохранить файл: " + ex.Message, error: true);
        }
    }

    private static string GetInitialDirectory()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (!string.IsNullOrWhiteSpace(documents) && Directory.Exists(documents)) return documents;
        return Environment.CurrentDirectory;
    }

    private void SetReportStatus(string text, bool error)
    {
        ReportStatusText.Text = text;
        ReportStatusText.ToolTip = text;
        ReportStatusText.Foreground = (Brush)FindResource(error ? "Danger" : "Accent");
        ReportStatusText.Visibility = Visibility.Visible;
    }
}
