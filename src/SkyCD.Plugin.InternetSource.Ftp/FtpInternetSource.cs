using SkyCD.SDK.Localization;
using System;
using SkyCD.SDK.Database.Catalog;
using System.Collections.Generic;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Sources.Live;
using SkyCD.SDK.Database.PluginData;
using SkyCD.SDK.UI;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed partial class FtpInternetSource : IInternetSourceCapability, SkyCD.SDK.Database.Catalog.Properties.Security.IHasSecretProperties, IDisposable
{
    public FtpInternetSource(IPluginIconResolver iconResolver, IPluginDatabaseService settingsStorage, ICatalogCollection? catalog = null, ITranslationService? translations = null)
    {
        translations?.RegisterCatalog(new EmbeddedTranslationCatalog(typeof(FtpInternetSource).Assembly, "SkyCD.Plugin.InternetSource.Ftp.Translations."));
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

    internal FtpInternetSource(IReadOnlyList<IFtpTransport> connectors, ICatalogCollection catalog)
    {
        Connectors = connectors;
        this.catalog = catalog;
    }
}
