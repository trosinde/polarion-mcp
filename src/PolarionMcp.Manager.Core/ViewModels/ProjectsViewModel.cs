using System.Collections.ObjectModel;
using System.Globalization;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Detection;
using PolarionMcp.Core.Tools;
using PolarionMcp.Manager.Core.Mvvm;

namespace PolarionMcp.Manager.Core.ViewModels;

/// <summary>One work item type of a project with the requirement check box.</summary>
public sealed class TypeItem(NamedValue type, bool isRequirement) : ObservableObject
{
    private bool _isRequirement = isRequirement;

    public string Id => type.Id;

    public string Text => type.Name.Length > 0 && type.Name != type.Id ? $"{type.Id} ({type.Name})" : type.Id;

    public bool IsRequirement
    {
        get => _isRequirement;
        set => Set(ref _isRequirement, value);
    }
}

/// <summary>One project row of the list on the left.</summary>
public sealed class ProjectItem : ObservableObject
{
    private readonly Action<ProjectItem, bool> _visibilityChanged;
    private bool _visible;

    public ProjectItem(string connection, ProjectSettings project, Action<ProjectItem, bool> visibilityChanged)
    {
        Connection = connection;
        Id = project.Id;
        Name = project.Name;
        _visible = project.Visible;
        Access = project.Read == Right.No ? "No read access" : $"Read {project.Read.Display()}, write {project.Write.Display()}";
        _visibilityChanged = visibilityChanged;
    }

    public string Connection { get; }

    public string Id { get; }

    public string Name { get; }

    public string Key => $"{Connection}/{Id}";

    public string Access { get; }

    public bool Visible
    {
        get => _visible;
        set
        {
            if (Set(ref _visible, value))
            {
                _visibilityChanged(this, value);
            }
        }
    }
}

/// <summary>View 3 "Projects &amp; fields" (spec manager-app, "Projects in the Manager").</summary>
public sealed class ProjectsViewModel : ObservableObject
{
    private readonly ManagerContext _ctx;
    private ProjectItem? _selected;
    private string _linkRoles = "";
    private string _source = "";
    private string _detected = "";
    private string _message = "";
    private string? _fieldType;
    private string _fieldSource = "";

    public ProjectsViewModel(ManagerContext ctx)
    {
        _ctx = ctx;
        SaveTypesCommand = new RelayCommand(SaveTypes, () => Selected is not null && Types.Count > 0);
        AutoTypesCommand = new RelayCommand(AutoTypes, () => Selected is not null && Types.Count > 0);
        ReadFieldsCommand = new AsyncCommand(ReadFieldsAsync, () => Selected is not null && FieldType is not null);
        ReadFieldsCommand.Failed += (_, ex) => Message = ex is HttpRequestException or TaskCanceledException ? "Server unreachable" : ex.Message;
    }

    public ObservableCollection<ProjectItem> Items { get; } = [];

    public ObservableCollection<TypeItem> Types { get; } = [];

    public ObservableCollection<FieldInfo> Fields { get; } = [];

    public ProjectItem? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                ShowDetails();
            }
        }
    }

    public string LinkRoles
    {
        get => _linkRoles;
        private set => Set(ref _linkRoles, value);
    }

    public string Source
    {
        get => _source;
        private set => Set(ref _source, value);
    }

    public string Detected
    {
        get => _detected;
        private set => Set(ref _detected, value);
    }

    public string Message
    {
        get => _message;
        private set => Set(ref _message, value);
    }

    /// <summary>The requirement type whose fields are read on request.</summary>
    public string? FieldType
    {
        get => _fieldType;
        set
        {
            if (Set(ref _fieldType, value))
            {
                Fields.Clear();
                FieldSource = "";
                ReadFieldsCommand.Refresh();
            }
        }
    }

    public ObservableCollection<string> RequirementTypes { get; } = [];

    public string FieldSource
    {
        get => _fieldSource;
        private set => Set(ref _fieldSource, value);
    }

    public RelayCommand SaveTypesCommand { get; }

    public RelayCommand AutoTypesCommand { get; }

    public AsyncCommand ReadFieldsCommand { get; }

    public void Load()
    {
        var keep = Selected?.Key;
        Items.Clear();
        foreach (var c in _ctx.Store.Connections)
        {
            foreach (var p in c.Projects.Where(p => p.Read != Right.No))
            {
                Items.Add(new ProjectItem(c.ShortName, p, SetVisible));
            }
        }

        _selected = null;
        Selected = Items.FirstOrDefault(i => i.Key == keep) ?? Items.FirstOrDefault();
        if (Selected is null)
        {
            ShowDetails();
        }
    }

    private ProjectSettings? Current =>
        Selected is { } s ? _ctx.Store.Find(s.Connection)?.FindProject(s.Id) : null;

    private void ShowDetails()
    {
        Types.Clear();
        RequirementTypes.Clear();
        Fields.Clear();
        Message = "";
        FieldSource = "";
        var p = Current;
        if (p is null)
        {
            LinkRoles = Source = Detected = "";
            _fieldType = null;
            OnPropertyChanged(nameof(FieldType));
            Refresh();
            return;
        }

        foreach (var t in p.WorkItemTypes ?? [])
        {
            Types.Add(new TypeItem(t, p.RequirementTypeIds.Contains(t.Id, StringComparer.Ordinal)));
        }

        foreach (var id in p.RequirementTypeIds)
        {
            RequirementTypes.Add(id);
        }

        if (p.WorkItemTypes is null)
        {
            Message = "Work item types not detected yet – test the connection.";
        }

        OnPropertyChanged(nameof(WriteEnabled));
        OnPropertyChanged(nameof(WriteText));
        LinkRoles = p.LinkRoles is { Count: > 0 } roles ? string.Join(", ", roles.Select(r => r.Id)) : "not reported by the instance";
        Source = p.RequirementTypesSource == MappingSource.Manual ? "manual" : "automatic";
        Detected = p.TypesDetectedAt is { } at ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "";
        _fieldType = RequirementTypes.FirstOrDefault();
        OnPropertyChanged(nameof(FieldType));
        Refresh();
    }

    /// <summary>The write switch of the selected project (spec write-fields, "Write switch").</summary>
    public bool WriteEnabled
    {
        get => Current?.WriteEnabled ?? false;
        set
        {
            if (Selected is not { } item || Current is null || Current.WriteEnabled == value)
            {
                return;
            }

            Update(item, p => p.WriteEnabled = value);
            OnPropertyChanged();
            OnPropertyChanged(nameof(WriteText));
            Message = value
                ? $"Writing in {item.Id} is on: write tools follow their permission (default Ask)."
                : $"Writing in {item.Id} is off: write tools are blocked there.";
        }
    }

    public string WriteText => Current is not { } p ? "" : p.Write == Right.No
        ? "The token has no write access in this project."
        : p.WriteEnabled
            ? "The AI may change field values and links here – with your approval unless you allow it in Tools & permissions."
            : "Off: the AI can only read this project.";

    private void SetVisible(ProjectItem item, bool visible)
    {
        Update(item, p => p.Visible = visible);
        Message = visible ? $"{item.Id} is visible to the AI." : $"{item.Id} is hidden from the AI.";
    }

    private void SaveTypes()
    {
        var chosen = Types.Where(t => t.IsRequirement).Select(t => t.Id).ToList();
        if (chosen.Count == 0)
        {
            Message = "Choose at least one requirement type.";
            return;
        }

        Update(Selected!, p =>
        {
            p.RequirementTypes = chosen;
            p.RequirementTypesSource = MappingSource.Manual;
        });
        ShowDetails();
        Message = "Requirement types saved (manual).";
    }

    private void AutoTypes()
    {
        Update(Selected!, p =>
        {
            p.RequirementTypesSource = MappingSource.Auto;
            p.RequirementTypes = RequirementMapping.Auto(p.WorkItemTypes ?? []);
        });
        ShowDetails();
        Message = "Requirement types chosen automatically.";
    }

    private async Task ReadFieldsAsync()
    {
        var item = Selected!;
        var type = FieldType!;
        Message = "Reading fields …";
        var connection = _ctx.Store.Find(item.Connection)!;
        var client = _ctx.Clients.Create(connection, _ctx.Store.ReadToken(connection));
        var list = await FieldCatalog.ReadAsync(client, connection, item.Id, type, withValues: false, CancellationToken.None);
        Fields.Clear();
        foreach (var f in list.Fields)
        {
            Fields.Add(f);
        }

        FieldSource = list.Source;
        Message = $"{list.Fields.Count} fields of {type}.";
    }

    private void Update(ProjectItem item, Action<ProjectSettings> change)
    {
        _ctx.Store.Update(doc => change(ConnectionStore.Require(doc, item.Connection).FindProject(item.Id)!));
        _ctx.NotifyDataChanged();
    }

    private void Refresh()
    {
        SaveTypesCommand.Refresh();
        AutoTypesCommand.Refresh();
        ReadFieldsCommand.Refresh();
    }
}
