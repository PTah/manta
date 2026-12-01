using System.Windows;
using System.Windows.Threading;
using Manta.Services;

namespace Manta;

public partial class App : System.Windows.Application
{
    private void App_OnStartup(object sender, StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                AppLog.Error("UnhandledException", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLog.Error("UnobservedTaskException", args.Exception);
            args.SetObserved();
        };

        var settings = AppSettings.Load();
        ThemeService.ApplyFromSettings(settings);

        var window = new MainWindow(settings);
        MainWindow = window;
        window.Show();
        AppLog.Info("MainWindow shown");
    }

    private void App_OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        AppLog.Error("DispatcherUnhandledException", e.Exception);
        MessageBox.Show(
            $"Ошибка: {e.Exception.Message}\n\nПодробности в логе:\n{AppLog.CurrentFile}",
            "Manta",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }
}
