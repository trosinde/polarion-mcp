using PolarionMcp.Server;

namespace PolarionMcp.Tests;

// spec: connections, "Connection command"
public sealed class ConnectionCommandTests : IDisposable
{
    private readonly Harness _h = new();
    private readonly StringWriter _out = new();
    private readonly StringWriter _err = new();

    public void Dispose() => _h.Dispose();

    private Task<int> Run(string? token, params string[] args) =>
        new ConnectionCommand(_h.Store, _h.Clients, () => token, _out, _err).RunAsync(args, TestContext.Current.CancellationToken);

    [Fact] // Scenario: Token from stdin
    public async Task Add_tests_and_saves_with_token_from_stdin()
    {
        var code = await Run(Harness.Token, "add", "polarion", "--url", Harness.Url, "--expires", "2027-02-01");
        Assert.Equal(0, code);
        var c = _h.Store.Find("POLARION")!;
        Assert.Equal(["XPR_FW", "LAB"], c.Projects.Select(p => p.Id));
        Assert.Equal("REST API v1", c.Detection!.Interface);
        Assert.Equal(new DateOnly(2027, 2, 1), c.TokenExpires);

        _out.GetStringBuilder().Clear();
        Assert.Equal(0, await Run(null, "list"));
        Assert.Contains("POLARION", _out.ToString());
        Assert.DoesNotContain(Harness.Token, _out.ToString() + _err.ToString());
    }

    [Fact] // Scenario: Remove a project (spec connections)
    public async Task Remove_project_drops_one_project()
    {
        Assert.Equal(0, await Run(Harness.Token, "add", "POLARION", "--url", Harness.Url));
        _out.GetStringBuilder().Clear();

        Assert.Equal(0, await Run(null, "remove-project", "POLARION", "LAB"));

        Assert.Contains("Project LAB removed from POLARION.", _out.ToString());
        Assert.Equal(["XPR_FW"], _h.Store.Find("POLARION")!.Projects.Select(p => p.Id));
    }

    [Fact] // Scenario: Token as argument rejected
    public async Task Token_argument_is_rejected()
    {
        var code = await Run(Harness.Token, "add", "POLARION", "--url", Harness.Url, "--token", "abc");
        Assert.Equal(2, code);
        Assert.Contains("Do not pass the token as an argument – it is read from stdin", _err.ToString());
        Assert.Empty(_h.Store.Connections);
    }

    [Fact] // Scenario: Wrong token
    public async Task Wrong_token_saves_nothing()
    {
        var code = await Run("wrong-token-value", "add", "POLARION", "--url", Harness.Url);
        Assert.Equal(1, code);
        Assert.Contains("401 Token expired or invalid", _err.ToString());
        Assert.Contains("Nothing saved.", _err.ToString());
        Assert.Empty(_h.Store.Connections);
        Assert.False(Directory.Exists(_h.Paths.SecretsDirectory) && Directory.EnumerateFiles(_h.Paths.SecretsDirectory).Any());
    }

    [Fact]
    public async Task Missing_token_saves_nothing()
    {
        Assert.Equal(1, await Run("", "add", "POLARION", "--url", Harness.Url));
        Assert.Contains("No token given on stdin.", _err.ToString());
        Assert.Empty(_h.Store.Connections);
    }

    [Fact]
    public async Task Server_without_rest_api_saves_nothing()
    {
        _h.Polarion.Override("/rest/v1/projects", System.Net.HttpStatusCode.NotFound, "<html>no</html>");
        Assert.Equal(1, await Run(Harness.Token, "add", "POLARION", "--url", Harness.Url));
        Assert.Contains("Polarion REST API not available on this server", _err.ToString());
        Assert.Empty(_h.Store.Connections);
    }

    [Fact]
    public async Task Set_token_test_and_remove()
    {
        Assert.Equal(0, await Run(Harness.Token, "add", "POLARION", "--url", Harness.Url));
        Assert.Equal(1, await Run("wrong-token-value", "set-token", "POLARION"));
        Assert.Contains("Token not replaced.", _err.ToString());
        Assert.Equal(0, await Run(Harness.Token, "set-token", "POLARION", "--expires", "2027-03-01"));
        Assert.Equal(0, await Run(null, "test", "POLARION"));
        Assert.Contains("REST API v1", _out.ToString());
        Assert.Equal(0, await Run(null, "remove", "POLARION"));
        Assert.Empty(_h.Store.Connections);
    }

    [Fact]
    public async Task Unknown_verb_prints_usage()
    {
        Assert.Equal(2, await Run(null, "frobnicate"));
        Assert.Contains("Usage:", _err.ToString());
    }
}
