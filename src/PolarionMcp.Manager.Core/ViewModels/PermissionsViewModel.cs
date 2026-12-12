using System.Collections.ObjectModel;
using PolarionMcp.Core.Permissions;
using PolarionMcp.Core.Tools;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>A level of permissions.json: global, one connection or one project.</summary>
public sealed record PermissionScope(string Text, string? Connection, string? Project)
{
    public static readonly PermissionScope Global = new("Global", null, null);

    public bool IsGlobal => Connection is null;

    public override string ToString() => Text;
}

/// <summary>A choice in a mode drop-down: null = inherit.</summary>
public sealed record ModeOption(PermissionMode? Mode, string Text)
{
    public override string ToString() => Text;
}

/// <summary>One group or tool row of the permissions table.</summary>
public sealed class PermissionRow : ObservableObject
{
    private readonly Action<PermissionRow> _changed;
    private ModeOption _selected;
    private string _effective = "";
    private PermissionMode _inherited;

    public PermissionRow(string name, string text, ToolGroup group, bool isGroup, bool editable, string note, Action<PermissionRow> changed)
    {
        Name = name;
        Text = text;
        Group = group;
        IsGroup = isGroup;
        Editable = editable;
        Note = note;
        _changed = changed;
        _selected = new ModeOption(null, "");
    }

    /// <summary>Tool name, or the group name for a group row.</summary>
    public string Name { get; }

    public string Text { get; }

    public ToolGroup Group { get; }

    public bool IsGroup { get; }

    public bool Editable { get; }

    /// <summary>"always allowed" for System, "phase 2" for groups not available yet.</summary>
    public string Note { get; }

    public ObservableCollection<ModeOption> Options { get; } = [];

    public ModeOption Selected
    {
        get => _selected;
        set
        {
            if (value is not null && Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(IsInherited));
                OnPropertyChanged(nameof(CanReset));
                RaiseSegments();
                _changed(this);
            }
        }
    }

    /// <summary>No own value at this level: the view shows the row faded.</summary>
    public bool IsInherited => Selected.Mode is null;

    public bool CanReset => Editable && !IsInherited;

    /// <summary>The mode that applies at this level: its own value, otherwise the inherited one.</summary>
    public PermissionMode Current => Selected.Mode ?? _inherited;

    /// <summary>Segment "Allowed" of the mode switch (as in the AzDO MCP Manager); checking it sets an own value.</summary>
    public bool IsAllowed
    {
        get => Current == PermissionMode.Allowed;
        set => Choose(value, PermissionMode.Allowed);
    }

    /// <summary>Segment "Ask" of the mode switch.</summary>
    public bool IsAsk
    {
        get => Current == PermissionMode.Ask;
        set => Choose(value, PermissionMode.Ask);
    }

    /// <summary>Segment "Blocked" of the mode switch.</summary>
    public bool IsBlocked
    {
        get => Current == PermissionMode.Blocked;
        set => Choose(value, PermissionMode.Blocked);
    }

    private void Choose(bool chosen, PermissionMode mode)
    {
        if (chosen && Editable && Selected.Mode != mode && Options.FirstOrDefault(o => o.Mode == mode) is { } option)
        {
            Selected = option;
        }
    }

    private void RaiseSegments()
    {
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(IsAllowed));
        OnPropertyChanged(nameof(IsAsk));
        OnPropertyChanged(nameof(IsBlocked));
    }

    public PermissionMode Inherited => _inherited;

    public string Effective
    {
        get => _effective;
        private set => Set(ref _effective, value);
    }

    internal void Show(PermissionMode? own, PermissionMode inherited, string effective)
    {
        _inherited = inherited;
        Options.Clear();
        Options.Add(new ModeOption(null, $"Inherited ({inherited})"));
        foreach (var m in Enum.GetValues<PermissionMode>())
        {
            Options.Add(new ModeOption(m, m.ToString()));
        }

        _selected = Options.First(o => o.Mode == own);
        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(IsInherited));
        OnPropertyChanged(nameof(CanReset));
        RaiseSegments();
        Effective = effective;
    }
}

/// <summary>View 4 "Tools &amp; permissions" (spec manager-app, "Permissions in the Manager").</summary>
public sealed class PermissionsViewModel : ObservableObject
{
    private static readonly ToolGroup[] LaterGroups = [ToolGroup.ReadHistory, ToolGroup.WriteRequirements];

    private readonly ManagerContext _ctx;
    private PermissionScope _scope = PermissionScope.Global;
    private string _message = "";
    private bool _loading;

    public PermissionsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        ResetCommand = new RelayCommand(o => { if (o is PermissionRow { CanReset: true } r) { r.Selected = r.Options[0]; } });
    }

    public ObservableCollection<PermissionScope> Scopes { get; } = [];

    public ObservableCollection<PermissionRow> Rows { get; } = [];

    public RelayCommand ResetCommand { get; }

    public PermissionScope Scope
    {
        get => _scope;
        set
        {
            if (value is not null && Set(ref _scope, value))
            {
                Show();
            }
        }
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    public void Load()
    {
        var keep = Scope;
        Scopes.Clear();
        Scopes.Add(PermissionScope.Global);
        foreach (var c in _ctx.Store.Connections)
        {
            Scopes.Add(new PermissionScope(c.ShortName, c.ShortName, null));
            foreach (var p in c.Projects.Where(p => p.IsOffered))
            {
                Scopes.Add(new PermissionScope($"{c.ShortName} / {p.Id}", c.ShortName, p.Id));
            }
        }

        _scope = Scopes.FirstOrDefault(s => s == keep) ?? PermissionScope.Global;
        OnPropertyChanged(nameof(Scope));
        Message = string.Join(Environment.NewLine, _ctx.Permissions.Warnings);
        Show();
    }

    private void Show()
    {
        _loading = true;
        try
        {
            Rows.Clear();
            foreach (var group in Enum.GetValues<ToolGroup>())
            {
                var later = LaterGroups.Contains(group);
                var note = group == ToolGroup.System ? "always allowed" : later ? "phase 2" : "";
                var editable = group != ToolGroup.System && !later;
                Rows.Add(new PermissionRow(group.ToString(), group.Display(), group, isGroup: true, editable, note, Changed));
                foreach (var tool in ToolCatalog.All.Where(t => t.Group == group))
                {
                    Rows.Add(new PermissionRow(tool.Name, tool.Name, group, isGroup: false, editable, note, Changed));
                }
            }

            Recalculate();
        }
        finally
        {
            _loading = false;
        }
    }

    private void Recalculate()
    {
        var s = _ctx.Permissions.Get();
        var connection = Scope.Connection is { } cn ? _ctx.Store.Find(cn) : null;
        var project = Scope.Project is { } pn ? connection?.FindProject(pn) : null;
        var level = Level(s, Scope, create: false);
        foreach (var row in Rows)
        {
            PermissionMode? own = null;
            if (level is not null && row.Editable)
            {
                own = row.IsGroup
                    ? level.Groups.TryGetValue(row.Group, out var g) ? g : null
                    : level.Tools.TryGetValue(row.Name, out var t) ? t : null;
            }

            var inherited = Inherited(s, row);
            string effective;
            if (row.Group == ToolGroup.System)
            {
                effective = "Allowed";
            }
            else if (!row.Editable)
            {
                effective = "not available yet";
            }
            else
            {
                var tool = row.IsGroup ? "\0group" : row.Name;
                var e = PermissionResolver.Effective(s, tool, row.Group, connection, project);
                effective = e.Message is { } m && e.Mode == PermissionMode.Blocked && m != "Tool blocked" ? $"Blocked – {m}" : e.Mode.ToString();
            }

            row.Show(own, inherited, effective);
        }
    }

    /// <summary>The mode the row would have at this level without its own value.</summary>
    private PermissionMode Inherited(PermissionSettings s, PermissionRow row)
    {
        var copy = new PermissionSettings
        {
            Global = Copy(s.Global),
            Connections = new(s.Connections.ToDictionary(kv => kv.Key, kv => Copy(kv.Value)), StringComparer.OrdinalIgnoreCase),
            Projects = new(s.Projects.ToDictionary(kv => kv.Key, kv => Copy(kv.Value)), StringComparer.OrdinalIgnoreCase),
        };
        var level = Level(copy, Scope, create: false);
        var tool = row.IsGroup ? "\0group" : row.Name;
        if (level is not null)
        {
            if (row.IsGroup)
            {
                level.Groups.Remove(row.Group);
            }
            else
            {
                level.Tools.Remove(row.Name);
            }
        }

        return PermissionResolver.FromHierarchy(copy, tool, row.Group, Scope.Connection, Scope.Project);
    }

    private void Changed(PermissionRow row)
    {
        if (_loading)
        {
            return;
        }

        var s = _ctx.Permissions.Get();
        var level = Level(s, Scope, create: true)!;
        var mode = row.Selected.Mode;
        if (row.IsGroup)
        {
            if (mode is { } m)
            {
                level.Groups[row.Group] = m;
            }
            else
            {
                level.Groups.Remove(row.Group);
            }
        }
        else if (mode is { } m)
        {
            level.Tools[row.Name] = m;
        }
        else
        {
            level.Tools.Remove(row.Name);
        }

        if (!Scope.IsGlobal && level.IsEmpty)
        {
            if (Scope.Project is { } p)
            {
                s.Projects.Remove(PermissionSettings.ProjectKey(Scope.Connection!, p));
            }
            else
            {
                s.Connections.Remove(Scope.Connection!);
            }
        }

        _ctx.Permissions.Save(s);
        Message = mode is null
            ? $"{row.Text} at {Scope.Text}: override removed."
            : $"{row.Text} at {Scope.Text}: {mode}.";
        _loading = true;
        try
        {
            Recalculate();
        }
        finally
        {
            _loading = false;
        }

        _ctx.NotifyDataChanged();
    }

    private static LevelModes? Level(PermissionSettings s, PermissionScope scope, bool create)
    {
        if (scope.IsGlobal)
        {
            return s.Global;
        }

        var dict = scope.Project is null ? s.Connections : s.Projects;
        var key = scope.Project is { } p ? PermissionSettings.ProjectKey(scope.Connection!, p) : scope.Connection!;
        if (!dict.TryGetValue(key, out var level) && create)
        {
            level = new LevelModes();
            dict[key] = level;
        }

        return level;
    }

    private static LevelModes Copy(LevelModes l) => new()
    {
        Groups = new(l.Groups),
        Tools = new(l.Tools, StringComparer.OrdinalIgnoreCase),
    };
}
