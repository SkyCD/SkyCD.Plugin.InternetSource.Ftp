using SkyCD.SDK.Properties;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using SkyCD.Plugin.InternetSource.Ftp.Configuration;
using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.InternetSource.Ftp.Views;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed partial class FtpInternetSource
{
    private const string RemoteRecordId = "skycd.ftp_record_id";
    private const string RemoteSourceFolder = "skycd.ftp_source_folder";
    private static readonly string InitialScanComplete = JsonNamingPolicy.CamelCase.ConvertName(nameof(FtpSourceConfiguration.InitialScanComplete));
    private readonly ICatalogCollection? catalog;
    private readonly ConcurrentDictionary<string, RegisteredConnection> registered = new(StringComparer.Ordinal);

    public LiveSourceType Type => LiveSourceType.InternetSource;
    public System.Type ConfigurationModelType => typeof(FtpSourceConfiguration);

    public IReadOnlyCollection<string> SupportedFolderTypes => Connectors.Select(connector => connector.Scheme).ToArray();
    public string[] SecretPropertiesNames =>
    [
        $"{KnownPropertyKeys.LiveSourceConfiguration}.username",
        $"{KnownPropertyKeys.LiveSourceConfiguration}.password",
        $"{KnownPropertyKeys.LiveSourceConfiguration}.keyFilePath",
        $"{KnownPropertyKeys.LiveSourceConfiguration}.keyFilePassphrase",
    ];

    public Task<ILiveSourceConfigurationArea> CreateConfigurationAreaAsync(string folderType, string? catalogPath,
        string? catalogParentId, ILiveSourceConfigurationModel? initialConfiguration, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connector = Connectors.FirstOrDefault(connector => connector.Scheme == folderType)
            ?? throw new ArgumentOutOfRangeException(nameof(folderType), folderType, "Unsupported source type.");
        return Task.FromResult<ILiveSourceConfigurationArea>(new RemoteSourceSetupView(connector, initialConfiguration as FtpSourceConfiguration));
    }

    internal static IReadOnlyDictionary<string, string?> CreateSettings(RemoteLocation location, RemoteCredentials credentials,
        bool syncEnabled = false)
    {
        return new Dictionary<string, string?>
        {
            ["connectionType"] = location.Scheme,
            ["host"] = location.Host,
            ["port"] = location.Port.ToString(CultureInfo.InvariantCulture),
            ["path"] = location.Path,
            ["username"] = credentials.Anonymous ? null : credentials.Username,
            ["password"] = credentials.Anonymous || credentials.AuthMethod != RemoteAuthMethod.Password ? null : credentials.Password,
            ["anonymous"] = credentials.Anonymous.ToString(),
            ["tlsMode"] = location.TlsMode.ToString(),
            ["authMethod"] = credentials.Anonymous ? nameof(RemoteAuthMethod.Password) : credentials.AuthMethod.ToString(),
            ["keyFilePath"] = !credentials.Anonymous && credentials.AuthMethod == RemoteAuthMethod.PrivateKey ? credentials.KeyFilePath : null,
            ["keyFilePassphrase"] = !credentials.Anonymous && credentials.AuthMethod == RemoteAuthMethod.PrivateKey ? credentials.KeyFilePassphrase : null,
            ["isEnabled"] = syncEnabled.ToString(),
        };
    }

    public async Task RegisterAsync(CatalogItem folder, CancellationToken cancellationToken)
    {
        if (catalog is null || Connectors.FirstOrDefault(connector => connector.Scheme == folder.SourceType) is not { } connector)
        {
            return;
        }

        var configuration = folder.Properties.GetValue<FtpSourceConfiguration>(KnownPropertyKeys.LiveSourceConfiguration);
        if (configuration is null ||
            configuration.ConnectionType != connector.Scheme ||
            configuration.Host is not { } host || Uri.CheckHostName(host) == UriHostNameType.Unknown ||
            configuration.Port is < 1 or > 65535 || configuration.Path is not { } path)
        {
            return;
        }

        var location = new RemoteLocation(connector.Scheme, host, configuration.Port, connector.NormalizePath(path),
            new UriBuilder(connector.Scheme, host, configuration.Port).Uri.AbsoluteUri, configuration.TlsMode);
        var credentials = new RemoteCredentials(configuration.Username, configuration.Password, configuration.Anonymous,
            configuration.AuthMethod, configuration.KeyFilePath, configuration.KeyFilePassphrase);
        var connection = new ConnectionSettings(location, credentials);

        var scanned = configuration.InitialScanComplete;
        if (scanned && !configuration.IsEnabled)
        {
            registered[folder.Id] = new( connector, connection);
            return;
        }

        var records = await Task.Run(() => ReadRecords(connector, connection.Location, connection.Credentials,
            folder.Id, cancellationToken), cancellationToken).ConfigureAwait(false);
        using var repository = catalog.Active;
        foreach (var record in records.Values)
        {
            await repository.Items.UpsertAsync(record, cancellationToken).ConfigureAwait(false);
        }

        await foreach (var record in repository.Items.GetAll(cancellationToken).ConfigureAwait(false))
        {
            if (Equals(record.Properties.GetValueOrDefault(RemoteSourceFolder), folder.Id) &&
                record.Properties.GetValueOrDefault(RemoteRecordId) is string id && !records.ContainsKey(id))
            {
                await repository.Items.DeleteAsync(record.Id, cancellationToken).ConfigureAwait(false);
            }
        }

        if (!scanned)
        {
            await repository.Items.UpsertAsync(folder with
            {
                Properties = new SkyCD.SDK.Properties.PropertiesCollection
                {
                    [KnownPropertyKeys.LiveSourceConfiguration] = new Dictionary<string, object?> { [InitialScanComplete] = true }
                }
            }, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        registered[folder.Id] = new( connector, connection);
    }

    private sealed record ConnectionSettings(RemoteLocation Location, RemoteCredentials Credentials);

    private static Dictionary<string, CatalogItem> ReadRecords(IFtpTransport connector, RemoteLocation location,
        RemoteCredentials credentials, string folderId, CancellationToken cancellationToken)
    {
        var records = new Dictionary<string, CatalogItem>(connector.PathComparer);
        var pending = new Stack<(string Directory, string Prefix)>();
        var visited = new HashSet<string>(connector.PathComparer) { location.Path };
        pending.Push((location.Path, string.Empty));
        using var session = connector.Connect(location, credentials, cancellationToken);
        while (pending.TryPop(out var folder))
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var entry in session.ListDirectory(folder.Directory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name) || entry.Name is "." or ".." || entry.Name.Contains('/') ||
                    entry.Name.Any(char.IsControl))
                {
                    continue;
                }

                var path = folder.Prefix + entry.Name;
                if (entry.IsDirectory)
                {
                    if (visited.Add(entry.VisitedIdentity ?? entry.FullName))
                    {
                        pending.Push((entry.FullName, path + "/"));
                    }
                    continue;
                }

                var properties = entry.Properties is { } sourceProperties
                    ? new Dictionary<string, object?>(sourceProperties) : new Dictionary<string, object?>();
                var transferPath = "/" + folderId + location.Path.TrimEnd('/') + "/" + path;
                properties[RemoteRecordId] = transferPath;
                properties[KnownPropertyKeys.LiveSourceRecordId] = transferPath;
                properties[RemoteSourceFolder] = folderId;
                properties["RemotePath"] = entry.FullName;
                properties["RealPath"] = entry.DirectoryPath;
                if (entry.Permission is not null)
                {
                    properties["Permission"] = entry.Permission;
                }

                if (entry.ModifiedUtc is { } modified)
                {
                    properties["FileDateTime"] = modified.ToString("O", CultureInfo.InvariantCulture);
                }
                const string pluginId = "SkyCD.Plugin.InternetSource.Ftp";
                var identity = $"4:live{pluginId.Length}:{pluginId}{folderId.Length}:{folderId}{transferPath.Length}:{transferPath}";
                var itemId = "source-" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
                records[transferPath] = new CatalogItem(itemId, entry.Name, CatalogItemKind.File)
                {
                    ParentId = folderId,
                    Path = path,
                    Size = entry.Size,
                    Properties = new SkyCD.SDK.Properties.PropertiesCollection(properties),
                };
            }
        }

        return records;
    }

    public Task UnregisterAsync(string folderId, CancellationToken cancellationToken)
    {
        registered.TryRemove(folderId, out _);
        return Task.CompletedTask;
    }

    private sealed record RegisteredConnection( IFtpTransport Transport, ConnectionSettings Settings);
}
