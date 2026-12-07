using System;
using System.Collections.Generic;
using System.Linq;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.InternetSource.Ftp.Views;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed class FtpInternetSource : IRemoteCatalogConnectorProvider, IRemoteConnectionUiCapability, IPluginAppStorageConsumer
{
    public FtpInternetSource() : this(IconUnavailable)
    {
    }

    public FtpInternetSource(IPluginIconResolver iconResolver)
        : this((iconResolver ?? throw new ArgumentNullException(nameof(iconResolver))).ResolveEmoji)
    {
    }

    private FtpInternetSource(Func<string, object> resolveEmoji)
    {
        Connectors =
        [
            new FtpCatalogConnector(resolveEmoji),
            new FtpCatalogConnector("ftps", 990, RemoteTlsMode.Implicit, certificateValidation: null, resolveEmoji: resolveEmoji),
            new SftpCatalogConnector(resolveEmoji),
        ];
    }

    internal static object IconUnavailable(string emoji) => throw new PluginIconResolutionException(emoji);

    public IReadOnlyList<IRemoteCatalogConnector> Connectors { get; }

    /// <summary>
    /// Points the SFTP connector's host-key trust at the host's durable, catalog-independent application storage.
    /// Trust and changed-key verification are unchanged; only where the confirmed keys live moves.
    /// </summary>
    public void InitializeAppStorage(IPluginAppStorageApi storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        foreach (var sftp in Connectors.OfType<SftpCatalogConnector>())
        {
            sftp.UseAppStorage(storage);
        }
    }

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
