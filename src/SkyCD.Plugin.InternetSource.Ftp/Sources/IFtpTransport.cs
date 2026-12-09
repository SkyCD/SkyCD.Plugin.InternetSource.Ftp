using System;
using System.Threading;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

internal interface IFtpTransport
{
    string Scheme { get; }

    int DefaultPort { get; }

    RemoteTlsMode DefaultTlsMode { get; }

    StringComparer PathComparer { get; }

    object Icon { get; }

    string NormalizePath(string? path);

    bool CanConfirmCredentials(RemoteCredentials credentials);

    IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials, CancellationToken cancellationToken);
}
