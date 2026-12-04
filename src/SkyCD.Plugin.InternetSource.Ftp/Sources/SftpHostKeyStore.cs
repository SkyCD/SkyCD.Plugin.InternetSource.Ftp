using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

internal enum SftpHostKeyState
{
    Unknown = 0,

    Trusted = 1,

    Changed = 2,
}

internal sealed record SftpHostKeyInfo(string Fingerprint, string KeyName)
{
    public static string FormatFingerprint(string fingerPrintSha256) => "SHA256:" + fingerPrintSha256;
}

internal sealed record SftpHostKeyRecord(string Host, int Port, string Fingerprint, string KeyName, DateTime TrustedUtc);

/// <summary>
/// Storage of explicitly confirmed SFTP host keys. A host key is trusted only when it has an entry here;
/// entries are created exclusively by explicit user confirmation. Two backends exist: the application-scoped
/// plugin collection (current) and a legacy JSON file (read during migration, and used when no host storage
/// is supplied). Matching is by host (case-insensitive) and port, and a stored fingerprint must match exactly
/// for a connection to be trusted.
/// </summary>
internal interface ISftpHostKeyStore
{
    SftpHostKeyRecord? Find(string host, int port);

    void Trust(string host, int port, SftpHostKeyInfo key);

    bool Remove(string host, int port);
}

/// <summary>File-backed store of explicitly confirmed SFTP host keys, used before and as a migration source to application storage.</summary>
internal sealed class SftpHostKeyFileStore : ISftpHostKeyStore
{
    private const string AppDirectoryName = "SkyCD";

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = true };

    private readonly string filePath;
    private readonly object gate = new();

    public SftpHostKeyFileStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        this.filePath = filePath;
    }

    public static string DefaultFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        AppDirectoryName,
        "sftp-known-hosts.json");

    public static SftpHostKeyFileStore Default { get; } = new(DefaultFilePath);

    public SftpHostKeyRecord? Find(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        lock (gate)
        {
            return ReadFile().FirstOrDefault(record =>
                record.Port == port && string.Equals(record.Host, host, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Trust(string host, int port, SftpHostKeyInfo key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.Fingerprint);

        lock (gate)
        {
            var records = new List<SftpHostKeyRecord>();
            foreach (var record in ReadFile())
            {
                if (record.Port == port && string.Equals(record.Host, host, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                records.Add(record);
            }

            records.Add(new SftpHostKeyRecord(host, port, key.Fingerprint, key.KeyName, DateTime.UtcNow));
            WriteFile(records);
        }
    }

    public bool Remove(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        lock (gate)
        {
            var records = new List<SftpHostKeyRecord>();
            var removed = false;
            foreach (var record in ReadFile())
            {
                if (record.Port == port && string.Equals(record.Host, host, StringComparison.OrdinalIgnoreCase))
                {
                    removed = true;
                    continue;
                }

                records.Add(record);
            }

            if (removed)
            {
                WriteFile(records);
            }

            return removed;
        }
    }

    /// <summary>Reads every record currently trusted in this file, for one-time migration into application storage.</summary>
    public IReadOnlyList<SftpHostKeyRecord> ReadAll()
    {
        lock (gate)
        {
            return ReadFile();
        }
    }

    private List<SftpHostKeyRecord> ReadFile()
    {
        try
        {
            if (!File.Exists(filePath))
            {
                return [];
            }

            var document = JsonSerializer.Deserialize<StoreDocument>(File.ReadAllText(filePath), SerializerOptions);
            return document?.Entries is null ? [] : new List<SftpHostKeyRecord>(document.Entries);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // An unreadable store is an empty store: nothing is trusted until it is confirmed again.
            return [];
        }
    }

    private void WriteFile(List<SftpHostKeyRecord> records)
    {
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(temporaryPath, JsonSerializer.Serialize(new StoreDocument { Entries = records }, SerializerOptions));
        File.Move(temporaryPath, filePath, overwrite: true);
    }

    private sealed class StoreDocument
    {
        public List<SftpHostKeyRecord>? Entries { get; set; }
    }
}

/// <summary>
/// Store of explicitly confirmed SFTP host keys backed by the host's application-scoped plugin collection, so
/// trust survives restarts and is independent of the open catalog. Document ids canonicalize the endpoint so
/// trusting the same host and port replaces rather than duplicates the entry.
/// </summary>
internal sealed class SftpHostKeyStorageStore : ISftpHostKeyStore
{
    private const string HostField = "host";
    private const string PortField = "port";
    private const string FingerprintField = "fingerprint";
    private const string KeyNameField = "keyName";
    private const string TrustedUtcField = "trustedUtc";

    private readonly IPluginCollection collection;
    private readonly object gate = new();

    public SftpHostKeyStorageStore(IPluginCollection collection)
    {
        this.collection = collection ?? throw new ArgumentNullException(nameof(collection));
    }

    public SftpHostKeyRecord? Find(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        lock (gate)
        {
            return ReadAll().FirstOrDefault(record =>
                record.Port == port && string.Equals(record.Host, host, StringComparison.OrdinalIgnoreCase));
        }
    }

    public void Trust(string host, int port, SftpHostKeyInfo key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.Fingerprint);

        lock (gate)
        {
            foreach (var existing in ReadAll())
            {
                if (existing.Port == port && string.Equals(existing.Host, host, StringComparison.OrdinalIgnoreCase))
                {
                    collection.Delete(IdOf(existing.Host, existing.Port));
                }
            }

            collection.Upsert(IdOf(host, port), new Dictionary<string, object?>
            {
                [HostField] = host,
                [PortField] = (long)port,
                [FingerprintField] = key.Fingerprint,
                [KeyNameField] = key.KeyName,
                [TrustedUtcField] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            });
        }
    }

    public bool Remove(string host, int port)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);

        lock (gate)
        {
            var matching = ReadAll().Where(record =>
                record.Port == port && string.Equals(record.Host, host, StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (var record in matching)
            {
                collection.Delete(IdOf(record.Host, record.Port));
            }

            return matching.Count > 0;
        }
    }

    /// <summary>Copies every record still absent from a legacy JSON file into application storage, once, preserving exact trust.</summary>
    internal void MigrateFrom(ISftpHostKeyStore legacy)
    {
        ArgumentNullException.ThrowIfNull(legacy);

        lock (gate)
        {
            var trusted = ReadAll();
            foreach (SftpHostKeyRecord record in LegacyRecords(legacy))
            {
                if (trusted.Any(existing =>
                        existing.Port == record.Port &&
                        string.Equals(existing.Host, record.Host, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                collection.Upsert(IdOf(record.Host, record.Port), new Dictionary<string, object?>
                {
                    [HostField] = record.Host,
                    [PortField] = (long)record.Port,
                    [FingerprintField] = record.Fingerprint,
                    [KeyNameField] = record.KeyName,
                    [TrustedUtcField] = record.TrustedUtc.ToString("O", CultureInfo.InvariantCulture),
                });
            }
        }
    }

    private static IEnumerable<SftpHostKeyRecord> LegacyRecords(ISftpHostKeyStore legacy) =>
        legacy is SftpHostKeyFileStore fileStore ? fileStore.ReadAll() : [];

    private static string IdOf(string host, int port) => $"{port}:{host.ToLowerInvariant()}";

    private List<SftpHostKeyRecord> ReadAll()
    {
        var records = new List<SftpHostKeyRecord>();
        foreach (var document in collection.GetAll())
        {
            if (document.Fields[HostField] is not string host ||
                document.Fields[FingerprintField] is not string fingerprint)
            {
                continue;
            }

            var port = Convert.ToInt32(document.Fields[PortField], CultureInfo.InvariantCulture);
            var keyName = document.Fields[KeyNameField] as string ?? string.Empty;
            var trustedText = document.Fields[TrustedUtcField] as string;
            var trusted = DateTime.TryParse(trustedText, CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind, out var parsed) ? parsed : default;
            records.Add(new SftpHostKeyRecord(host, port, fingerprint, keyName, trusted));
        }

        return records;
    }
}
