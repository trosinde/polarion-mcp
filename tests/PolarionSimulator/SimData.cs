using System.Globalization;

namespace PolarionSimulator;

public sealed record SimOption(string Id, string Name);

public sealed record SimField(string Id, string Label, string Kind, bool Custom, string? EnumName = null);

public sealed record SimLink(string Role, string Project, string Id);

public sealed class SimWorkItem(string project, string id, string type)
{
    public string Project { get; } = project;

    public string Id { get; } = id;

    public string Type { get; } = type;

    public string Title { get; set; } = "";

    public string Status { get; set; } = "draft";

    public string Priority { get; set; } = "medium";

    public DateTimeOffset Created { get; set; }

    public DateTimeOffset Updated { get; set; }

    public string Author { get; set; } = "mmuster";

    /// <summary>Rich text (text/html).</summary>
    public string Description { get; set; } = "";

    /// <summary>Custom field values (string, bool or enum ID).</summary>
    public Dictionary<string, object> Custom { get; } = [];

    /// <summary>Outgoing links.</summary>
    public List<SimLink> Links { get; } = [];
}

public sealed record SimDocument(string Space, string Id, string Title, IReadOnlyList<string> WorkItemIds);

public sealed class SimProject(string id, string name, string prefix)
{
    public string Id { get; } = id;

    public string Name { get; } = name;

    public string Prefix { get; } = prefix;

    public List<SimOption> Types { get; } = [];

    public List<SimField> Fields { get; } = [];

    public Dictionary<string, List<SimOption>> Options { get; } = [];

    /// <summary>Work items in ID order.</summary>
    public List<SimWorkItem> Items { get; } = [];

    public Dictionary<string, SimWorkItem> ById { get; } = new(StringComparer.Ordinal);

    public List<SimDocument> Documents { get; } = [];
}

/// <summary>
/// The simulator's data, generated from a fixed seed (design Decision 5). <c>SIM_LARGE</c> is built on
/// first access so that tests without it do not pay for 10 000 items.
/// </summary>
public sealed class SimData
{
    public const string Small = "SIM_SMALL";
    public const string Medium = "SIM_MEDIUM";
    public const string Large = "SIM_LARGE";
    public const string Hidden = "SIM_HIDDEN";

    /// <summary>Requirements per project (the other work item types come on top).</summary>
    public static readonly IReadOnlyDictionary<string, int> RequirementCounts = new Dictionary<string, int>
    {
        [Small] = 50,
        [Medium] = 2000,
        [Large] = 10_000,
        [Hidden] = 20,
    };

    public static readonly IReadOnlyList<SimOption> LinkRoles =
    [
        new("parent", "has parent"),
        new("verifies", "verifies"),
        new("relates_to", "relates to"),
    ];

    private static readonly DateTimeOffset Start = new(2026, 1, 5, 8, 0, 0, TimeSpan.Zero);

    private static readonly string[] Words =
    [
        "brake", "sensor", "signal", "timeout", "display", "battery", "torque", "calibration", "interface", "voltage",
        "firmware", "logging", "boot", "watchdog", "network", "storage", "alarm", "update", "door", "pressure",
    ];

    private readonly int _seed;
    private readonly Dictionary<string, Lazy<SimProject>> _projects;

    public SimData(int seed)
    {
        _seed = seed;
        _projects = new Dictionary<string, Lazy<SimProject>>(StringComparer.Ordinal)
        {
            [Small] = new(() => Build(Small, "Simulated small project", "SIMS")),
            [Medium] = new(() => Build(Medium, "Simulated medium project", "SIMM")),
            [Large] = new(() => Build(Large, "Simulated large project", "SIML")),
            [Hidden] = new(() => Build(Hidden, "Simulated hidden project", "SIMH")),
        };
    }

    /// <summary>Project IDs in list order (the detection looks at the first projects).</summary>
    public static IReadOnlyList<string> ProjectIds { get; } = [Small, Medium, Large, Hidden];

    public static string NameOf(string project) => project switch
    {
        Small => "Simulated small project",
        Medium => "Simulated medium project",
        Large => "Simulated large project",
        _ => "Simulated hidden project",
    };

    public SimProject? Project(string id) => _projects.TryGetValue(id, out var p) ? p.Value : null;

    private SimProject Build(string id, string name, string prefix)
    {
        // Each project has its own random stream, so building one never shifts another.
        var random = new Random(unchecked((_seed * 397) ^ StableHash(id)));
        var p = new SimProject(id, name, prefix);
        var (requirementTypes, otherTypes) = id switch
        {
            Small => (new[] { new SimOption("sysReq", "System Requirement"), new SimOption("softwareRequirement", "Software Requirement") }, Others()),
            Medium => ([new SimOption("customerRequirement", "Customer Requirement")], Others()),
            Large => ([new SimOption("sysReq", "System Requirement")], [new SimOption("testCase", "Test Case")]),
            _ => (new[] { new SimOption("sysReq", "System Requirement") }, Array.Empty<SimOption>()),
        };
        p.Types.AddRange(requirementTypes);
        p.Types.AddRange(otherTypes);

        p.Options["status"] = [new("draft", "Draft"), new("reviewed", "Reviewed"), new("approved", "Approved"), new("rejected", "Rejected")];
        p.Options["priority"] = [new("low", "Low"), new("medium", "Medium"), new("high", "High")];
        p.Fields.AddRange(
        [
            new("id", "ID", "string", false), new("title", "Title", "string", false), new("type", "Type", "enum", false, "type"),
            new("status", "Status", "enum", false, "status"), new("priority", "Priority", "enum", false, "priority"),
            new("description", "Description", "text-html", false), new("created", "Created", "date-time", false),
            new("updated", "Updated", "date-time", false),
        ]);
        if (id == Small)
        {
            p.Options["asil"] = [new("QM", "QM"), new("A", "ASIL A"), new("B", "ASIL B"), new("C", "ASIL C"), new("D", "ASIL D")];
            p.Options["verificationMethod"] = [new("test", "Test"), new("review", "Review"), new("analysis", "Analysis")];
            p.Fields.Add(new("asil", "ASIL", "enum", true, "asil"));
            p.Fields.Add(new("verificationMethod", "Verification method", "enum", true, "verificationMethod"));
        }
        else if (id == Medium)
        {
            p.Fields.Add(new("customerRef", "Customer reference", "string", true));
            p.Fields.Add(new("safetyRelevant", "Safety relevant", "boolean", true));
        }

        var count = RequirementCounts[id];
        var number = 0;
        for (var i = 0; i < count; i++)
        {
            Add(p, random, $"{prefix}-{++number}", requirementTypes[i % requirementTypes.Length].Id);
        }

        foreach (var other in otherTypes)
        {
            for (var i = 0; i < Math.Max(5, count / 10); i++)
            {
                Add(p, random, $"{prefix}-{++number}", other.Id);
            }
        }

        AddLinks(p, random, count);
        AddDocuments(p, count);
        return p;

        static SimOption[] Others() => [new("testCase", "Test Case"), new("changeRequest", "Change Request")];
    }

    private static void Add(SimProject p, Random random, string id, string type)
    {
        var created = Start.AddMinutes(random.Next(0, 60 * 24 * 200));
        var title = $"{Cap(Words[random.Next(Words.Length)])} {Words[random.Next(Words.Length)]} {type switch { "testCase" => "test", "changeRequest" => "change", _ => "requirement" }} {id}";
        var item = new SimWorkItem(p.Id, id, type)
        {
            Title = title,
            Status = p.Options["status"][random.Next(4)].Id,
            Priority = p.Options["priority"][random.Next(3)].Id,
            Created = created,
            Updated = created.AddMinutes(random.Next(0, 60 * 24 * 100)),
            Author = random.Next(3) switch { 0 => "mmuster", 1 => "emuster", _ => "tmuster" },
            Description = $"<p>The system <b>shall</b> handle the {Words[random.Next(Words.Length)]} of {id}.</p><ul><li>Case {random.Next(1, 9)}</li></ul>",
        };
        if (p.Options.TryGetValue("asil", out var asil))
        {
            item.Custom["asil"] = asil[random.Next(5)].Id;
            item.Custom["verificationMethod"] = p.Options["verificationMethod"][random.Next(3)].Id;
        }

        if (p.Id == Medium)
        {
            item.Custom["customerRef"] = $"CR-{random.Next(1000, 9999).ToString(CultureInfo.InvariantCulture)}";
            item.Custom["safetyRelevant"] = random.Next(2) == 0;
        }

        p.Items.Add(item);
        p.ById[id] = item;
    }

    private static void AddLinks(SimProject p, Random random, int requirements)
    {
        var reqs = p.Items.Take(requirements).ToList();
        for (var i = 1; i < reqs.Count; i++)
        {
            if (random.Next(10) < 3)
            {
                reqs[i].Links.Add(new("parent", p.Id, reqs[random.Next(i)].Id));
            }
        }

        foreach (var test in p.Items.Where(w => w.Type == "testCase"))
        {
            for (var k = random.Next(1, 4); k > 0; k--)
            {
                test.Links.Add(new("verifies", p.Id, reqs[random.Next(reqs.Count)].Id));
            }
        }

        if (p.Id != Small)
        {
            return;
        }

        // Planted cases the tests name (design Decision 5).
        p.ById["SIMS-1"].Links.Add(new("relates_to", Small, "SIMS-2"));
        p.ById["SIMS-2"].Links.Add(new("relates_to", Small, "SIMS-3"));
        p.ById["SIMS-3"].Links.Add(new("relates_to", Small, "SIMS-1"));
        p.ById["SIMS-4"].Links.Add(new("relates_to", Hidden, "SIMH-1"));
        p.ById["SIMS-5"].Links.Add(new("relates_to", Small, DeletedId));
        p.ById["SIMS-6"].Links.Add(new("relates_to", Medium, "SIMM-1"));
    }

    /// <summary>A link target that no longer exists.</summary>
    public const string DeletedId = "SIMS-999";

    private static void AddDocuments(SimProject p, int requirements)
    {
        string[] Range(int from, int to) => Enumerable.Range(from, Math.Max(0, Math.Min(to, requirements) - from + 1)).Select(n => $"{p.Prefix}-{n}").ToArray();
        switch (p.Id)
        {
            case Small:
                p.Documents.Add(new("_default", "SystemSpecification", "System Specification", Range(1, 30)));
                p.Documents.Add(new("Software", "SoftwareRequirements", "Software Requirements", Range(31, 50)));
                break;
            case Medium:
                p.Documents.Add(new("_default", "CustomerRequirements", "Customer Requirements", Range(1, 1000)));
                p.Documents.Add(new("Archive", "Legacy", "Legacy Requirements", Range(1001, 1200)));
                break;
            case Large:
                p.Documents.Add(new("_default", "LargeSpecification", "Large Specification", Range(1, 500)));
                break;
        }
    }

    private static string Cap(string s) => char.ToUpperInvariant(s[0]) + s[1..];

    private static int StableHash(string s)
    {
        unchecked
        {
            var h = 17;
            foreach (var c in s)
            {
                h = (h * 31) + c;
            }

            return h;
        }
    }
}
