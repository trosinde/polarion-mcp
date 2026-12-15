using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Ipc;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Manager;
using PolarionMcp.Manager.Core.Ipc;
using PolarionMcp.Manager.Core.Services;
using PolarionMcp.Manager.Core.ViewModels;
using PolarionMcp.Manager.Platform;
using PolarionMcp.Tests;

namespace PolarionMcp.ManagerTests;

/// <summary>
/// Example data for the views: placeholders only (POLARION, PROJ-X, Max Muster). One Manager context
/// with a registered server instance, log records and a set-up client.
/// </summary>
internal sealed class Scene : IAsyncDisposable
{
    public const double ScreenshotWidth = 1344;

    public const double ScreenshotHeight = 820;

    public const string ServerExe = @"C:\Users\max.muster\AppData\Local\PolarionMcp\current\polarion-mcp.exe";

    private Scene(Harness h, InMemoryPipeHub hub, ManagerHost host, ManagerChannel channel, ManagerContext ctx)
    {
        H = h;
        Hub = hub;
        Host = host;
        Channel = channel;
        Context = ctx;
    }

    public Harness H { get; }

    public InMemoryPipeHub Hub { get; }

    public ManagerHost Host { get; }

    public ManagerChannel Channel { get; }

    public ManagerContext Context { get; }

    public RecordingShell Shell => (RecordingShell)Context.Shell;

    /// <summary>Builds the scene on the UI thread (the context posts host events to it).</summary>
    public static async Task<Scene> CreateAsync(bool empty = false)
    {
        var h = new Harness();
        h.Polarion.Projects.Clear();
        h.Polarion.Projects.AddRange([("PROJ-X", "Project X"), ("PROJ-Y", "Project Y")]);
        if (!empty)
        {
            h.AddConnection("POLARION", "PROJ-X", "PROJ-Y");
            var today = DateOnly.FromDateTime(DateTime.Today);
            h.EditConnection("POLARION", c =>
            {
                c.TokenExpires = today.AddDays(75);
                c.Detection!.Version = "2404";
            });
            h.EditProject("POLARION", "PROJ-X", p =>
            {
                p.Name = "Project X";
                p.WorkItemTypes = [new("requirement", "Requirement"), new("systemRequirement", "System Requirement"), new("testCase", "Test Case"), new("task", "Task")];
                p.LinkRoles = [new("verifies", "verifies"), new("parent", "has parent"), new("relates_to", "relates to")];
                p.RequirementTypes = ["requirement", "systemRequirement"];
                p.RequirementTypesSource = MappingSource.Auto;
                p.TypesDetectedAt = DateTimeOffset.Now.AddHours(-2);
            });
            h.EditProject("POLARION", "PROJ-Y", p => p.Name = "Project Y");

            // Mixed rights, so the Connections page shows a yellow tile and its drill-down.
            h.EditProject("POLARION", "PROJ-X", p =>
            {
                p.WriteEnabled = true;
                p.Write = Right.Yes;
                p.Links = Right.Yes;
            });
            h.EditProject("POLARION", "PROJ-Y", p =>
            {
                p.WriteEnabled = true;
                p.Write = Right.Unknown;
                p.Links = Right.No;
            });

            var s = new PermissionSettings();
            s.Projects["POLARION/PROJ-X"] = new LevelModes { Tools = { ["polarion_get_links"] = PermissionMode.Ask } };
            h.Permissions.Save(s);

            var now = DateTimeOffset.Now;
            var records = new (int Minutes, string Client, string Tool, string Project, int? Items, long Ms, AuditOutcome Outcome, string Result)[]
            {
                (2, "Claude Code", "polarion_get_links", "PROJ-X", 200, 1100, AuditOutcome.Ok, "OK"),
                (3, "Claude Code", "polarion_get_requirements", "PROJ-X", 200, 1400, AuditOutcome.Ok, "OK"),
                (4, "Claude Code", "polarion_list_requirement_ids", "PROJ-X", 412, 900, AuditOutcome.Ok, "OK · 1 page"),
                (5, "Claude Code", "polarion_list_fields", "PROJ-X", 10, 300, AuditOutcome.Ok, "OK"),
                (38, "OpenCode", "polarion_get_requirements", "PROJ-Y", null, 0, AuditOutcome.Denied, "denied"),
                (95, "Claude Code", "polarion_get_requirements", "PROJ-Y", null, 100, AuditOutcome.Error, "Unknown field “asil”"),
                (130, "Claude Code", "polarion_list_documents", "PROJ-X", 3, 200, AuditOutcome.Ok, "OK"),
            };
            foreach (var r in records)
            {
                h.Audit.Append(new AuditRecord
                {
                    Time = now.AddMinutes(-r.Minutes), Client = r.Client, Tool = r.Tool, Connection = "POLARION", Project = r.Project,
                    Items = r.Items, DurationMs = r.Ms, Outcome = r.Outcome, Result = r.Result,
                });
            }
        }

        var hub = new InMemoryPipeHub();
        var host = new ManagerHost(hub);
        host.Start();
        var clients = Path.Combine(h.Root, "clients");
        Directory.CreateDirectory(clients);
        // The client files live in the test folder; %LOCALAPPDATA% is the placeholder user's, so the page shows
        // %LOCALAPPDATA%\PolarionMcp\current\polarion-mcp.exe.
        var setup = new ClientSetupService(ServerExe, new ClientLocations(clients, Path.Join(clients, "Roaming"), @"C:\Users\max.muster\AppData\Local"));
        if (!empty)
        {
            setup.WriteClaudeDesktop();
        }

        var ctx = new ManagerContext(h.Paths, h.Store, h.Clients, host, setup, new MemoryAutostart(), new RecordingShell(),
            new WpfDispatcher(Dispatcher.CurrentDispatcher));
        var channel = new ManagerChannel(hub, approvalTimeout: TimeSpan.FromMinutes(2), retryInterval: TimeSpan.FromMilliseconds(100));
        if (!empty)
        {
            channel.Start();
            channel.SetClientName("Claude Code");
            await Until(() => host.Instances.Count == 1);
        }

        return new Scene(h, hub, host, channel, ctx);
    }

    public static async Task Until(Func<bool> condition)
    {
        var end = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > end)
            {
                throw new TimeoutException("Condition not met within 10 seconds");
            }

            await Task.Delay(50);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Channel.DisposeAsync();
        await Host.DisposeAsync();
        // Let host events posted during shutdown run before the data folder goes away.
        await Task.Delay(200);
        H.Dispose();
    }
}

/// <summary>Renders the real windows (spec manager-app, user-documentation "Manager screenshot").</summary>
public sealed class ManagerUiTests
{
    private static readonly bool WriteScreenshots = Environment.GetEnvironmentVariable("POLARIONMCP_WRITE_SCREENSHOTS") == "1";

    private static string ImagesFolder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PolarionMcp.slnx")))
        {
            dir = dir.Parent;
        }

        return Path.Combine(dir?.FullName ?? throw new DirectoryNotFoundException("Repository root not found"), "docs", "manual", "images");
    }

    private static void Save(string name, byte[] png)
    {
        Assert.True(png.Length > 1000, $"{name}: empty picture");
        if (WriteScreenshots)
        {
            Directory.CreateDirectory(ImagesFolder());
            File.WriteAllBytes(Path.Combine(ImagesFolder(), name + ".png"), png);
        }
    }

    private static void NoBindingErrors(string what)
    {
        var errors = Wpf.Errors.Take();
        Assert.True(errors.Count == 0, $"{what}: binding errors:\n{string.Join("\n", errors)}");
        lock (Wpf.Unhandled)
        {
            var unhandled = Wpf.Unhandled.ToList();
            Wpf.Unhandled.Clear();
            Assert.True(unhandled.Count == 0, $"{what}: exceptions on the UI thread:\n{string.Join("\n", unhandled)}");
        }
    }

    public static TheoryData<Page> Pages => new(Enum.GetValues<Page>());

    [Theory]
    [MemberData(nameof(Pages))]
    public Task Every_page_renders_without_binding_errors(Page page) => Wpf.RunAsync(async () =>
    {
        await using var scene = await Scene.CreateAsync();
        var vm = new MainViewModel(scene.Context) { DataFolder = @"C:\Users\max.muster\AppData\Local\PolarionMcpData" };
        vm.Load();
        vm.Page = page;
        if (page == Page.Connections)
        {
            vm.Connections.Selected = vm.Connections.Items[0];
        }

        if (page == Page.Projects)
        {
            await vm.Projects.ReadFieldsCommand.ExecuteAsync();
        }

        if (page == Page.Permissions)
        {
            vm.Permissions.Scope = vm.Permissions.Scopes.First(s => s.Project == "PROJ-X");
        }

        Wpf.Errors.Take();
        // Manual screenshots at the size of the AzDO MCP screenshots, so tables and cards are not cut off.
        var window = new MainWindow(vm);
        try
        {
            var png = Wpf.Render(window, size: new Size(Scene.ScreenshotWidth, Scene.ScreenshotHeight));
            NoBindingErrors(page.ToString());
            Save("manager-" + page.ToString().ToLowerInvariant(), png);
        }
        finally
        {
            window.CloseForExit();
        }
    });

    [Fact] // Scenario: Narrow window (spec connections, "Projects of a connection in the Manager")
    public Task Add_project_is_fully_visible_at_the_minimum_window_size() => Wpf.RunAsync(async () =>
    {
        await using var scene = await Scene.CreateAsync();
        var vm = new MainViewModel(scene.Context);
        vm.Load();
        vm.Page = Page.Connections;
        vm.Connections.Selected = vm.Connections.Items[0];
        Wpf.Errors.Take();
        var window = new MainWindow(vm);
        try
        {
            Wpf.Render(window, size: new Size(window.MinWidth, window.MinHeight));
            var button = Descendants(window).OfType<System.Windows.Controls.Button>()
                .Single(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Add project");
            Assert.True(button.IsVisible, "Add project is not visible");
            var bounds = button.TransformToAncestor(window).TransformBounds(new Rect(button.RenderSize));
            var viewer = Ancestors(button).OfType<System.Windows.Controls.ScrollViewer>().First();
            var area = viewer.TransformToAncestor(window).TransformBounds(new Rect(viewer.RenderSize));
            Assert.True(bounds.Right <= area.Right && bounds.Right <= window.ActualWidth, $"Add project cut off: {bounds} in {area}");
            NoBindingErrors("narrow connections");
        }
        finally
        {
            window.CloseForExit();
        }
    });

    [Fact] // Scenario: Drill down into write (spec capability-detection)
    public Task Write_tile_filters_the_project_table() => Wpf.RunAsync(async () =>
    {
        await using var scene = await Scene.CreateAsync();
        var vm = new MainViewModel(scene.Context);
        vm.Load();
        vm.Page = Page.Connections;
        var c = vm.Connections;
        c.Selected = c.Items[0];
        Assert.Equal(ExpiryLevel.Green, c.ReadTile!.Level);
        Assert.Equal(ExpiryLevel.Yellow, c.WriteTile!.Level);
        c.WriteTile.Command!.Execute(c.WriteTile.Filter);
        var row = Assert.Single(c.Projects);
        Assert.Equal("PROJ-Y", row.Id);
        Assert.Equal(ProjectRow.NotTested, row.Reason);
        Wpf.Errors.Take();
        var window = new MainWindow(vm);
        try
        {
            Assert.True(Wpf.Render(window, size: new Size(Scene.ScreenshotWidth, Scene.ScreenshotHeight)).Length > 1000);
            NoBindingErrors("connections filtered");
        }
        finally
        {
            window.CloseForExit();
        }
    });

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var d in Descendants(child))
            {
                yield return d;
            }
        }
    }

    private static IEnumerable<DependencyObject> Ancestors(DependencyObject item)
    {
        for (var p = VisualTreeHelper.GetParent(item); p is not null; p = VisualTreeHelper.GetParent(p))
        {
            yield return p;
        }
    }

    [Fact] // Scenario: Navigation switches the page
    public Task Selecting_a_navigation_entry_switches_the_page() => Wpf.RunAsync(async () =>
    {
        await using var scene = await Scene.CreateAsync(empty: true);
        var vm = new MainViewModel(scene.Context);
        vm.Load();
        Wpf.Errors.Take();
        var window = new MainWindow(vm);
        try
        {
            Wpf.Render(window);
            var nav = Assert.IsType<System.Windows.Controls.ListBox>(window.FindName("Nav"));
            Assert.Equal(vm.NavItems.Count, nav.Items.Count);
            foreach (var item in vm.NavItems.Reverse())
            {
                // Through the binding, as a click does: the selection must reach the view model.
                nav.SelectedItem = item;
                Assert.Equal(item.Page, vm.Page);
            }

            nav.SelectedItem = vm.NavItems.First(n => n.Page == Page.Connections);
            Assert.Equal(Page.Connections, vm.Page);
            Assert.True(vm.Connections.IsNew);
            Assert.True(vm.Connections.NewCommand.CanExecute(null));
            vm.Page = Page.Log;
            Assert.Equal(Page.Log, ((NavItem)nav.SelectedItem).Page);
            NoBindingErrors("navigation");
        }
        finally
        {
            window.CloseForExit();
        }
    });

    [Fact] // Scenario: Two requests (window)
    public Task Approval_window_renders_the_request() => Wpf.RunAsync(async () =>
    {
        await using var scene = await Scene.CreateAsync();
        var vm = new MainViewModel(scene.Context);
        vm.Load();
        ApprovalWindow? window = null;
        vm.Approvals.VisibilityRequested += (_, show) =>
        {
            if (show && window is null)
            {
                window = new ApprovalWindow(vm.Approvals);
            }
        };
        var request = new ApprovalRequest
        {
            Client = "Claude Code",
            Tool = "polarion_get_links",
            Connection = "POLARION",
            Project = "PROJ-X",
            Title = "Claude Code wants to read links in PROJ-X",
            Summary = "read the links of 40 requirements",
            CreatedAt = DateTimeOffset.UtcNow,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2),
        };
        var pending = scene.Channel.RequestApprovalAsync(request, CancellationToken.None);
        await Scene.Until(() => window is not null && vm.Approvals.HasRequest);
        Assert.Equal("polarion_get_links is set to Ask for PROJ-X", vm.Approvals.WhyAsked);
        Assert.Equal(1, vm.Tray.OpenApprovals);
        Assert.Equal("Open approvals (1)", vm.Tray.PendingMenuText);

        Wpf.Errors.Take();
        var png = Wpf.Render(window!);
        NoBindingErrors("approval window");
        Save("manager-approval", png);

        await vm.Approvals.AllowCommand.ExecuteAsync();
        Assert.Equal(ApprovalOutcome.Approved, await pending);
        window!.CloseForExit();
    });

    [Fact]
    public Task Dark_theme_renders() => Wpf.RunAsync(async () =>
    {
        await using var scene = await Scene.CreateAsync();
        var vm = new MainViewModel(scene.Context);
        vm.Load();
        Theme.Apply(Application.Current, dark: true);
        try
        {
            Wpf.Errors.Take();
            var window = new MainWindow(vm);
            var png = Wpf.Render(window);
            NoBindingErrors("dark");
            Assert.True(png.Length > 1000);
            window.CloseForExit();
        }
        finally
        {
            Theme.Apply(Application.Current, dark: false);
        }
    });
}

/// <summary>Single instance and autostart on the real Windows APIs; one class, so nothing runs in parallel.</summary>
public sealed class ManagerPlatformTests
{
    private static string ManagerExe()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "PolarionMcp.slnx")))
        {
            dir = dir.Parent;
        }

        var exe = Path.Combine(dir!.FullName, "src", "PolarionMcp.Manager", "bin", "Release", "net10.0-windows", "PolarionMcp.Manager.exe");
        Assert.True(File.Exists(exe), $"{exe} not built");
        return exe;
    }

    [Fact] // Scenario: Started twice
    public async Task Second_process_signals_the_first_and_exits_with_0()
    {
        var ct = TestContext.Current.CancellationToken;
        var data = Path.Combine(Path.GetTempPath(), "polarion-mcp-tests", Guid.NewGuid().ToString("N"));
        var pipe = "PolarionMcp-test-" + Guid.NewGuid().ToString("N");
        System.Diagnostics.Process Start()
        {
            var info = new System.Diagnostics.ProcessStartInfo(ManagerExe(), "--tray") { UseShellExecute = false };
            info.Environment["POLARIONMCP_DATA"] = data;
            info.Environment["POLARIONMCP_PIPE"] = pipe;
            return System.Diagnostics.Process.Start(info)!;
        }

        using var first = Start();
        try
        {
            // Running once its pipe accepts connections.
            var transport = new NamedPipeClientTransport(pipe);
            var end = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                await using var probe = await transport.ConnectAsync(TimeSpan.FromMilliseconds(500), ct);
                if (probe is not null)
                {
                    break;
                }

                Assert.False(first.HasExited, $"first Manager exited with {(first.HasExited ? first.ExitCode : 0)}");
                Assert.True(DateTime.UtcNow < end, "first Manager did not open its pipe");
            }

            using var second = Start();
            await second.WaitForExitAsync(ct).WaitAsync(TimeSpan.FromSeconds(30), ct);
            Assert.Equal(0, second.ExitCode);
            Assert.False(first.HasExited);
        }
        finally
        {
            if (!first.HasExited)
            {
                first.Kill();
            }

            try
            {
                Directory.Delete(data, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task Mutex_is_taken_once_and_show_reaches_the_host()
    {
        // The mutex belongs to the thread that took it: no await while it is held.
        using (var first = SingleInstance.TryAcquire())
        {
            Assert.NotNull(first);
            SingleInstance? second = null;
            var other = new Thread(() => second = SingleInstance.TryAcquire());
            other.Start();
            other.Join();
            Assert.Null(second);
        }

        var pipe = "PolarionMcp-test-" + Guid.NewGuid().ToString("N");
        await using var host = new ManagerHost(new NamedPipeServerTransport(pipe));
        var shown = new TaskCompletionSource();
        host.ShowRequested += (_, _) => shown.TrySetResult();
        host.Start();
        await SingleInstance.SignalShowAsync(pipe);
        await shown.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    [Fact] // Scenario: Switched on
    public void Start_with_windows_writes_only_the_run_value()
    {
        var name = "PolarionMcpManagerTest" + Guid.NewGuid().ToString("N")[..8];
        var autostart = new RegistryAutostart(@"C:\Users\max.muster\AppData\Local\PolarionMcp\PolarionMcp.Manager.exe", name);
        try
        {
            Assert.False(autostart.IsEnabled);
            autostart.SetEnabled(true);
            Assert.True(autostart.IsEnabled);
            using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RegistryAutostart.RunKey)!)
            {
                Assert.Equal(@"""C:\Users\max.muster\AppData\Local\PolarionMcp\PolarionMcp.Manager.exe"" --tray", key.GetValue(name));
            }

            autostart.SetEnabled(false);
            Assert.False(autostart.IsEnabled);
        }
        finally
        {
            autostart.SetEnabled(false);
        }
    }
}
