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

        AppPaths.EnsureCreated();
        AppLog.Init();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }
}
