using System;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed partial class FtpInternetSource : ILiveSource, SkyCD.SDK.Capabilities.IHasSecretProperties, IRemoteCatalogFileSession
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

    internal IReadOnlyList<IFtpTransport> Connectors { get; }

    internal FtpInternetSource(IReadOnlyList<IFtpTransport> connectors, ICatalogService catalog)
    {
        Connectors = connectors;
        this.catalog = catalog;
    }
}
