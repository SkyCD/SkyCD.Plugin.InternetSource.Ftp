using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.InternetSource.Ftp.Views;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed class FtpInternetSource : IRemoteCatalogConnectorProvider, IRemoteConnectionUiCapability
{
    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; } =
    [
        new FtpCatalogConnector(),
        new FtpCatalogConnector("ftps", 990, RemoteTlsMode.Implicit),
        new SftpCatalogConnector()
    ];

    public IReadOnlyCollection<string> Schemes { get; } = ["ftp", "ftps", "sftp"];


    public object? CreateConnectionFields(RemoteConnectionUiContext context)
    {
        if (!string.Equals(context.Scheme, "sftp", StringComparison.OrdinalIgnoreCase))
        {
            return new FtpConnectionFields { DataContext = context.TlsSettings };
        }

        return context.Endpoint is not { } endpoint || Connectors.OfType<SftpCatalogConnector>().FirstOrDefault() is not { } sftp
            ? null
            : new SftpHostKeyFields { DataContext = new SftpHostKeyFieldsViewModel(endpoint, sftp.HostKeys) };
    }

    public object? CreateConnectionActions(RemoteConnectionUiContext context) => context.CreateStandardAction();
}
