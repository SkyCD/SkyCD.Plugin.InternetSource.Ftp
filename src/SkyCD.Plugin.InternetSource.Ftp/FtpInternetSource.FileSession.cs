using SkyCD.SDK.Database.Catalog.Items;
using SkyCD.SDK.Database.Catalog.Properties;
using System.Linq;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.InternetSource.Ftp.Exceptions;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed partial class FtpInternetSource
{
    public async Task<bool> ExistsAsync(CatalogItem item, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (item.Kind != CatalogItemKind.File || item.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId) is not { } path)
            return false;
        try
        {
            var (connection, remotePath) = ResolveTransferPath(path);
            using var session = await Task.Run(() => connection.Transport.Connect(connection.Settings.Location,
                connection.Settings.Credentials, cancellationToken), cancellationToken).ConfigureAwait(false);
            var parent = remotePath[..Math.Max(1, remotePath.LastIndexOf('/'))];
            var entries = await Task.Run(() => session.ListDirectory(parent), cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            return entries.Any(entry => !entry.IsDirectory && connection.Transport.PathComparer.Equals(entry.FullName, remotePath));
        }
        catch (RemoteDirectoryNotFoundException)
        {
            return false;
        }
    }

    public async Task DownloadAsync(CatalogItem item, Stream destination, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = item.Kind == CatalogItemKind.File ? item.Properties.GetValue<string>(KnownPropertyKeys.LiveSourceRecordId) : null;
        if (path is null) throw new FileNotFoundException(item.Name);
        var (connection, remotePath) = ResolveTransferPath(path);
        using var session = await Task.Run(() =>
            connection.Transport.Connect(connection.Settings.Location, connection.Settings.Credentials, cancellationToken),
            cancellationToken).ConfigureAwait(false);
        if (session is not IRemoteCatalogFileSession files)
        {
            throw new RemotePlatformNotSupportedException(connection.Transport.Scheme);
        }

        await files.CopyFileToAsync(remotePath, destination, cancellationToken).ConfigureAwait(false);
    }

    void IDisposable.Dispose() => registered.Clear();

    private (RegisteredConnection Connection, string RemotePath) ResolveTransferPath(string path)
    {
        if (path.Length < 3 || !path.StartsWith('/'))
        {
            throw new RemoteDirectoryNotFoundException(path);
        }

        var separator = path.IndexOf('/', 1);
        if (separator <= 1 || !registered.TryGetValue(path[1..separator], out var connection))
        {
            throw new RemoteDirectoryNotFoundException(path);
        }

        var transport = connection.Transport;
        var remotePath = transport.NormalizePath(path[separator..]);
        var root = transport.NormalizePath(connection.Settings.Location.Path);
        var prefix = root.TrimEnd('/') + "/";
        if (!transport.PathComparer.Equals(remotePath, root) &&
            (remotePath.Length < prefix.Length || !transport.PathComparer.Equals(remotePath[..prefix.Length], prefix)))
        {
            throw new RemoteDirectoryNotFoundException(path);
        }

        return (connection, remotePath);
    }
}
