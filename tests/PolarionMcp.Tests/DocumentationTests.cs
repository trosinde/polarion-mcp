using System.Text.Json;
using System.Text.RegularExpressions;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Permissions;
using PolarionMcp.TestShared;

namespace PolarionMcp.Tests;

// spec: user-documentation
public sealed partial class DocumentationTests
{
    /// <summary>Every message of the troubleshooting table of Change 3; the rewrite must keep them.</summary>
    private static readonly string[] Messages =
    [
        "401 Token expired or invalid", "403 No access", "404 Not found", "429 Polarion is busy – try again later",
        "503 Polarion unavailable – try again later", "Polarion did not answer within 30 s", "Server unreachable",
        "Token not readable – please replace it", "Not supported by POLARION: …", "Polarion REST API not available on this server",
        "Unknown project “…”", "No access to …", "No read access to …", "Tool blocked",
        "Polarion MCP Manager not running – approval not possible",
    ];

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PolarionMcp.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("PolarionMcp.slnx not found above " + AppContext.BaseDirectory);
    }

    private static string Manual => Path.Combine(RepoRoot(), "docs", "manual");

    private static string Images => Path.Combine(Manual, "images");

    private static string Chapter(string prefix) => File.ReadAllText(Directory.GetFiles(Manual, prefix + "-*.md").Single());

    /// <summary>The manual's Markdown files and the README, as (path relative to the manual, text).</summary>
    private static IEnumerable<(string Name, string Folder, string Text)> Documents() =>
        Directory.GetFiles(Manual, "*.md").Select(f => (Path.GetFileName(f), Manual, File.ReadAllText(f)))
            .Append(("README.md (root)", RepoRoot(), File.ReadAllText(Path.Combine(RepoRoot(), "README.md"))));

    // "Manual structure"
    [Fact]
    public void Manual_links_every_chapter()
    {
        var chapters = Directory.GetFiles(Manual, "*.md").Select(f => Path.GetFileName(f)).Where(f => f != "README.md").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(
            ["01-introduction.md", "02-getting-started.md", "03-installation.md", "04-connections-and-tokens.md", "05-projects-and-requirement-types.md",
             "06-tools-and-permissions.md", "07-approvals.md", "08-mcp-clients.md", "09-activity-log.md", "10-troubleshooting.md", "11-data-and-privacy.md"],
            chapters);

        var index = File.ReadAllText(Path.Combine(Manual, "README.md"));
        var list = string.Join('\n', index.Split('\n').Where(l => l.Length > 0 && char.IsDigit(l[0])));
        var linked = MarkdownLink().Matches(list).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(chapters, linked);

        foreach (var c in chapters)
        {
            var number = int.Parse(c[..2], System.Globalization.CultureInfo.InvariantCulture);
            Assert.StartsWith($"# {number}. ", File.ReadAllText(Path.Combine(Manual, c)), StringComparison.Ordinal);
        }
    }

    // "Manual structure", scenario "Links after renumbering"
    [Fact]
    public void Links_between_chapters_resolve()
    {
        foreach (var file in Directory.GetFiles(Manual, "*.md"))
        {
            var text = File.ReadAllText(file);
            foreach (Match m in MarkdownLink().Matches(text))
            {
                var target = Path.Combine(Manual, m.Groups[1].Value);
                Assert.True(File.Exists(target), $"{Path.GetFileName(file)} links to missing {m.Groups[1].Value}");
                if (m.Groups[2].Success)
                {
                    var anchors = Heading().Matches(File.ReadAllText(target)).Select(h => Slug(h.Groups[1].Value)).ToList();
                    Assert.True(anchors.Contains(m.Groups[2].Value), $"{Path.GetFileName(file)} links to missing heading {m.Value}");
                }

                var label = ChapterLabel().Match(text[Math.Max(0, m.Index - 12)..m.Index]);
                if (label.Success)
                {
                    Assert.True(int.Parse(label.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) == int.Parse(m.Groups[1].Value[..2], System.Globalization.CultureInfo.InvariantCulture),
                        $"{Path.GetFileName(file)}: “chapter {label.Groups[1].Value}” links to {m.Groups[1].Value}");
                }
            }
        }
    }

    // "Manual structure", scenario "Command-line chapters written"
    [Fact]
    public void Every_command_shown_exists()
    {
        var verbs = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["--version"] = [],
            ["--stdio"] = [],
            ["connection add"] = ["--url", "--expires", "--project"],
            ["connection add-project"] = [],
            ["connection remove-project"] = [],
            ["connection set-token"] = ["--expires"],
            ["connection remove"] = [],
            ["connection list"] = [],
            ["connection test"] = [],
            ["project types"] = ["--set", "--auto"],
            ["project write"] = [],
            ["undo"] = ["--yes"],
            ["probe"] = ["--out"],
        };
        foreach (var (name, _, text) in Documents())
        {
            foreach (Match block in PowerShellBlock().Matches(text))
            {
                foreach (var line in block.Groups[1].Value.Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("polarion-mcp ", StringComparison.Ordinal)))
                {
                    var args = line["polarion-mcp ".Length..].Split('#')[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    var verb = verbs.Keys.FirstOrDefault(v => string.Join(' ', args).StartsWith(v, StringComparison.Ordinal));
                    Assert.True(verb is not null, $"{name}: unknown command “{line}”");
                    foreach (var option in args.Where(a => a.StartsWith("--", StringComparison.Ordinal) && a != verb))
                    {
                        Assert.True(verbs[verb].Contains(option), $"{name}: “{line}” uses an option that {verb} does not have: {option}");
                    }
                }
            }
        }
    }

    [Fact]
    public void Every_json_example_parses()
    {
        foreach (var (name, _, text) in Documents())
        {
            foreach (Match m in JsonBlocks().Matches(text))
            {
                var ex = Record.Exception(() => JsonDocument.Parse(m.Groups[1].Value).Dispose());
                Assert.True(ex is null, $"{name}: JSON example does not parse: {ex?.Message}\n{m.Groups[1].Value}");
            }
        }
    }

    // "Chapters explain before they list", scenario "Permission examples"
    [Fact]
    public void Permission_examples_of_chapter_6_mean_what_the_text_says()
    {
        var examples = JsonBlocks().Matches(Chapter("06")).Select(m => m.Groups[1].Value).Where(b => b.Contains("\"projects\"", StringComparison.Ordinal)).ToList();
        Assert.Equal(3, examples.Count);

        var connection = new Connection { ShortName = "POLARION", Url = ManualPlaceholders.Url };
        var projX = new ProjectSettings { Id = "PROJ-X", Name = "Project X", Visible = true, Read = Right.Yes };
        var projY = new ProjectSettings { Id = "PROJ-Y", Name = "Project Y", Visible = true, Read = Right.Yes };
        PermissionMode Mode(string json, string tool, ToolGroup group, ProjectSettings project)
        {
            using var h = new Harness();
            h.Paths.EnsureCreated();
            File.WriteAllText(h.Paths.PermissionsFile, json);
            var settings = h.Permissions.Get();
            Assert.Empty(h.Permissions.Warnings);
            return PermissionResolver.Effective(settings, tool, group, connection, project).Mode;
        }

        // 1: ask before reading requirements of PROJ-X.
        Assert.Equal(PermissionMode.Ask, Mode(examples[0], "polarion_get_requirements", ToolGroup.ReadRequirements, projX));
        Assert.Equal(PermissionMode.Ask, Mode(examples[0], "polarion_get_links", ToolGroup.ReadRequirements, projX));
        Assert.Equal(PermissionMode.Allowed, Mode(examples[0], "polarion_get_requirements", ToolGroup.ReadRequirements, projY));

        // 2: links blocked everywhere, requirements allowed.
        Assert.Equal(PermissionMode.Blocked, Mode(examples[1], "polarion_get_links", ToolGroup.ReadRequirements, projX));
        Assert.Equal(PermissionMode.Allowed, Mode(examples[1], "polarion_get_requirements", ToolGroup.ReadRequirements, projY));

        // 3: only PROJ-X.
        Assert.Equal(PermissionMode.Allowed, Mode(examples[2], "polarion_get_requirements", ToolGroup.ReadRequirements, projX));
        Assert.Equal(PermissionMode.Allowed, Mode(examples[2], "polarion_list_documents", ToolGroup.ReadStructure, projX));
        Assert.Equal(PermissionMode.Blocked, Mode(examples[2], "polarion_list_requirement_ids", ToolGroup.ReadRequirements, projY));
        Assert.Equal(PermissionMode.Blocked, Mode(examples[2], "polarion_list_fields", ToolGroup.ReadStructure, projY));

        foreach (var heading in new[] { "### Example 1", "### Example 2", "### Example 3" })
        {
            var section = Chapter("06").Split(heading)[1].Split("###")[0];
            Assert.Contains("**Meaning:**", section, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Troubleshooting_keeps_every_message()
    {
        var text = Chapter("10");
        Assert.All(Messages, m => Assert.Contains(m, text, StringComparison.Ordinal));
        Assert.Contains("## The AI says", text, StringComparison.Ordinal);
        Assert.Contains("## The command line says", text, StringComparison.Ordinal);
    }

    // "Getting-started walkthrough"
    [Fact]
    public void Getting_started_steps_show_and_help()
    {
        var steps = Chapter("02").Split("\n## Step ")[1..];
        Assert.True(steps.Length >= 6, "the walkthrough has fewer than six steps");
        foreach (var step in steps)
        {
            var title = step.Split('\n')[0];
            Assert.True(step.Contains("**If you see something else:**", StringComparison.Ordinal), $"step {title} does not say what to do when the result differs");
            Assert.True(MarkdownLink().IsMatch(step), $"step {title} links no chapter");

            // Steps that run Polarion MCP show what the user sees; steps in Polarion or the AI client's own setup cannot.
            if (step.Contains("polarion-mcp ", StringComparison.Ordinal) || step.Contains("Ask your first question", StringComparison.Ordinal))
            {
                Assert.True(ImageReference().IsMatch(step), $"step {title} has no screenshot");
            }
        }

        Assert.Contains("(docs/manual/02-getting-started.md)", File.ReadAllText(Path.Combine(RepoRoot(), "README.md")), StringComparison.Ordinal);
    }

    // "Screenshots in the manual"
    [Fact]
    public void Every_image_is_present_referenced_and_described()
    {
        var referenced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, folder, text) in Documents())
        {
            var lines = text.ReplaceLineEndings("\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match m in ImageReference().Matches(lines[i]))
                {
                    var path = Path.GetFullPath(Path.Combine(folder, m.Groups[2].Value));
                    Assert.True(File.Exists(path), $"{name} shows missing image {m.Groups[2].Value}");
                    Assert.True(m.Groups[1].Value.Length >= 20, $"{name}: image {m.Groups[2].Value} needs an alternative text that says what it shows");
                    referenced.Add(Path.GetFileName(path));
                    if (Path.GetFileName(path).StartsWith("chat-", StringComparison.Ordinal))
                    {
                        var next = lines.Skip(i + 1).FirstOrDefault(l => l.Trim().Length > 0)?.Trim();
                        Assert.True(next == $"*{ManualPlaceholders.ChatCaption}*", $"{name}: chat view {m.Groups[2].Value} is not followed by the illustration caption");
                    }
                }
            }
        }

        var files = Directory.GetFiles(Images).Select(f => Path.GetFileName(f)!).ToList();
        Assert.NotEmpty(files);
        Assert.All(files, f => Assert.True(referenced.Contains(f), $"images/{f} is not used by any chapter"));
        // SVG from the integration tests; PNG only for the Manager windows (rendered by the Windows UI tests).
        Assert.All(files, f => Assert.True(f.EndsWith(".svg", StringComparison.Ordinal)
            || (f.StartsWith("manager-", StringComparison.Ordinal) && f.EndsWith(".png", StringComparison.Ordinal)), $"images/{f}: SVG, or manager-*.png"));
    }

    // "Manager chapters written", scenario "No placeholder line left for the Manager"
    [Fact]
    public void No_placeholder_for_the_manager_left()
    {
        foreach (var (name, _, text) in Documents())
        {
            Assert.DoesNotContain("tray Manager (Change 4)", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // "Manager chapters written", scenario "Manager screenshot"
    [Fact]
    public void Manager_screenshots_are_shown()
    {
        var all = string.Join("\n", Documents().Select(d => d.Text));
        foreach (var page in new[] { "overview", "connections", "projects", "permissions", "clients", "log", "approval" })
        {
            Assert.Contains($"images/manager-{page}.png", all);
        }
    }

    // "Documentation contains no real data", scenario "Screenshot checked for real or test data"
    [Fact]
    public void No_test_data_in_chapters_or_images()
    {
        var places = Documents().Select(d => (d.Name, d.Text))
            .Concat(Directory.GetFiles(Images, "*.svg").Select(f => ("images/" + Path.GetFileName(f), File.ReadAllText(f))));
        foreach (var (name, text) in places)
        {
            var findings = ManualPlaceholders.Findings(text);
            Assert.True(findings.Count == 0, $"{name} contains {string.Join(", ", findings)}");
        }
    }

    [Fact]
    public void Placeholder_check_finds_test_data() =>
        Assert.NotEmpty(ManualPlaceholders.Findings("""<text>Project POLARION/SIM_SMALL at https://127.0.0.1:8443/polarion</text>"""));

    private static string Slug(string heading) =>
        SlugDrop().Replace(heading.Trim().ToLowerInvariant(), "").Replace(' ', '-');

    [GeneratedRegex(@"\]\((\d\d-[a-z0-9-]+\.md)(?:#([a-z0-9-]+))?\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"chapter (\d+)\]?\(?\[?$")]
    private static partial Regex ChapterLabel();

    [GeneratedRegex(@"^#{1,6} (.+)$", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"[^\w\- ]")]
    private static partial Regex SlugDrop();

    [GeneratedRegex(@"!\[([^\]]*)\]\(([^)]+\.(?:svg|png))\)")]
    private static partial Regex ImageReference();

    [GeneratedRegex(@"```json\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex JsonBlocks();

    [GeneratedRegex(@"```powershell\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex PowerShellBlock();
}
