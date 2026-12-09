using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Services;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class LiveSourceRegistrationTests
{
    [Fact]
    public async Task RegistrationImportsRemoteTreeAndRemovesOnlyMissingEntriesFromItsFolder()
    {
        var catalog = new TestCatalog();
        var provider = new FtpInternetSource([new TestConnector()], catalog);
        var location = new RemoteLocation("ftp", "example.com", 21, "/pub", "ftp://example.com/pub");
        var settings = FtpInternetSource.CreateSettings(location, new RemoteCredentials(null, null, anonymous: true));
        var folder = new CatalogRecord("source", "Feed", CatalogRecordKind.Folder)
        {
            SourceType = "ftp",
            Properties = settings.ToDictionary(setting => setting.Key, setting => (object?)setting.Value)
        };
        var token = new TestToken();

        await provider.RegisterAsync(folder, token, CancellationToken.None);

        var entry = Assert.Single(catalog.Writes, write => write.Record.Kind == CatalogRecordKind.File);
        Assert.Same(token, entry.Token);
        Assert.Equal("nested/report.txt", entry.Record.Path);
        Assert.Equal(42, entry.Record.Size);
        Assert.Equal((token, "/pub/old.txt"), Assert.Single(catalog.Deletes));

        var initialScan = Assert.Single(catalog.Writes, write => write.Record.Kind == CatalogRecordKind.Folder);
        catalog.Writes.Clear();
        catalog.Deletes.Clear();
        await provider.RegisterAsync(folder with
        {
            Properties = folder.Properties.Concat(initialScan.Record.Properties).ToDictionary()
        }, token, CancellationToken.None);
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

    private sealed class TestToken : ICatalogMediaToken;

    private sealed class TestConnector : IRemoteCatalogConnector
    {
        public string Scheme => "ftp";
        public int DefaultPort => 21;
        public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Off;
        public StringComparer PathComparer => StringComparer.Ordinal;
        public object Icon => this;
        public string NormalizePath(string? path) => path ?? "/";
        public bool CanConfirmCredentials(RemoteCredentials credentials) => true;
        public (string Username, string Password) ResolveCredentials(RemoteCredentials credentials) => ("anonymous", "");
        public RemoteConnectionException ConnectionFailed(RemoteLocation location, Exception? cause = null, string? detail = null) =>
            new(Scheme, location.PublicUrl, cause, detail);
        public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials,
            CancellationToken cancellationToken) => new TestSession();

        private sealed class TestSession : IRemoteCatalogSession
        {
            public IReadOnlyList<RemoteEntry> ListDirectory(string path) => path switch
            {
                "/pub" => [new("nested", "/pub/nested", "/pub", true, 0, null, null)],
                "/pub/nested" => [new("report.txt", "/pub/nested/report.txt", "/pub/nested", false, 42, null, null)],
                _ => throw new InvalidOperationException(path),
            };

            public void Dispose()
            {
            }
        }
    }

    private sealed class TestCatalog : ICatalogService
    {
        public List<(ICatalogMediaToken Token, CatalogRecord Record)> Writes { get; } = [];
        public List<(ICatalogMediaToken Token, string Id)> Deletes { get; } = [];
        public string? OpenedCatalogPath => null;

        public async IAsyncEnumerable<CatalogRecord> ReadDocumentsAsync(
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            await Task.CompletedTask;
            foreach (var owner in new[] { "source", "other-source" })
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return new CatalogRecord(owner + "-old", "old.txt", CatalogRecordKind.File)
                {
                    Properties = new Dictionary<string, object?>
                    {
                        ["skycd.ftp_source_folder"] = owner,
                        ["skycd.ftp_record_id"] = "/pub/old.txt"
                    }
                };
            }
        }

        public Task ReplaceDocumentsAsync(IAsyncEnumerable<CatalogRecord> documents,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpsertAsync(ICatalogMediaToken token, CatalogRecord record, CancellationToken cancellationToken = default)
        {
            Writes.Add((token, record));
            return Task.CompletedTask;
        }

        public Task DeleteAsync(ICatalogMediaToken token, string sourceRecordId, CancellationToken cancellationToken = default)
        {
            Deletes.Add((token, sourceRecordId));
            return Task.CompletedTask;
        }
    }
}
