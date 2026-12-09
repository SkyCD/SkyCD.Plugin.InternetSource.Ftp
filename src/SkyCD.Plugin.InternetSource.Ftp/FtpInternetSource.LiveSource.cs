using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Ftp.Views;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.InternetSource.Ftp;

public sealed partial class FtpInternetSource
{
    private const string HostSetting = "skycd.ftp_host";
    private const string PortSetting = "skycd.ftp_port";
    private const string PathSetting = "skycd.ftp_path";
    private const string TlsSetting = "skycd.ftp_tls";
    private const string UsernameSetting = "skycd.ftp_username";
    private const string PasswordSetting = "skycd.ftp_password";
    private const string AnonymousSetting = "skycd.ftp_anonymous";
    private const string KeyFileSetting = "skycd.sftp_key_file";
    private const string KeyPassphraseSetting = "skycd.sftp_key_passphrase";
    private const string AuthMethodSetting = "skycd.sftp_auth_method";
    private const string RemoteRecordId = "skycd.ftp_record_id";
    private const string RemoteSourceFolder = "skycd.ftp_source_folder";
    private const string SyncEnabled = "skycd.ftp_sync_enabled";
    private const string InitialScanComplete = "skycd.ftp_initial_scan_complete";
    private readonly ICatalogService? catalog;

    public LiveSourceType Type => LiveSourceType.InternetSource;
    public IReadOnlyCollection<string> SupportedFolderTypes => Schemes;
    public string[] SecretPropertiesNames => [UsernameSetting, PasswordSetting, KeyFileSetting, KeyPassphraseSetting];

    public Task<PluginConfigurationPage?> GetFormFieldsForCreateAsync(string folderType, string? catalogPath,
        string? catalogParentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Connectors.FirstOrDefault(connector => connector.Scheme == folderType) is not { } connector)
        {
            return Task.FromResult<PluginConfigurationPage?>(null);
        }

        var view = new RemoteSourceSetupView(connector);
        return Task.FromResult<PluginConfigurationPage?>(new(() => view, view.AcceptAsync, view.Release));
    }

    internal static IReadOnlyDictionary<string, string?> CreateSettings(RemoteLocation location, RemoteCredentials credentials,
        bool syncEnabled = false) =>
        new Dictionary<string, string?>
        {
            [HostSetting] = location.Host,
            [PortSetting] = location.Port.ToString(CultureInfo.InvariantCulture),
            [PathSetting] = location.Path,
            [TlsSetting] = location.TlsMode.ToString(),
            [SyncEnabled] = syncEnabled.ToString(),
            [AnonymousSetting] = credentials.Anonymous.ToString(),
            [UsernameSetting] = credentials.Anonymous ? null : credentials.Username,
            [PasswordSetting] = credentials.Anonymous || credentials.AuthMethod != RemoteAuthMethod.Password ? null : credentials.Password,
            [AuthMethodSetting] = credentials.AuthMethod.ToString(),
            [KeyFileSetting] = credentials.AuthMethod == RemoteAuthMethod.PrivateKey ? credentials.KeyFilePath : null,
            [KeyPassphraseSetting] = credentials.AuthMethod == RemoteAuthMethod.PrivateKey ? credentials.KeyFilePassphrase : null,
        };

    public async Task RegisterAsync(CatalogRecord folder, ICatalogMediaToken token, CancellationToken cancellationToken)
    {
        if (catalog is null || Connectors.FirstOrDefault(connector => connector.Scheme == folder.SourceType) is not { } connector)
        {
            return;
        }

        string? Setting(string key) => folder.Properties.GetValueOrDefault(key) as string;
        var scanned = Equals(folder.Properties.GetValueOrDefault(InitialScanComplete), true);
        if (scanned && !string.Equals(Setting(SyncEnabled), bool.TrueString, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var host = Setting(HostSetting);
        if (string.IsNullOrWhiteSpace(host) || !int.TryParse(Setting(PortSetting), NumberStyles.None,
                CultureInfo.InvariantCulture, out var port) || port is < 1 or > 65535)
        {
            return;
        }

        var location = new RemoteLocation(connector.Scheme, host, port, connector.NormalizePath(Setting(PathSetting)),
            new UriBuilder(connector.Scheme, host, port).Uri.AbsoluteUri,
            Enum.TryParse<RemoteTlsMode>(Setting(TlsSetting), out var tls) ? tls : connector.DefaultTlsMode);
        var credentials = new RemoteCredentials(Setting(UsernameSetting), Setting(PasswordSetting),
            bool.TryParse(Setting(AnonymousSetting), out var anonymous) && anonymous,
            Enum.TryParse<RemoteAuthMethod>(Setting(AuthMethodSetting), out var method) ? method : RemoteAuthMethod.Password,
            Setting(KeyFileSetting), Setting(KeyPassphraseSetting));
        var records = await Task.Run(() => ReadRecords(connector, location, credentials, folder.Id, cancellationToken), cancellationToken)
            .ConfigureAwait(false);
        foreach (var record in records.Values)
        {
            await catalog.UpsertAsync(token, record, cancellationToken).ConfigureAwait(false);
        }

        await foreach (var record in catalog.ReadDocumentsAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Equals(record.Properties.GetValueOrDefault(RemoteSourceFolder), folder.Id) &&
                record.Properties.GetValueOrDefault(RemoteRecordId) is string id && !records.ContainsKey(id))
            {
                await catalog.DeleteAsync(token, id, cancellationToken).ConfigureAwait(false);
            }
        }

        if (!scanned)
        {
            await catalog.UpsertAsync(token, folder with
            {
                Properties = new Dictionary<string, object?> { [InitialScanComplete] = true }
            }, cancellationToken).ConfigureAwait(false);
        }
    }

    private static Dictionary<string, CatalogRecord> ReadRecords(IRemoteCatalogConnector connector, RemoteLocation location,
        RemoteCredentials credentials, string folderId, CancellationToken cancellationToken)
    {
        var records = new Dictionary<string, CatalogRecord>(connector.PathComparer);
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
                properties[RemoteRecordId] = entry.FullName;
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
                records[entry.FullName] = new CatalogRecord(entry.FullName, entry.Name, CatalogRecordKind.File)
                {
                    Path = path,
                    Size = entry.Size,
                    Properties = properties,
                };
            }
        }

        return records;
    }

    public Task UnregisterAsync(ICatalogMediaToken token, CancellationToken cancellationToken) => Task.CompletedTask;
}
