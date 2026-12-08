using System.Runtime.Versioning;
using System.Security.Cryptography;

namespace PolarionMcp.Core.Connections;

public interface ISecretProtector
{
    byte[] Protect(byte[] plain);

    /// <exception cref="CryptographicException">The blob cannot be decrypted (other user, damaged).</exception>
    byte[] Unprotect(byte[] blob);
}

/// <summary>Windows DPAPI, CurrentUser scope: only the same Windows account can decrypt.</summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretProtector : ISecretProtector
{
    private static readonly byte[] Entropy = "PolarionMcp.v1.Token"u8.ToArray();

    public byte[] Protect(byte[] plain) => ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);

    public byte[] Unprotect(byte[] blob) => ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser);
}

public static class SecretProtectors
{
    /// <summary>The production protector. Only Windows is supported.</summary>
    public static ISecretProtector CreateDefault()
    {
        if (OperatingSystem.IsWindows())
        {
            return new DpapiSecretProtector();
        }

        throw new PlatformNotSupportedException("Windows only: token storage needs DPAPI");
    }
}

public sealed class SecretUnreadableException(string connection, Exception? inner = null)
    : Exception($"Token for {connection} not readable – please replace it", inner)
{
    public const string ShortText = "Token not readable – please replace it";
}

/// <summary>Stands in on systems without DPAPI: the server starts, calls needing a token report why not.</summary>
public sealed class UnavailableSecretProtector(string reason) : ISecretProtector
{
    public byte[] Protect(byte[] plain) => throw new PlatformNotSupportedException(reason);

    public byte[] Unprotect(byte[] blob) => throw new PlatformNotSupportedException(reason);
}
