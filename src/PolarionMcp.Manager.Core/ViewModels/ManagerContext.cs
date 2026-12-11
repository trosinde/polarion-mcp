using PolarionMcp.Core;
using PolarionMcp.Core.Audit;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Polarion;
using PolarionMcp.Core.Tools;
using PolarionMcp.Manager.Core.Ipc;
using PolarionMcp.Manager.Core.Mvvm;
using PolarionMcp.Manager.Core.Services;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>Everything the view models use; the WPF app and the tests build one each.</summary>
public sealed class ManagerContext
{
    public ManagerContext(
        AppPaths paths,
        ConnectionStore store,
        IPolarionClientFactory clients,
        ManagerHost host,
        ClientSetupService clientSetup,
        IAutostart autostart,
        IShell shell,
        IUiDispatcher? ui = null,
        TimeProvider? time = null)
    {
        Paths = paths;
        Store = store;
        Clients = clients;
        Host = host;
        ClientSetup = clientSetup;
        Autostart = autostart;
        Shell = shell;
        Ui = ui ?? InlineDispatcher.Instance;
        Time = time ?? TimeProvider.System;
        Connections = new ConnectionService(store, clients, Time);
        Permissions = new PermissionStore(paths);
        Audit = new AuditLog(paths, Time);
        Undo = new UndoService(store, clients, new WriteJournal(paths, store.Protector, Time), Audit, Time);
    }

    /// <summary>Undo of write jobs from the log (spec write-fields, "Undo").</summary>
    public UndoService Undo { get; }

    public AppPaths Paths { get; }

    public ConnectionStore Store { get; }

    public IPolarionClientFactory Clients { get; }

    public ConnectionService Connections { get; }

    public PermissionStore Permissions { get; }

    public AuditLog Audit { get; }

    public ManagerHost Host { get; }

    public ClientSetupService ClientSetup { get; }

    public IAutostart Autostart { get; }

    public IShell Shell { get; }

    public IUiDispatcher Ui { get; }

    public TimeProvider Time { get; }

    public DateOnly Today => DateOnly.FromDateTime(Time.GetLocalNow().DateTime);

    /// <summary>Raised after the Manager changed connections, projects or permissions, so views refresh.</summary>
    public event EventHandler? DataChanged;

    public void NotifyDataChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

    /// <summary>The text shown for an expiry level; the views colour it.</summary>
    public static string LevelName(ExpiryLevel level) => level.ToString();
}
