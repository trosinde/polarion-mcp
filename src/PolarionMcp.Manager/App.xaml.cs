using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PolarionMcp.Core;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Manager.Core.Ipc;
using PolarionMcp.Manager.Core.Services;
using PolarionMcp.Manager.Core.ViewModels;
using PolarionMcp.Manager.Platform;
using PolarionMcp.Manager.Tray;

namespace PolarionMcp.Manager;

/// <summary>
/// The tray app: one instance per user, hosts the approval pipe, keeps running in the tray when the
/// main window is closed (spec manager-app).
/// </summary>
public partial class App : Application
{
    private SingleInstance? _instance;
    private ManagerHost? _host;
    private TrayIcon? _tray;
    private TrayMenuWindow? _menu;
    private DateTime _lastReminderCheck = DateTime.MinValue;
    private MainWindow? _main;
    private ApprovalWindow? _approval;
    private DispatcherTimer? _ticker;
    private DispatcherTimer? _updateTimer;
    private Updater? _updater;

    /// <summary>How often the running Manager checks for updates after the check at start (spec packaging, "Update check").</summary>
    internal static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromHours(6);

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
        _updater = new Updater();
        var setup = new ClientSetupService(Path.Combine(AppContext.BaseDirectory, "polarion-mcp.exe"), ClientLocations.ForCurrentUser())
        {
            IsInstalled = _updater.IsInstalled,
        };
        var ctx = new ManagerContext(paths, store, new PolarionClientFactory(), _host, setup,
            new RegistryAutostart(exe), new WindowsShell(), new WpfDispatcher(Dispatcher));
        ViewModel = new MainViewModel(ctx);

        _host.ShowRequested += (_, _) => Dispatcher.BeginInvoke(ShowMain);
        ViewModel.Approvals.VisibilityRequested += (_, show) => ShowApproval(show);
        _host.Start();
        ViewModel.Load();
        ViewModel.FooterVersionClicked += (_, _) => OnFooterVersion();
        SetFooter(_updater.IsInstalled ? "Check for updates" : "Portable");
        CreateTray();

        _ticker = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _ticker.Tick += (_, _) =>
        {
            ViewModel.Approvals.Tick();
            if (DateTime.Now - _lastReminderCheck > TimeSpan.FromHours(1))
            {
                CheckReminders();
            }
        };
        _ticker.Start();

        if (!e.Args.Contains("--tray"))
        {
            ShowMain();
        }

        _ = CheckForUpdatesAsync(interactive: false);
        if (_updater.IsInstalled)
        {
            _updateTimer = new DispatcherTimer { Interval = UpdateCheckInterval };
            _updateTimer.Tick += (_, _) => _ = CheckForUpdatesAsync(interactive: false);
            _updateTimer.Start();
        }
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
            SetFooter(available is null ? "up to date" : $"Update to {available} available");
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
            SetFooter("Updates: error");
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

    /// <summary>Version and update state in the footer of the main window, as in the other MCP servers of the family.</summary>
    private void SetFooter(string state)
    {
        if (ViewModel is not null)
        {
            ViewModel.FooterVersion = $"v{Updater.CurrentVersion} · {state}";
        }
    }

    private void OnFooterVersion() =>
        _ = _updater?.Available is { } available ? OfferUpdateAsync(available) : CheckForUpdatesAsync(interactive: true);

    private void CreateTray()
    {
        var vm = ViewModel!;
        _tray = new TrayIcon();
        _tray.OpenRequested += (_, _) => ShowMain();
        _tray.MenuRequested += (_, _) => ShowMenu();
        _tray.BalloonClicked += (_, _) =>
        {
            ShowMain();
            vm.Page = Page.Connections;
        };
        _menu = new TrayMenuWindow { DataContext = vm.Tray };
        _menu.CommandChosen += (_, c) => OnTrayCommand(c);
        _menu.ConnectionChosen += (_, name) =>
        {
            ShowMain();
            vm.ShowConnection(name);
        };
        vm.Tray.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName is nameof(TrayViewModel.Tooltip) or nameof(TrayViewModel.OverallLevel)
                or nameof(TrayViewModel.IsStopped) or nameof(TrayViewModel.OpenApprovals))
            {
                UpdateTrayIcon();
            }
        };
        vm.Tray.Refresh();
        UpdateTrayIcon();
    }

    private void UpdateTrayIcon()
    {
        if (ViewModel is { } vm && _tray is not null)
        {
            _tray.SetStatus(TrayIcon.StateOf(vm.Tray), vm.Tray.Tooltip);
        }
    }

    private void ShowMenu()
    {
        ViewModel?.Tray.Refresh();
        _menu?.ShowAtCursor();
    }

    private void OnTrayCommand(TrayCommand command)
    {
        var vm = ViewModel!;
        switch (command)
        {
            case TrayCommand.Open:
                ShowMain();
                break;
            case TrayCommand.Approvals:
                if (vm.Tray.HasOpenApprovals)
                {
                    vm.Approvals.Refresh();
                }
                else
                {
                    ShowMain();
                    vm.Page = Page.Log;
                }

                break;
            case TrayCommand.StopResume:
                vm.Tray.StopAllCommand.Execute(null);
                break;
            case TrayCommand.ToggleAutostart:
                vm.Tray.Autostart = !vm.Tray.Autostart;
                break;
            case TrayCommand.Exit:
                ExitApp();
                break;
        }
    }

    /// <summary>Once per day and connection: a balloon when its token expires soon or has expired (spec manager-app).</summary>
    private void CheckReminders()
    {
        _lastReminderCheck = DateTime.Now;
        if (ViewModel is null || _tray is null)
        {
            return;
        }

        var due = ViewModel.Tray.DueReminders();
        if (due.Count > 0)
        {
            _tray.ShowBalloon("Renew token", string.Join("\n", due), warning: true);
        }
    }

    internal void ExitApp()
    {
        _ticker?.Stop();
        _updateTimer?.Stop();
        _approval?.CloseForExit();
        _main?.CloseForExit();
        _menu?.Close();
        _tray?.Dispose();
        _tray = null;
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
