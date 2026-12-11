using System.IO;
using PolarionMcp.Manager.Platform;
using Velopack;

namespace PolarionMcp.Manager;

public static class Program
{
    /// <summary>
    /// Velopack must run first: during install, update and uninstall it starts the exe with special
    /// arguments, runs the hook and exits before any window appears (spec packaging).
    /// </summary>
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build()
            .OnAfterInstallFastCallback(_ => Autostart().SetEnabled(true))
            .OnBeforeUninstallFastCallback(_ => Autostart().SetEnabled(false))
            .SetArgs(args)
            .Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private static RegistryAutostart Autostart() =>
        new(Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PolarionMcp.Manager.exe"));
}
