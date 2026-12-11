using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PolarionMcp.Core.Infrastructure;

namespace PolarionMcp.Core.Connections;

/// <summary>
/// connections.json and the token files under secrets\. Writes are atomic and serialised across
/// processes with a named mutex (design D3).
/// </summary>
public sealed class ConnectionStore
{
    private readonly AppPaths _paths;
    private readonly ISecretProtector _protector;
    private readonly object _cacheGate = new();
    private ConnectionsDocument? _cache;
    private DateTime _cacheStamp;

    public ConnectionStore(AppPaths paths, ISecretProtector protector)
    {
        _paths = paths;
        _protector = protector;
    }

    public AppPaths Paths => _paths;

    /// <summary>The DPAPI protector of the tokens; the undo data of write jobs uses it too.</summary>
    public ISecretProtector Protector => _protector;

    private string MutexName => $@"Local\PolarionMcp-config-{_paths.RootHash}";

    /// <summary>Write time of connections.json (DateTime.MinValue when missing); used for reload.</summary>
    public DateTime Stamp => File.Exists(_paths.ConnectionsFile) ? File.GetLastWriteTimeUtc(_paths.ConnectionsFile) : DateTime.MinValue;

    /// <summary>Current content; cached until the file changes.</summary>
    public ConnectionsDocument Load()
    {
        lock (_cacheGate)
        {
            var stamp = Stamp;
            if (_cache is not null && stamp == _cacheStamp)
            {
                return _cache;
            }

            _cache = ReadFile();
            _cacheStamp = stamp;
            return _cache;
        }
    }

    public IReadOnlyList<Connection> Connections => Load().Connections;

    public Connection? Find(string shortName) =>
        Connections.FirstOrDefault(c => string.Equals(c.ShortName, shortName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Reads, changes and writes the document under the cross-process lock.</summary>
    public ConnectionsDocument Update(Action<ConnectionsDocument> change)
    {
        return FileUtil.WithMutex(MutexName, () =>
        {
            var doc = ReadFile();
            change(doc);
            Validate(doc);
            _paths.EnsureCreated();
            FileUtil.WriteAllTextAtomic(_paths.ConnectionsFile, JsonSerializer.Serialize(doc, Json.File));
            lock (_cacheGate)
            {
                _cache = null;
            }

            return doc;
        });
    }

    /// <summary>Adds a connection with its token. Short name and URL are normalised and checked.</summary>
    public Connection Add(string shortName, string url, string token, DateOnly? expires = null, Action<Connection>? configure = null)
    {
        var connection = new Connection
        {
            ShortName = ConnectionRules.NormalizeShortName(shortName),
            Url = ConnectionRules.NormalizeUrl(url),
            TokenExpires = expires,
        };
        configure?.Invoke(connection);
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ConfigurationException("The token is empty");
        }

        Update(doc =>
        {
            if (doc.Connections.Any(c => string.Equals(c.ShortName, connection.ShortName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new ConfigurationException($"Short name “{connection.ShortName}” is already in use");
            }

            WriteToken(connection.Id, token);
            doc.Connections.Add(connection);
        });
        return connection;
    }

    /// <summary>Replaces the token; a new token clears the 401 marker.</summary>
    public void SetToken(string shortName, string token, DateOnly? expires = null)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ConfigurationException("The token is empty");
        }

        Update(doc =>
        {
            var c = Require(doc, shortName);
            WriteToken(c.Id, token);
            c.Unauthorized = null;
            if (expires is not null)
            {
                c.TokenExpires = expires;
            }
        });
    }

    public void Remove(string shortName)
    {
        Update(doc =>
        {
            var c = Require(doc, shortName);
            doc.Connections.Remove(c);
            var file = _paths.SecretFile(c.Id);
            if (File.Exists(file))
            {
                File.Delete(file);
            }
        });
    }

    /// <summary>Decrypts the token of a connection.</summary>
    /// <exception cref="SecretUnreadableException">Missing file or other Windows account.</exception>
    public string ReadToken(Connection connection)
    {
        var file = _paths.SecretFile(connection.Id);
        try
        {
            return Encoding.UTF8.GetString(_protector.Unprotect(File.ReadAllBytes(file)));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
        {
            throw new SecretUnreadableException(connection.ShortName, ex);
        }
    }

    public static Connection Require(ConnectionsDocument doc, string shortName) =>
        doc.Connections.FirstOrDefault(c => string.Equals(c.ShortName, shortName, StringComparison.OrdinalIgnoreCase))
        ?? throw new ConfigurationException($"Unknown connection “{shortName}”");

    private void WriteToken(string connectionId, string token)
    {
        _paths.EnsureCreated();
        FileUtil.WriteAllBytesAtomic(_paths.SecretFile(connectionId), _protector.Protect(Encoding.UTF8.GetBytes(token.Trim())));
    }

    private ConnectionsDocument ReadFile()
    {
        if (!File.Exists(_paths.ConnectionsFile))
        {
            return new ConnectionsDocument();
        }

        try
        {
            using var fs = new FileStream(_paths.ConnectionsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var doc = JsonSerializer.Deserialize<ConnectionsDocument>(fs, Json.File) ?? new ConnectionsDocument();
            if (doc.Schema > ConnectionsDocument.CurrentSchema)
            {
                throw new ConfigurationException($"connections.json has schema {doc.Schema}; this version reads schema {ConnectionsDocument.CurrentSchema}. Please update.");
            }

            return doc;
        }
        catch (JsonException ex)
        {
            throw new ConfigurationException($"connections.json is not readable: {ex.Message}", ex);
        }
    }

    private static void Validate(ConnectionsDocument doc)
    {
        var dup = doc.Connections.GroupBy(c => c.ShortName, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null)
        {
            throw new ConfigurationException($"Short name “{dup.Key}” is already in use");
        }
    }
}
