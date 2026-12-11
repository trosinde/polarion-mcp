using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Tests;

public sealed class FileUtilTests : IDisposable
{
    private readonly string _dir = Path.Join(Path.GetTempPath(), "polarion-mcp-fileutil-" + Guid.NewGuid().ToString("N"));

    private string File1 => Path.Join(_dir, "a.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Atomic_write_creates_and_replaces()
    {
        FileUtil.WriteAllTextAtomic(File1, "one");
        FileUtil.WriteAllTextAtomic(File1, "two");
        Assert.Equal("two", File.ReadAllText(File1));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Atomic_write_waits_for_a_short_foreign_lock()
    {
        FileUtil.WriteAllTextAtomic(File1, "one");

        // Like a virus scanner: open without FileShare.Delete, so replacing the file is denied on Windows.
        // A dedicated thread, not the thread pool: the release must come in time on a busy runner.
        using var locked = new ManualResetEventSlim();
        var scanner = new Thread(() =>
        {
            using (new FileStream(File1, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                locked.Set();
                Thread.Sleep(150);
            }
        });
        scanner.Start();
        locked.Wait(TestContext.Current.CancellationToken);

        FileUtil.WriteAllTextAtomic(File1, "two");
        scanner.Join();
        Assert.Equal("two", File.ReadAllText(File1));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [Fact]
    public void Atomic_write_gives_up_on_a_lasting_lock_and_leaves_no_temp_file()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows denies replacing a file that is open without FileShare.Delete");
        FileUtil.WriteAllTextAtomic(File1, "one");
        using (new FileStream(File1, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Throws<UnauthorizedAccessException>(() => FileUtil.WriteAllTextAtomic(File1, "two"));
        }

        Assert.Equal("one", File.ReadAllText(File1));
        Assert.Single(Directory.GetFiles(_dir));
    }
}
