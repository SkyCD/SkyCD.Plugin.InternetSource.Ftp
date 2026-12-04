using System;
using System.Threading;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>
/// Host-key trust decisions for SFTP connections. Keys are verified against
/// <see cref="ISftpHostKeyStore"/>; an unknown or changed key is never trusted implicitly.
/// </summary>
internal sealed class SftpHostKeyService
{
    private ISftpHostKeyStore store;
    private readonly Func<string, int, CancellationToken, SftpHostKeyInfo> probe;

    public SftpHostKeyService(ISftpHostKeyStore store, Func<string, int, CancellationToken, SftpHostKeyInfo> probe)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
    }

    /// <summary>
    /// Redirects persistence to a new backend (for example the host's application-scoped storage) while an
    /// already-handed-out reference keeps working. Trust decisions themselves are unchanged.
    /// </summary>
    internal void UseStore(ISftpHostKeyStore store) => this.store = store ?? throw new ArgumentNullException(nameof(store));

    public SftpHostKeyState Evaluate(string host, int port, string fingerprint)
    {
        var record = store.Find(host, port);
        if (record is null)
        {
            return SftpHostKeyState.Unknown;
        }

        return string.Equals(record.Fingerprint, fingerprint, StringComparison.Ordinal)
            ? SftpHostKeyState.Trusted
            : SftpHostKeyState.Changed;
    }

    public SftpHostKeyRecord? Find(string host, int port) => store.Find(host, port);

    /// <summary>Reads the fingerprint the server currently presents. Never persists trust.</summary>
    public SftpHostKeyInfo FetchHostKey(string host, int port, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        cancellationToken.ThrowIfCancellationRequested();
        return probe(host, port, cancellationToken);
    }

    /// <summary>Records explicit user confirmation (or replacement) of a presented host key.</summary>
    public void Trust(string host, int port, SftpHostKeyInfo key) => store.Trust(host, port, key);
}
