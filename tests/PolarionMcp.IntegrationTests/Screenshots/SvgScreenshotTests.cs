using PolarionMcp.TestShared;

namespace PolarionMcp.IntegrationTests.Screenshots;

// spec: user-documentation, "Screenshots are reproducible" and "Documentation contains no real data"
public sealed class SvgScreenshotTests
{
    [Fact]
    public void Same_input_gives_the_same_bytes_and_text_is_escaped()
    {
        TerminalLine[] lines = [new(LineKind.Command, "polarion-mcp connection test POLARION"), new(LineKind.Output, "a < b & c > d"), new(LineKind.Error, "401 Token expired or invalid")];
        var first = SvgScreenshot.Terminal("Testing <a> connection", lines);
        Assert.Equal(first, SvgScreenshot.Terminal("Testing <a> connection", lines));
        Assert.Contains("a &lt; b &amp; c &gt; d", first, StringComparison.Ordinal);
        Assert.Contains("Testing &lt;a&gt; connection", first, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", first, StringComparison.Ordinal);

        ChatItem[] chat = [new(ChatRole.User, "Which projects?"), new(ChatRole.ToolResult, """{"ids":["PX-1","PX-2"],"more":false}""", "polarion_list_requirement_ids")];
        var view = SvgScreenshot.Chat("First question", chat);
        Assert.Equal(view, SvgScreenshot.Chat("First question", chat));
        Assert.Contains(SvgScreenshot.ChatCaption, view, StringComparison.Ordinal);
        Assert.Contains("\"ids\": [\"PX-1\", \"PX-2\"]", view.Replace("&quot;", "\"", StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Long_results_are_cut()
    {
        var json = "{" + string.Join(",", Enumerable.Range(1, 40).Select(i => $"\"k{i}\":{i}")) + "}";
        var lines = SvgScreenshot.CodeLines(json);
        Assert.Equal(22, lines.Count);
        Assert.Equal("  …", lines[^1]);
    }

    [Theory]
    [InlineData("project SIM_SMALL", "simulator project ID")]
    [InlineData("SIMS-12 has parent", "simulator work item ID")]
    [InlineData("Simulated small project", "simulator project name")]
    [InlineData("https://127.0.0.1:8443/polarion", "local address")]
    [InlineData("https://localhost:5001", "local address")]
    [InlineData("sim-token-read", "simulator token")]
    [InlineData(@"C:\Users\someone\AppData", "user profile path")]
    [InlineData("/tmp/polarion-mcp-doc-x1", "local path")]
    public void Forbidden_values_are_found(string text, string what) =>
        Assert.Contains(ManualPlaceholders.Findings(text), f => f.StartsWith(what, StringComparison.Ordinal));

    [Fact]
    public void Mapped_simulator_output_is_clean()
    {
        const string url = "https://127.0.0.1:8443/polarion";
        const string root = "/tmp/polarion-mcp-doc-abc";
        var text = $"{url} SIM_SMALL (Simulated small project) SIMS-12 SIM_MEDIUM SIMM-3 {root}/connections.json Server            reachable · 0.3 s";
        var mapped = ManualPlaceholders.Map(text, url, root);
        Assert.Empty(ManualPlaceholders.Findings(mapped));
        Assert.Equal($"{ManualPlaceholders.Url} PROJ-X (Project X) PX-12 PROJ-Y PY-3 {ManualPlaceholders.DataFolder}/connections.json Server            reachable · 0.4 s", mapped);
    }
}
