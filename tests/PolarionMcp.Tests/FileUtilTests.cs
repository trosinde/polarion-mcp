using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Tests;

public sealed class FileUtilTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "polarion-mcp-fileutil-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Fact]
    public void Atomic_write_creates_and_replaces()
    {
        var file = Path.Combine(_dir, "a.json");
        FileUtil.WriteAllTextAtomic(file, "one");
        FileUtil.WriteAllTextAtomic(file, "two");
        Assert.Equal("two", File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public async Task Atomic_write_waits_for_a_short_foreign_lock()
    {
        var file = Path.Combine(_dir, "a.json");
        FileUtil.WriteAllTextAtomic(file, "one");

        // Like a virus scanner: open without FileShare.Delete, so replacing the file is denied on Windows.
        var scanner = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Run(async () =>
        {
            await Task.Delay(150);
            await scanner.DisposeAsync();
        }, TestContext.Current.CancellationToken);

        FileUtil.WriteAllTextAtomic(file, "two");
        await release;
        Assert.Equal("two", File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Atomic_write_gives_up_on_a_lasting_lock_and_leaves_no_temp_file()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies replacing a file that is open without FileShare.Delete");
        var file = Path.Combine(_dir, "a.json");
        FileUtil.WriteAllTextAtomic(file, "one");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<UnauthorizedAccessException>(() => FileUtil.WriteAllTextAtomic(file, "two"));
        }

        Assert.Equal("one", File.ReadAllText(file));
        Assert.Single(Directory.GetFiles(_dir));
    }
}
