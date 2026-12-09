using System;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed partial class FtpInternetSource : IRemoteCatalogConnectorProvider, ILiveSource, SkyCD.SDK.Capabilities.IHasSecretProperties
{
    public FtpInternetSource(IPluginIconResolver iconResolver, IPluginDatabaseService settingsStorage, ICatalogService? catalog = null)
    {
        ArgumentNullException.ThrowIfNull(iconResolver);
        ArgumentNullException.ThrowIfNull(settingsStorage);
        this.catalog = catalog;
        Connectors =
        [
            new FtpCatalogConnector(iconResolver),
            new FtpCatalogConnector("ftps", 990, RemoteTlsMode.Implicit, iconResolver),
            new SftpCatalogConnector(iconResolver, settingsStorage),
        ];
    }

    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; }

    internal FtpInternetSource(IReadOnlyList<IRemoteCatalogConnector> connectors, ICatalogService catalog)
    {
        Connectors = connectors;
        this.catalog = catalog;
    }

    public IReadOnlyCollection<string> Schemes { get; } = ["ftp", "ftps", "sftp"];
}
