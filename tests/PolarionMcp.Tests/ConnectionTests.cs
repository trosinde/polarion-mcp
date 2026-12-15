using PolarionMcp.Core.Connections;
using PolarionMcp.Core.Polarion;

namespace PolarionMcp.Tests;

// spec: connections
public sealed class ConnectionStoreTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Short name stored in capitals
    public void Short_name_is_stored_in_capitals()
    {
        _h.Store.Add("polarion", Harness.Url, Harness.Token);
        Assert.Equal("POLARION", _h.Store.Connections.Single().ShortName);
        Assert.NotNull(_h.Store.Find("Polarion"));
    }

    [Fact] // change connection-projects-access: files written before Links existed still load
    public void Project_without_learned_rights_loads_with_unknown_rights()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_h.Paths.ConnectionsFile)!);
        File.WriteAllText(_h.Paths.ConnectionsFile, """
            {"schema":1,"connections":[{"id":"a1","shortName":"POLARION","url":"https://polarion.example.local/polarion",
             "projects":[{"id":"PROJ-X","name":"Project X","read":"Yes","write":"No"}]}]}
            """);

        var p = _h.Store.Find("POLARION")!.FindProject("PROJ-X")!;

        Assert.Equal(Right.No, p.Write);
        Assert.Equal(Right.Unknown, p.Links);
        Assert.Null(p.RightsLearnedAt);
    }

    [Fact] // Scenario: Duplicate short name
    public void Duplicate_short_name_is_rejected()
    {
        _h.Store.Add("POLARION", Harness.Url, Harness.Token);
        var ex = Assert.Throws<ConfigurationException>(() => _h.Store.Add("polarion", Harness.Url, Harness.Token));
        Assert.Equal("Short name “POLARION” is already in use", ex.Message);
    }

    [Theory]
    [InlineData("X")]
    [InlineData("1ABC")]
    [InlineData("has space")]
    [InlineData("THIS-NAME-IS-WAY-TOO-LONG")]
    public void Invalid_short_names_are_rejected(string name)
    {
        var ex = Assert.Throws<ConfigurationException>(() => _h.Store.Add(name, Harness.Url, Harness.Token));
        Assert.Equal(ConnectionRules.ShortNameRule, ex.Message);
    }

    [Fact] // Scenario: Plain HTTP rejected
    public void Plain_http_is_rejected()
    {
        var ex = Assert.Throws<ConfigurationException>(() => _h.Store.Add("POLARION", "http://polarion.example.local/polarion", Harness.Token));
        Assert.Equal("Only HTTPS URLs are allowed", ex.Message);
    }

    [Fact] // Scenario: Fresh profile
    public void Data_folder_is_created_on_first_write()
    {
        Assert.False(Directory.Exists(_h.Root));
        _h.Store.Add("POLARION", Harness.Url, Harness.Token);
        Assert.True(File.Exists(_h.Paths.ConnectionsFile));
        Assert.True(Directory.Exists(_h.Paths.SecretsDirectory));
    }

    [Fact] // Scenario: Interrupted write
    public void Interrupted_write_keeps_the_previous_file()
    {
        _h.Store.Add("POLARION", Harness.Url, Harness.Token);
        var before = File.ReadAllText(_h.Paths.ConnectionsFile);

        // A crash during the write leaves only a temp file next to the target.
        File.WriteAllText(Path.Combine(_h.Root, ".connections.json.0123.tmp"), "{\"schema\":1,\"connections\":[{\"shortN");

        var fresh = new ConnectionStore(_h.Paths, _h.Protector);
        Assert.Equal("POLARION", fresh.Connections.Single().ShortName);
        Assert.Equal(before, File.ReadAllText(_h.Paths.ConnectionsFile));
    }

    [Fact]
    public void Remove_deletes_the_token_file()
    {
        var c = _h.Store.Add("POLARION", Harness.Url, Harness.Token);
        _h.Store.Remove("polarion");
        Assert.Empty(_h.Store.Connections);
        Assert.False(File.Exists(_h.Paths.SecretFile(c.Id)));
    }
}

// spec: connections, "Token protection"
public sealed class SecretStorageTests : IDisposable
{
    private readonly Harness _h = new();

    public void Dispose() => _h.Dispose();

    [Fact] // Scenario: Token not in plain text
    public void Token_is_not_stored_in_plain_text()
    {
        var c = _h.Store.Add("POLARION", Harness.Url, Harness.Token);
        Assert.DoesNotContain(Harness.Token, _h.AllFileText());
        Assert.Equal(Harness.Token, _h.Store.ReadToken(c));
    }

    [Fact] // Scenario: Other Windows user
    public void Undecryptable_token_reports_replace()
    {
        var c = _h.Store.Add("POLARION", Harness.Url, Harness.Token);
        _h.Protector.Broken = true;
        var ex = Assert.Throws<SecretUnreadableException>(() => _h.Store.ReadToken(c));
        Assert.Equal("Token not readable – please replace it", SecretUnreadableException.ShortText);
        Assert.Contains("not readable – please replace it", ex.Message);
    }

    [Fact]
    public void Replacing_the_token_clears_the_401_marker()
    {
        _h.AddConnection("POLARION");
        _h.EditConnection("POLARION", c => c.Unauthorized = DateTimeOffset.UtcNow);
        _h.Store.SetToken("POLARION", "new-token-value-123", new DateOnly(2027, 1, 1));
        var c = _h.Store.Find("POLARION")!;
        Assert.Null(c.Unauthorized);
        Assert.Equal(new DateOnly(2027, 1, 1), c.TokenExpires);
        Assert.Equal("new-token-value-123", _h.Store.ReadToken(c));
    }

    [Fact]
    public void Dpapi_round_trip_on_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI exists only on Windows");
        var p = SecretProtectors.CreateDefault();
        var blob = p.Protect("abc"u8.ToArray());
        Assert.Equal("abc"u8.ToArray(), p.Unprotect(blob));
        Assert.DoesNotContain("abc", System.Text.Encoding.UTF8.GetString(blob));
    }
}

// design D8
public sealed class SecretScrubberTests
{
    [Fact]
    public void Token_is_masked() =>
        Assert.Equal("failed for *** at x", SecretScrubber.Scrub("failed for pat-SECRET-0123456789abcdef at x", Harness.Token));

    [Fact] // Scenario: Token not echoed (mcp-server)
    public void Authorization_header_is_masked() =>
        Assert.Equal("Authorization: Bearer ***", SecretScrubber.Scrub("Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.abc"));

    [Fact]
    public void Dpapi_blob_is_masked() =>
        Assert.Equal("blob *** end", SecretScrubber.Scrub("blob AQAAANCMnd8BFdERjHoAwE/Cl+sBAAAAx7Yk end"));
}

// spec: connections, "Token expiry status"
public sealed class ExpiryStatusTests
{
    private static readonly DateOnly Today = new(2026, 12, 8);

    [Fact] // Scenario: Expiring soon
    public void Within_lead_time_is_yellow()
    {
        var s = ExpiryStatus.For(new Connection { TokenExpires = Today.AddDays(4), ReminderDays = 14 }, Today);
        Assert.Equal(new ExpiryStatus(ExpiryLevel.Yellow, "expires in 4 days"), s);
    }

    [Fact]
    public void Beyond_lead_time_is_green() =>
        Assert.Equal(ExpiryLevel.Green, ExpiryStatus.For(new Connection { TokenExpires = Today.AddDays(61) }, Today).Level);

    [Fact]
    public void Past_date_is_red() =>
        Assert.Equal(new ExpiryStatus(ExpiryLevel.Red, "expired"), ExpiryStatus.For(new Connection { TokenExpires = Today.AddDays(-1) }, Today));

    [Fact] // Scenario: 401 marks red
    public void Unauthorized_marks_red() =>
        Assert.Equal(ExpiryLevel.Red, ExpiryStatus.For(new Connection { TokenExpires = Today.AddDays(90), Unauthorized = DateTimeOffset.UtcNow }, Today).Level);

    [Fact]
    public void Without_date_is_grey() =>
        Assert.Equal(new ExpiryStatus(ExpiryLevel.Grey, "expiry unknown"), ExpiryStatus.For(new Connection(), Today));
}
