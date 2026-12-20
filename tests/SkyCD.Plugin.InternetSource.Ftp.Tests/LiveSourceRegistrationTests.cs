using System.Globalization;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;
using System.Text.Json;
using SkyCD.Plugin.InternetSource.Ftp.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;
using SkyCD.SDK.Services;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class LiveSourceRegistrationTests
{
    [Fact]
    public void SetupPreservesPrivateKeyConnectionFieldsAndMarksCredentialsSecret()
    {
        var location = new RemoteLocation("sftp", "example.com", 2222, "/files", "sftp://example.com:2222/files");
        var settings = FtpInternetSource.CreateSettings(location,
            new RemoteCredentials("alice", "unused", false, RemoteAuthMethod.PrivateKey, "/keys/id", "passphrase"), true);
        var properties = CreateConfigurationProperties(settings);
        var configuration = Assert.IsType<FtpSourceConfiguration>(properties[SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration]);
        Assert.Equal("sftp", configuration.ConnectionType);
        Assert.Equal("example.com", configuration.Host);
        Assert.Equal(2222, configuration.Port);
        Assert.Equal("/files", configuration.Path);
        Assert.Equal("alice", configuration.Username);
        Assert.Null(configuration.Password);
        Assert.Equal(RemoteAuthMethod.PrivateKey, configuration.AuthMethod);
        Assert.Equal("/keys/id", configuration.KeyFilePath);
        Assert.Equal("passphrase", configuration.KeyFilePassphrase);
        Assert.True(configuration.IsEnabled);
        var source = new FtpInternetSource([new TestConnector()], new TestCatalog());
        Assert.Contains("skycd.live_source_configuration.username", source.SecretPropertiesNames);
        Assert.Contains("skycd.live_source_configuration.password", source.SecretPropertiesNames);
        Assert.Contains("skycd.live_source_configuration.keyFilePassphrase", source.SecretPropertiesNames);
    }

    [Fact]
    public async Task RegistrationImportsRemoteTreeAndRemovesOnlyMissingEntriesFromItsFolder()
    {
        var catalog = new TestCatalog();
        var provider = new FtpInternetSource([new TestConnector()], catalog);
        var location = new RemoteLocation("ftp", "example.com", 21, "/pub", "ftp://example.com/pub");
        var settings = FtpInternetSource.CreateSettings(location, new RemoteCredentials(null, null, anonymous: true));
        var folder = new CatalogItem("source", "Feed", CatalogItemKind.Folder)
        {
            SourceType = "ftp",
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(LiveSourceRegistrationTests.CreateConfigurationProperties(settings))
        };
        var token = new TestToken(catalog);

        await provider.RegisterAsync(folder, token, CancellationToken.None);

        var entry = Assert.Single(catalog.Writes, write => write.Record.Kind == CatalogItemKind.File);
        Assert.Same(token, entry.Token);
        Assert.Equal("nested/report.txt", entry.Record.Path);
        Assert.Equal(42, entry.Record.Size);
        Assert.Equal((token, "/pub/old.txt"), Assert.Single(catalog.Deletes));

        var initialScan = Assert.Single(catalog.Writes, write => write.Record.Kind == CatalogItemKind.Folder);
        catalog.Writes.Clear();
        catalog.Deletes.Clear();
        await provider.RegisterAsync(folder with
        {
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(LiveSourceRegistrationTests.ApplyConfigurationPatch(folder, initialScan.Record))
        }, token, CancellationToken.None);
        Assert.Empty(catalog.Writes);
        Assert.Empty(catalog.Deletes);

        var files = Assert.IsAssignableFrom<IRemoteCatalogFileSession>(provider);
        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<RemoteDirectoryNotFoundException>(() =>
            files.CopyFileToAsync("/source/other/report.txt", destination, CancellationToken.None));
        Assert.Empty(destination.ToArray());

        await files.CopyFileToAsync(entry.Record.Id, destination, CancellationToken.None);
        Assert.Equal(new byte[] { 42 }, destination.ToArray());

        await provider.UnregisterAsync(token, CancellationToken.None);
        await Assert.ThrowsAsync<RemoteDirectoryNotFoundException>(() =>
            files.CopyFileToAsync(entry.Record.Id, destination, CancellationToken.None));

    }

    [Fact]
    public async Task RegistrationReadsNestedFilesFromFtpServer()
    {
        using var server = new ScriptedFtpServer();
        var modified = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        var root = new ScriptedDirectory("/", modified);
        var child = new ScriptedDirectory("reports", modified);
        child.Files.Add(new ScriptedFile("annual.txt", 42, modified));
        root.Children.Add(child);
        server.Directories["/"] = root;
        server.Directories["/reports"] = child;
        var catalog = new TestCatalog();
        var provider = new FtpInternetSource([new FtpCatalogConnector(RemoteCatalogTestSetup.Icons)], catalog);
        var location = new RemoteLocation("ftp", "127.0.0.1", server.Port, "/", $"ftp://127.0.0.1:{server.Port}/");
        var settings = FtpInternetSource.CreateSettings(location, new RemoteCredentials(server.Username, server.Password, false));
        var folder = new CatalogItem("scripted", "Reports", CatalogItemKind.Folder)
        {
            SourceType = "ftp",
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(LiveSourceRegistrationTests.CreateConfigurationProperties(settings))
        };

        await provider.RegisterAsync(folder, new TestToken(catalog), CancellationToken.None);

        var file = Assert.Single(catalog.Writes, write => write.Record.Kind == CatalogItemKind.File).Record;
        Assert.Equal("/scripted/reports/annual.txt", file.Id);
        Assert.Equal("reports/annual.txt", file.Path);
        Assert.Equal(42, file.Size);
        Assert.Empty(catalog.Deletes);
    }

    [Fact]
    public async Task IncompleteListingKeepsThePreviousCatalogEntries()
    {
        var catalog = new TestCatalog();
        var provider = new FtpInternetSource([new TestConnector { FailListing = true }], catalog);
        var location = new RemoteLocation("ftp", "example.com", 21, "/pub", "ftp://example.com/pub");
        var settings = FtpInternetSource.CreateSettings(location, new RemoteCredentials(null, null, anonymous: true),
            syncEnabled: true);
        var folder = new CatalogItem("source", "Feed", CatalogItemKind.Folder)
        {
            SourceType = "ftp",
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(LiveSourceRegistrationTests.CreateConfigurationProperties(settings))
        };

        await Assert.ThrowsAsync<RemoteConnectionException>(
            () => provider.RegisterAsync(folder, new TestToken(catalog), CancellationToken.None));

        Assert.Empty(catalog.Writes);
        Assert.Empty(catalog.Deletes);
    }

    [Fact]
    public async Task SftpSetupRequiresExplicitTrustBeforeOpeningTheServer()
    {
        var provider = new FtpInternetSource(RemoteCatalogTestSetup.Icons, new RemoteCatalogTestSetup.TestSettingsStorage());
        using var page = Assert.IsType<PluginConfigurationPage>(await provider.GetFormFieldsForCreateAsync("sftp", null, null));
        var view = Assert.IsAssignableFrom<UserControl>(page.Content);
        var form = Assert.IsType<StackPanel>(view.Content);
        form.Children.OfType<TextBox>().First().Text = "example.com";
        var result = await page.AcceptAsync();
        Assert.False(result.Success);
        Assert.Contains("SSH host key", result.Error);
    }

    internal static IReadOnlyDictionary<string, object?> CreateConfigurationProperties(IReadOnlyDictionary<string, string?> settings) =>
        new Dictionary<string, object?>
        {
            [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = new FtpSourceConfiguration
            {
                ConnectionType = settings["connectionType"],
                Host = settings["host"],
                Port = int.Parse(settings["port"]!, CultureInfo.InvariantCulture),
                Path = settings["path"],
                Username = settings["username"],
                Password = settings["password"],
                Anonymous = bool.Parse(settings["anonymous"]!),
                TlsMode = Enum.Parse<RemoteTlsMode>(settings["tlsMode"]!),
                AuthMethod = Enum.Parse<RemoteAuthMethod>(settings["authMethod"]!),
                KeyFilePath = settings["keyFilePath"],
                KeyFilePassphrase = settings["keyFilePassphrase"],
                IsEnabled = bool.Parse(settings["isEnabled"]!)
            }
        };

    internal static IReadOnlyDictionary<string, object?> ApplyConfigurationPatch(CatalogItem folder, CatalogItem patch)
    {
        var configuration = Assert.IsType<FtpSourceConfiguration>(folder.Properties[SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration]);
        var fields = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object?>>(patch.Properties[SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration]);
        var json = JsonSerializer.SerializeToNode(configuration, JsonSerializerOptions.Web)!.AsObject();
        json["initialScanComplete"] = Assert.IsType<bool>(fields["initialScanComplete"]);
        return new Dictionary<string, object?>
        {
            [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = json.Deserialize<FtpSourceConfiguration>(JsonSerializerOptions.Web)
        };
    }

    internal sealed class TestToken(TestCatalog catalog) : ILiveSourceWriter
    {
        public Task UpsertAsync(CatalogItem record, CancellationToken cancellationToken = default) => catalog.UpsertAsync(this, record, cancellationToken);
        public Task DeleteAsync(string sourceRecordId, CancellationToken cancellationToken = default) => catalog.DeleteAsync(this, sourceRecordId, cancellationToken);
    }

    private sealed class TestConnector : IFtpTransport
    {
        public bool FailListing { get; init; }
        public string Scheme => "ftp";
        public int DefaultPort => 21;
        public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Off;
        public StringComparer PathComparer => StringComparer.Ordinal;
        public object Icon => this;
        public string NormalizePath(string? path) => path ?? "/";
        public bool CanConfirmCredentials(RemoteCredentials credentials) => true;
        public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials,
            CancellationToken cancellationToken) => new TestSession(FailListing);

        private sealed class TestSession(bool failListing) : IRemoteCatalogFileSession
        {
            public IReadOnlyList<RemoteEntry> ListDirectory(string path) => path switch
            {
                "/pub" => [new("nested", "/pub/nested", "/pub", true, 0, null, null)],
                "/pub/nested" when failListing => throw new RemoteConnectionException("ftp", "example.com"),
                "/pub/nested" => [new("report.txt", "/pub/nested/report.txt", "/pub/nested", false, 42, null, null)],
                _ => throw new InvalidOperationException(path),
            };

            public Task CopyFileToAsync(string path, Stream destination, CancellationToken cancellationToken)
            {
                Assert.Equal("/pub/nested/report.txt", path);
                return destination.WriteAsync(new byte[] { 42 }, cancellationToken).AsTask();
            }

            public void Dispose()
            {
            }
        }
    }

    internal sealed class TestCatalog : ICatalogCollection, ICatalog, ICatalogItemsCollection
    {
        public string Id => "test";
        public ICatalog Active => this;
        public ICatalog CreateTemporary() => throw new NotSupportedException();
        public ICatalogItemsCollection Items => this;
        public SkyCD.SDK.Properties.PropertiesCollection Properties { get; } = new();
        public Task SaveAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        ICatalog? ICatalogQueryableCollection<ICatalog>.FindById(string id) => id == Id ? this : null;
        Type IQueryable.ElementType => typeof(CatalogItem);
        System.Linq.Expressions.Expression IQueryable.Expression => QueryDocuments().Expression;
        IQueryProvider IQueryable.Provider => QueryDocuments().Provider;
        IEnumerator<ICatalog> IEnumerable<ICatalog>.GetEnumerator() => ((IEnumerable<ICatalog>)new ICatalog[] { this }).GetEnumerator();
        IEnumerator<CatalogItem> IEnumerable<CatalogItem>.GetEnumerator() => QueryDocuments().GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => QueryDocuments().GetEnumerator();
        public void Dispose() { }

        public List<(ILiveSourceWriter Token, CatalogItem Record)> Writes { get; } = [];
        public List<(ILiveSourceWriter Token, string Id)> Deletes { get; } = [];
        public string? OpenedCatalogPath => null;

        public async IAsyncEnumerable<CatalogItem> GetAll(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            foreach (var owner in new[] { "source", "other-source" })
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new CatalogItem(owner + "-old", "old.txt", CatalogItemKind.File)
                {
                    Properties = new SkyCD.SDK.Properties.PropertiesCollection
                    {
                        ["skycd.ftp_source_folder"] = owner,
                        ["skycd.ftp_record_id"] = "/pub/old.txt"
                    }
                };
            }
        }

        public Task ReplaceAsync(IAsyncEnumerable<CatalogItem> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public IQueryable<CatalogItem> QueryDocuments() => throw new NotSupportedException();

        public Task UpsertAsync(ILiveSourceWriter token, CatalogItem record, CancellationToken cancellationToken = default)
        {
            Writes.Add((token, record));
            return Task.CompletedTask;
        }

        public Task DeleteAsync(ILiveSourceWriter token, string sourceRecordId, CancellationToken cancellationToken = default)
        {
            Deletes.Add((token, sourceRecordId));
            return Task.CompletedTask;
        }
    }
}
