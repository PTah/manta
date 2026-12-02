using System.Globalization;
using System.Windows;
using Manta.Services;
using Manta.Services.Update;

namespace Manta;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        try
        {
            if (UpdateApplier.TryHandle(args))
                return;

            var ru = RuDate.Ru;
            CultureInfo.DefaultThreadCurrentCulture = ru;
            CultureInfo.DefaultThreadCurrentUICulture = ru;
            CultureInfo.CurrentCulture = ru;
            CultureInfo.CurrentUICulture = ru;

            AppPaths.EnsureCreated();
            AppLog.Init();

            // WinForms/AxHost иначе показывает свой ThreadException-диалог (.NET) поверх WPF.
            System.Windows.Forms.Application.SetUnhandledExceptionMode(
                System.Windows.Forms.UnhandledExceptionMode.CatchException);
            System.Windows.Forms.Application.ThreadException += (_, e) =>
            {
                AppLog.Error("WinForms.ThreadException", e.Exception);
            };

            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
        catch (Exception ex)
        {
            try
            {
                MessageBox.Show(
                    $"Не удалось запустить Manta:\n{ex.Message}\n\n{ex}",
                    "Manta",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            catch
            {
                // last resort
            }
        }
    }
}
