using System.Text.RegularExpressions;
using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Permissions;

namespace PolarionMcp.Tests;

// spec: user-documentation, "Manual structure"
public sealed partial class DocumentationTests
{
    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PolarionMcp.sln")))
            {
                return dir.FullName;
            }
        }

        throw new DirectoryNotFoundException("PolarionMcp.sln not found above " + AppContext.BaseDirectory);
    }

    private static string Manual => Path.Combine(RepoRoot(), "docs", "manual");

    [Fact]
    public void Manual_links_every_chapter()
    {
        var chapters = Directory.GetFiles(Manual, "*.md").Select(f => Path.GetFileName(f)).Where(f => f != "README.md").Order(StringComparer.Ordinal).ToList();
        Assert.Equal(10, chapters.Count);
        Assert.All(chapters, c => Assert.Matches(@"^\d\d-[a-z0-9-]+\.md$", c));

        var index = File.ReadAllText(Path.Combine(Manual, "README.md"));
        var linked = MarkdownLink().Matches(index).Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(chapters, linked);
    }

    [Fact]
    public void Links_between_chapters_resolve()
    {
        foreach (var file in Directory.GetFiles(Manual, "*.md"))
        {
            foreach (Match m in MarkdownLink().Matches(File.ReadAllText(file)))
            {
                var target = m.Groups[1].Value;
                Assert.True(File.Exists(Path.Combine(Manual, target)), $"{Path.GetFileName(file)} links to missing {target}");
            }
        }
    }

    [Fact]
    public void Permissions_example_of_chapter_5_means_what_the_text_says()
    {
        var text = File.ReadAllText(Path.Combine(Manual, "05-tools-and-permissions.md"));
        var json = JsonBlocks().Matches(text).Select(m => m.Groups[1].Value).Single(b => b.Contains("\"projects\"", StringComparison.Ordinal));

        using var h = new Harness();
        h.Paths.EnsureCreated();
        File.WriteAllText(h.Paths.PermissionsFile, json);
        var settings = h.Permissions.Get();
        Assert.Empty(h.Permissions.Warnings);

        var connection = new Connection { ShortName = "POLARION", Url = "https://polarion.example.local/polarion" };
        var projX = new ProjectSettings { Id = "PROJ-X", Name = "Project X", Visible = true, Read = Right.Yes };
        var projY = new ProjectSettings { Id = "PROJ-Y", Name = "Project Y", Visible = true, Read = Right.Yes };
        Assert.Equal(PermissionMode.Ask, PermissionResolver.Effective(settings, "polarion_get_requirements", ToolGroup.ReadRequirements, connection, projX).Mode);
        Assert.Equal(PermissionMode.Allowed, PermissionResolver.Effective(settings, "polarion_get_requirements", ToolGroup.ReadRequirements, connection, projY).Mode);
        Assert.Equal(PermissionMode.Blocked, PermissionResolver.Effective(settings, "polarion_get_links", ToolGroup.ReadRequirements, connection, projY).Mode);
    }

    [GeneratedRegex(@"\]\((\d\d-[a-z0-9-]+\.md)\)")]
    private static partial Regex MarkdownLink();

    [GeneratedRegex(@"```json\r?\n(.*?)```", RegexOptions.Singleline)]
    private static partial Regex JsonBlocks();
}
