using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Renci.SshNet;
using Renci.SshNet.Common;
using Renci.SshNet.Sftp;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>
/// Establishes a catalog session on top of a <see cref="Renci.SshNet.SftpClient"/>.
/// The SSH transport, the key exchange and the SFTP protocol belong to SSH.NET; this class
/// maps the negotiated state onto the catalog session contract and onto the SkyCD exception
/// semantics, and enforces host-key trust through <see cref="SftpHostKeyService"/>.
/// </summary>
public sealed class SftpCatalogConnector : IRemoteCatalogConnector
{
    private readonly SftpHostKeyService hostKeys;
    private readonly Func<string, object> resolveEmoji;

    public SftpCatalogConnector() : this(FtpInternetSource.IconUnavailable)
    {
    }

    internal SftpCatalogConnector(Func<string, object> resolveEmoji)
        : this(new SftpHostKeyService(SftpHostKeyFileStore.Default, ProbeServer), resolveEmoji)
    {
    }

    internal SftpCatalogConnector(SftpHostKeyService hostKeys)
        : this(hostKeys, FtpInternetSource.IconUnavailable)
    {
    }

    private SftpCatalogConnector(SftpHostKeyService hostKeys, Func<string, object> resolveEmoji)
    {
        this.hostKeys = hostKeys ?? throw new ArgumentNullException(nameof(hostKeys));
        this.resolveEmoji = resolveEmoji ?? throw new ArgumentNullException(nameof(resolveEmoji));
    }

    /// <summary>
    /// Moves host-key persistence onto the host's application-scoped plugin storage so trust survives restarts
    /// and is independent of the open catalog. Any keys already trusted in the legacy JSON file are migrated once.
    /// </summary>
    internal void UseAppStorage(SkyCD.SDK.Capabilities.Storage.IPluginAppStorageApi storage)
    {
        ArgumentNullException.ThrowIfNull(storage);

        var store = new SftpHostKeyStorageStore(storage.OpenCollection("sftp-known-hosts"));
        store.MigrateFrom(SftpHostKeyFileStore.Default);
        hostKeys.UseStore(store);
    }

    internal static SftpHostKeyInfo ProbeServer(string host, int port, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        SftpHostKeyInfo? presented = null;
        using var client = new SftpClient(new PasswordConnectionInfo(host, port, "skycd-hostkey-probe", string.Empty)
        {
            Timeout = TimeSpan.FromSeconds(SftpCatalogConnector.ConnectTimeoutSeconds),
        })
        {
            OperationTimeout = TimeSpan.FromSeconds(SftpCatalogConnector.TransferTimeoutSeconds),
        };

        client.HostKeyReceived += (_, e) =>
        {
            presented = new SftpHostKeyInfo(SftpHostKeyInfo.FormatFingerprint(e.FingerPrintSHA256), e.HostKeyName);
            e.CanTrust = true;
        };

        try
        {
            client.Connect();
            client.Disconnect();
        }
        catch (SshAuthenticationException) when (presented is not null)
        {
            // The probe only needs the key exchange; a rejected probe login is expected.
        }
        catch (SshException) when (presented is not null)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new RemoteConnectionException("sftp", $"{host}:{port}", ex);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return presented ?? throw new RemoteConnectionException("sftp", $"{host}:{port}");
    }

    internal SftpHostKeyService HostKeys => hostKeys;

    public object Icon => resolveEmoji("🔑");

    public string Scheme => "sftp";

    public int DefaultPort => 22;

    /// <summary>SSH provides its own transport security; FTPS TLS modes do not apply.</summary>
    public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Off;

    public StringComparer PathComparer => StringComparer.Ordinal;

    public string NormalizePath(string? path) => FtpPath.Normalize(path);

    public bool CanConfirmCredentials(RemoteCredentials credentials) =>
        !string.IsNullOrWhiteSpace(credentials.Username) &&
        (credentials.AuthMethod == RemoteAuthMethod.PrivateKey
            ? !string.IsNullOrWhiteSpace(credentials.KeyFilePath)
            : !string.IsNullOrWhiteSpace(credentials.Password));

    public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials)
    {
        ArgumentNullException.ThrowIfNull(credentials);

        var username = credentials.Username?.Trim() ?? string.Empty;
        if (credentials.AuthMethod == RemoteAuthMethod.PrivateKey)
        {
            if (username.Length == 0 || string.IsNullOrWhiteSpace(credentials.KeyFilePath))
            {
                throw new RemoteAuthenticationException("sftp");
            }

            return (username, string.Empty);
        }

        if (username.Length == 0 || string.IsNullOrEmpty(credentials.Password))
        {
            throw new RemoteAuthenticationException("sftp");
        }

        return (username, credentials.Password);
    }

    public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null, string? detail = null)
    {
        return new RemoteConnectionException("sftp", $"{location.Host}:{location.Port}", cause,
            detail is null ? null : $" ({detail})");
    }

    /// <summary>Seconds the SSH handshake and authentication may take before it is treated as a disconnect.</summary>
    internal const int ConnectTimeoutSeconds = 15;

    /// <summary>Seconds an SFTP request may stall before it is treated as a disconnect.</summary>
    internal const int TransferTimeoutSeconds = 20;

    public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(credentials);

        var resolved = ResolveCredentials(credentials);
        cancellationToken.ThrowIfCancellationRequested();

        var client = CreateClient(location, resolved.Username, credentials);
        var hostKeyState = SftpHostKeyState.Unknown;
        string? hostKeyFingerprint = null;
        client.HostKeyReceived += (_, e) =>
        {
            hostKeyFingerprint = SftpHostKeyInfo.FormatFingerprint(e.FingerPrintSHA256);
            hostKeyState = hostKeys.Evaluate(location.Host, location.Port, hostKeyFingerprint);
            e.CanTrust = hostKeyState == SftpHostKeyState.Trusted;
        };

        try
        {
            // SSH.NET owns the transport handshake, the key exchange and the authentication.
            client.Connect();
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            client.Dispose();
            throw;
        }
        catch (Exception ex)
        {
            client.Dispose();

            if (hostKeyFingerprint is not null && hostKeyState != SftpHostKeyState.Trusted)
            {
                throw new RemoteHostKeyException(
                    $"{location.Host}:{location.Port}",
                    hostKeyFingerprint,
                    hostKeyState == SftpHostKeyState.Changed);
            }

            throw TranslateConnectFailure(ex, location, cancellationToken);
        }

        return new SftpRemoteSession(client, location, cancellationToken);
    }

    private static SftpClient CreateClient(RemoteLocation location, string username, RemoteCredentials credentials)
    {
        ConnectionInfo connectionInfo;
        if (credentials.AuthMethod == RemoteAuthMethod.PrivateKey)
        {
            PrivateKeyFile keyFile;
            try
            {
                keyFile = string.IsNullOrEmpty(credentials.KeyFilePassphrase)
                    ? new PrivateKeyFile(credentials.KeyFilePath!)
                    : new PrivateKeyFile(credentials.KeyFilePath!, credentials.KeyFilePassphrase);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new RemoteAuthenticationException("sftp");
            }

            connectionInfo = new PrivateKeyConnectionInfo(location.Host, location.Port, username, keyFile);
        }
        else
        {
            connectionInfo = new PasswordConnectionInfo(location.Host, location.Port, username, credentials.Password!);
        }

        connectionInfo.Timeout = TimeSpan.FromSeconds(ConnectTimeoutSeconds);
        return new SftpClient(connectionInfo)
        {
            OperationTimeout = TimeSpan.FromSeconds(TransferTimeoutSeconds),
        };
    }

    /// <summary>Maps a connect failure onto the SkyCD SFTP exception semantics.</summary>
    internal static Exception TranslateConnectFailure(
        Exception exception,
        RemoteLocation location,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (exception is SshAuthenticationException)
        {
            return new RemoteAuthenticationException("sftp");
        }

        return ConnectionFailed(exception, location, cancellationToken);
    }

    /// <summary>Maps a listing failure onto the SkyCD SFTP exception semantics.</summary>
    internal static Exception TranslateListingFailure(
        Exception exception,
        string path,
        RemoteLocation location,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (exception is SshAuthenticationException)
        {
            return new RemoteAuthenticationException("sftp");
        }

        if (exception is SftpPathNotFoundException)
        {
            return new RemoteDirectoryNotFoundException(path);
        }

        if (exception is SftpPermissionDeniedException)
        {
            return new RemoteListingNotSupportedException(path, "list-directory", "sftp");
        }

        return ConnectionFailed(exception, location, cancellationToken);
    }

    /// <summary>Builds the connection exception the scan classifies as a transient disconnect.</summary>
    internal static RemoteConnectionException ConnectionFailed(
        Exception exception,
        RemoteLocation location,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var target = $"{location.Host}:{location.Port}";
        var detail = DescribeFailure(exception, location);
        return new RemoteConnectionException("sftp", target, exception, detail.Length > 0 ? " " + detail : null);
    }

    /// <summary>
    /// Builds a sanitized one-line description of a transport failure. Credentials and anything
    /// that looks like a secret are removed before the text can reach a progress log.
    /// </summary>
    internal static string DescribeFailure(Exception exception, RemoteLocation location)
    {
        var detail = exception switch
        {
            SshException => exception.Message,
            _ when exception.InnerException is not null => exception.InnerException.Message,
            _ => exception.Message,
        };

        detail = SecretSanitizer.Sanitize(detail ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
        if (detail.Length > 0 && detail.Contains(location.Host, StringComparison.OrdinalIgnoreCase))
        {
            // The target is already part of the message; do not repeat the host with the port.
            detail = detail
                .Replace(location.Host, string.Empty, StringComparison.OrdinalIgnoreCase)
                .Trim(' ', ':', '(', ')');
        }

        return detail;
    }
}

/// <summary>
/// A connected catalog session. Listings are parsed by SSH.NET; the projection onto
/// <see cref="RemoteEntry"/> keeps the catalog names, sizes, permissions and UTC timestamps.
/// Symlinked entries are resolved to their target path so the scanner's shared visited-identity
/// logic treats symlinked directories as cycle candidates.
/// </summary>
internal sealed class SftpRemoteSession : IRemoteCatalogFileSession
{
    private readonly SftpClient client;
    private readonly RemoteLocation location;
    private readonly CancellationToken cancellationToken;
    private readonly Dictionary<string, string> directoryTargets = new(StringComparer.Ordinal);
    private SftpReadLinkChannel? linkChannel;
    private bool linkChannelUnavailable;

    internal SftpRemoteSession(
        SftpClient client,
        RemoteLocation location,
        CancellationToken cancellationToken)
    {
        this.client = client;
        this.location = location;
        this.cancellationToken = cancellationToken;
    }

    public IReadOnlyList<RemoteEntry> ListDirectory(string path)
    {
        var normalized = FtpPath.Normalize(path);
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyList<ISftpFile> listing;
        try
        {
            var listingPath = directoryTargets.GetValueOrDefault(normalized, normalized);
            listing = client.ListDirectory(listingPath).ToList();
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw SftpCatalogConnector.TranslateListingFailure(ex, normalized, location, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var entries = SftpRemoteListingMapper.Map(listing, normalized, ResolveLinkTarget);
        foreach (var entry in entries)
        {
            if (entry.IsDirectory && entry.VisitedIdentity is { } identity && identity != entry.FullName)
            {
                directoryTargets[entry.FullName] = identity;
            }
        }

        return entries;
    }

    public async Task CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await using var source = client.OpenRead(FtpPath.Normalize(path));
        await source.CopyToAsync(destination, cancellationToken).ConfigureAwait(false);
    }

    public void Dispose()
    {
        try
        {
            linkChannel?.Dispose();
            client.Disconnect();
        }
        catch (Exception)
        {
            // A session that cannot say goodbye is already gone; disposal must not throw.
        }

        client.Dispose();
    }

    /// <summary>Resolves one symlink to its target entry, or null when the link is dangling.</summary>
    private ISftpFile? ResolveLinkTarget(ISftpFile link)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // REALPATH can resolve the link on some servers. Others return the alias
            // and GET then returns its LSTAT attributes.
            var target = client.Get(link.FullName);
            return target.IsSymbolicLink ? ReadLinkChain(target) : target;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private ISftpFile? ReadLinkChain(ISftpFile link)
    {
        if (linkChannelUnavailable)
        {
            return null;
        }

        if (linkChannel is null)
        {
            try
            {
                linkChannel = new SftpReadLinkChannel(client, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                linkChannelUnavailable = true;
                return null;
            }
        }

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var resolved = "/";
        var pending = new LinkedList<string>(link.FullName.Split('/', StringSplitOptions.RemoveEmptyEntries));
        var remainingLinks = 40;
        ISftpFile? entry = null;
        while (pending.First is { } segment)
        {
            cancellationToken.ThrowIfCancellationRequested();
            pending.RemoveFirst();
            if (segment.Value == ".")
            {
                continue;
            }

            if (segment.Value == "..")
            {
                resolved = resolved[..Math.Max(1, resolved.LastIndexOf('/'))];
                entry = null;
                continue;
            }

            var path = resolved == "/" ? "/" + segment.Value : resolved + "/" + segment.Value;
            entry = path == link.FullName ? link : client.Get(path);
            if (!entry.IsSymbolicLink)
            {
                resolved = entry.FullName;
                continue;
            }

            // Include the remaining path so a finite path can traverse the same link twice.
            if (remainingLinks-- == 0 ||
                !visited.Add(entry.FullName + "\0" + string.Join('/', pending)) ||
                linkChannel.GetTarget(entry.FullName, cancellationToken) is not { } target ||
                target.Contains('\0'))
            {
                return null;
            }

            if (target.StartsWith('/'))
            {
                resolved = "/";
            }

            entry = null;
            var parts = target.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (var index = parts.Length - 1; index >= 0; index--)
            {
                pending.AddFirst(parts[index]);
            }
        }

        return entry ?? client.Get(resolved);
    }
}
