using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed partial class FtpInternetSource
{
    IReadOnlyList<RemoteEntry> IRemoteCatalogSession.ListDirectory(string path)
    {
        var (connection, remotePath) = ResolveTransferPath(path);
        using var session = connection.Transport.Connect(connection.Settings.Location, connection.Settings.Credentials, CancellationToken.None);
        return session.ListDirectory(remotePath);
    }

    async Task IRemoteCatalogFileSession.CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken)
    {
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
