using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using H.NotifyIcon;
using Microsoft.Win32;
using PolarionMcp.Core;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Manager.Core.Ipc;
using PolarionMcp.Manager.Core.Services;
using PolarionMcp.Manager.Core.ViewModels;
using PolarionMcp.Manager.Platform;

namespace PolarionMcp.Manager;

/// <summary>
/// The tray app: one instance per user, hosts the approval pipe, keeps running in the tray when the
/// main window is closed (spec manager-app).
/// </summary>
public partial class App : Application
{
    private SingleInstance? _instance;
    private ManagerHost? _host;
    private TaskbarIcon? _tray;
    private MainWindow? _main;
    private ApprovalWindow? _approval;
    private DispatcherTimer? _ticker;
    private Updater? _updater;
    private string _updateStatus = "";

    internal MainViewModel? ViewModel { get; private set; }

    /// <summary>
    /// Set by the UI tests, which use this App only for its resources. WPF raises Startup as soon as the
    /// dispatcher runs, so without it the real Manager (mutex, pipe, data folder, tray, update check)
    /// would start inside the test process.
    /// </summary>
    internal bool IsTestHost { get; init; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (IsTestHost)
        {
            return;
        }

        var pipe = PipeNames.ForCurrentUser();
        _instance = SingleInstance.TryAcquire();
        if (_instance is null)
        {
            await SingleInstance.SignalShowAsync(pipe);
            Shutdown(0);
            return;
        }

        // An error in one view must not end the Manager: approvals have to keep working.
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            MessageBox.Show(args.Exception.Message, "Polarion MCP Manager", MessageBoxButton.OK, MessageBoxImage.Warning);
        };

        Theme.Apply(this, Theme.IsDark());
        SystemEvents.UserPreferenceChanged += (_, args) =>
        {
            if (args.Category == UserPreferenceCategory.General)
            {
                Dispatcher.BeginInvoke(() => Theme.Apply(this, Theme.IsDark()));
            }
        };

        var paths = AppPaths.Default();
        var store = new ConnectionStore(paths, SecretProtectors.CreateDefault());
        _host = new ManagerHost(new NamedPipeServerTransport(pipe));
        var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "PolarionMcp.Manager.exe");
        var setup = new ClientSetupService(Path.Combine(AppContext.BaseDirectory, "polarion-mcp.exe"), ClientLocations.ForCurrentUser());
        var ctx = new ManagerContext(paths, store, new PolarionClientFactory(), _host, setup,
            new RegistryAutostart(exe), new WindowsShell(), new WpfDispatcher(Dispatcher));
        ViewModel = new MainViewModel(ctx);

        _host.ShowRequested += (_, _) => Dispatcher.BeginInvoke(ShowMain);
        ViewModel.Approvals.VisibilityRequested += (_, show) => ShowApproval(show);
        _host.Start();
        ViewModel.Load();
        CreateTray();

        _ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _ticker.Tick += (_, _) => ViewModel.Approvals.Tick();
        _ticker.Start();

        if (ViewModel.NeedsFirstStart)
        {
            ShowFirstStart();
        }
        else if (!e.Args.Contains("--tray"))
        {
            ShowMain();
        }

        _updater = new Updater();
        _ = CheckForUpdatesAsync(interactive: false);
    }

    /// <summary>At start silently; from the tray menu with an answer either way (spec packaging, "Updates").</summary>
    private async Task CheckForUpdatesAsync(bool interactive)
    {
        if (_updater is null || !_updater.IsInstalled)
        {
            if (interactive)
            {
                MessageBox.Show("Updates are available only in the installed version, not in the portable one.",
                    "Polarion MCP Manager", MessageBoxButton.OK, MessageBoxImage.Information);
            }

            return;
        }

        try
        {
            var available = await _updater.CheckAsync();
            _updateStatus = available is null ? "" : $"Update to {available} available";
            if (!interactive)
            {
                return;
            }

            if (available is null)
            {
                MessageBox.Show($"Polarion MCP {Updater.CurrentVersion} is up to date.", "Polarion MCP Manager",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            await OfferUpdateAsync(available);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            _updateStatus = "";
            if (interactive)
            {
                MessageBox.Show($"Could not check for updates: {ex.Message}", "Polarion MCP Manager",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }

    private async Task OfferUpdateAsync(string version)
    {
        var answer = MessageBox.Show(
            $"Polarion MCP {version} is available (installed: {Updater.CurrentVersion}).\n\n" +
            "Update now? Running server instances are asked to exit and the Manager restarts.",
            "Polarion MCP Manager", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes || _updater is null || _host is null)
        {
            return;
        }

        try
        {
            // Velopack cannot replace a running polarion-mcp.exe; the clients restart it on their next call.
            await _host.RequestServersExitAsync(TimeSpan.FromSeconds(5));
            await _updater.ApplyAsync();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException or TaskCanceledException)
        {
            MessageBox.Show($"The update failed: {ex.Message}", "Polarion MCP Manager",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    internal void ShowMain()
    {
        if (ViewModel is null)
        {
            return;
        }

        _main ??= new MainWindow(ViewModel);
        _main.Show();
        if (_main.WindowState == WindowState.Minimized)
        {
            _main.WindowState = WindowState.Normal;
        }

        _main.Activate();
        _main.Topmost = true;
        _main.Topmost = false;
        _main.Focus();
    }

    private void ShowFirstStart()
    {
        var wizard = new FirstStartWindow(new FirstStartViewModel(ViewModel!.Context));
        wizard.Closed += (_, _) =>
        {
            ViewModel.Load();
            ShowMain();
        };
        wizard.Show();
        wizard.Activate();
    }

    private void ShowApproval(bool show)
    {
        if (show)
        {
            _approval ??= new ApprovalWindow(ViewModel!.Approvals);
            if (!_approval.IsVisible)
            {
                _approval.Show();
            }

            _approval.Activate();
        }
        else
        {
            _approval?.Hide();
        }
    }

    private void CreateTray()
    {
        var vm = ViewModel!;
        _tray = new TaskbarIcon
        {
            IconSource = new BitmapImage(new Uri("pack://application:,,,/PolarionMcp.Manager;component/Assets/app.ico")),
            ToolTipText = vm.Tray.Tooltip,
            ContextMenu = new ContextMenu(),
            NoLeftClickDelay = true,
        };
        _tray.TrayLeftMouseUp += (_, _) => ShowMain();
        _tray.PreviewTrayContextMenuOpen += (_, _) => BuildTrayMenu();
        vm.Tray.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(TrayViewModel.Tooltip))
            {
                _tray.ToolTipText = vm.Tray.Tooltip;
            }

            if (args.PropertyName == nameof(TrayViewModel.OpenApprovals))
            {
                var icon = vm.Tray.HasOpenApprovals ? "app-attention.ico" : "app.ico";
                _tray.IconSource = new BitmapImage(new Uri($"pack://application:,,,/PolarionMcp.Manager;component/Assets/{icon}"));
            }
        };
        BuildTrayMenu();
        _tray.ForceCreate(enablesEfficiencyMode: false);
    }

    private void BuildTrayMenu()
    {
        var vm = ViewModel!;
        vm.Tray.Refresh();
        var menu = _tray!.ContextMenu!;
        menu.Items.Clear();
        menu.Items.Add(new MenuItem { Header = "Polarion MCP", IsEnabled = false, FontWeight = FontWeights.SemiBold });
        foreach (var c in vm.Tray.Connections)
        {
            menu.Items.Add(new MenuItem { Header = (c.Ok ? "● " : "○ ") + c.Text, IsEnabled = false });
        }

        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Open manager", ShowMain));
        if (vm.Tray.HasOpenApprovals)
        {
            menu.Items.Add(Item(vm.Tray.ShowApprovalText, vm.Approvals.Refresh));
        }

        menu.Items.Add(Item("Stop all server instances", () => vm.Tray.StopAllCommand.Execute(null)));
        var autostart = new MenuItem { Header = "Start with Windows", IsCheckable = true, IsChecked = vm.Tray.Autostart };
        autostart.Click += (_, _) => vm.Tray.Autostart = autostart.IsChecked;
        menu.Items.Add(autostart);
        menu.Items.Add(new Separator());
        menu.Items.Add(_updateStatus.Length > 0 && _updater?.Available is { } available
            ? Item(_updateStatus + "…", () => _ = OfferUpdateAsync(available))
            : Item("Check for updates", () => _ = CheckForUpdatesAsync(interactive: true)));
        menu.Items.Add(new MenuItem { Header = $"Version {Updater.CurrentVersion}", IsEnabled = false });
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Exit", ExitApp));
    }

    private static MenuItem Item(string header, Action action)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => action();
        return item;
    }

    internal void ExitApp()
    {
        _ticker?.Stop();
        _approval?.CloseForExit();
        _main?.CloseForExit();
        _tray?.Dispose();
        Shutdown(0);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _host?.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }

        _instance?.Dispose();
        base.OnExit(e);
    }
}
