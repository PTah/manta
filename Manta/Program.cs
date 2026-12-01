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
        if (UpdateApplier.TryHandle(args))
            return;

        var ru = RuDate.Ru;
        CultureInfo.DefaultThreadCurrentCulture = ru;
        CultureInfo.DefaultThreadCurrentUICulture = ru;
        CultureInfo.CurrentCulture = ru;
        CultureInfo.CurrentUICulture = ru;

        AppPaths.EnsureCreated();
        AppLog.Init();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
