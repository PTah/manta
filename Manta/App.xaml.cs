using System.Windows;
using System.Windows.Threading;
using Manta.Services;

namespace Manta;

public partial class App : System.Windows.Application
{
    private void App_OnStartup(object sender, StartupEventArgs e)
    {
        System.Windows.Forms.Application.SetUnhandledExceptionMode(
            System.Windows.Forms.UnhandledExceptionMode.CatchException);
        System.Windows.Forms.Application.ThreadException += (_, args) =>
            UiErrors.Show("Manta — WinForms", args.Exception);

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                UiErrors.Show("Manta — критическая ошибка", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            UiErrors.Show("Manta — фоновая задача", args.Exception);
            args.SetObserved();
        };

        try
        {
            var settings = AppSettings.Load();
            ThemeService.ApplyFromSettings(settings);

            var window = new MainWindow(settings);
            MainWindow = window;
            window.Show();
            AppLog.Info("MainWindow shown");
        }
        catch (Exception ex)
        {
            UiErrors.Show("Manta — запуск", "Не удалось открыть главное окно.", ex);
            throw;
        }
    }

    private void App_OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        UiErrors.Show("Manta", e.Exception);
    }
}
