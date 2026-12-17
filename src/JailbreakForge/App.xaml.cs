using System.Windows;
using JailbreakForge.Services;

namespace JailbreakForge;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            Shutdown(SelfTest.Run(e.Args));
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                var logPath = Path.Combine(Path.GetTempPath(), "jailbreak-forge-crash.log");
                File.AppendAllText(logPath, $"{DateTime.Now:O}\n{args.Exception}\n\n");
            }
            catch { }

            MessageBox.Show(
                (Loc.IsEnglish ? "An unexpected error occurred:\n\n" : "Произошла непредвиденная ошибка:\n\n") + args.Exception.Message,
                "Jailbreak Forge",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };

        AppState.Current.Initialize();
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
    }
}
