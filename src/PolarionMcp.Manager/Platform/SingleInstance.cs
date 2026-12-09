using System.Security.Principal;
using PolarionMcp.Core.Ipc;

namespace PolarionMcp.Manager.Platform;

/// <summary>
/// One Manager per Windows user (spec "One instance per user"): a named mutex decides; a second
/// process sends the pipe message <c>show</c> to the first and exits.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>
    /// <c>Local\PolarionMcp.Manager.&lt;SID&gt;</c>; with POLARIONMCP_PIPE set (tests, side-by-side use) the
    /// pipe name takes the SID's place, so such a Manager never meets the user's real one.
    /// </summary>
    public static string MutexName =>
        @"Local\PolarionMcp.Manager." + (Environment.GetEnvironmentVariable("POLARIONMCP_PIPE") is { Length: > 0 } pipe
            ? pipe
            : WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName);

    /// <summary>The instance when this process is the first, otherwise null.</summary>
    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, MutexName, out var created);
        if (created)
        {
            return new SingleInstance(mutex);
        }

        mutex.Dispose();
        return null;
    }

    /// <summary>Asks the running Manager to show its main window.</summary>
    public static async Task SignalShowAsync(string pipeName)
    {
        var transport = new NamedPipeClientTransport(pipeName);
        await using var stream = await transport.ConnectAsync(TimeSpan.FromSeconds(3), CancellationToken.None);
        if (stream is not null)
        {
            await new IpcWriter(stream).SendAsync(new IpcMessage { Type = MessageTypes.Show });
        }
    }

    public void Dispose()
    {
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Not the owning thread: closing the handle below frees the mutex as well.
        }

        _mutex.Dispose();
    }
}
