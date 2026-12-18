using SkyCD.SDK.Capabilities.Sources;
using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.TestSupport;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class FtpCatalogIntegrationTests
{
    [Fact]
    public async Task ReopeningARegisteredFolderKeepsItsRecordsWithoutReconnecting()
    {
        using var workspace = new TestWorkspace();
        Directory.CreateDirectory(workspace.GetPath("docs"));
        await File.WriteAllTextAsync(Path.Combine(workspace.Root, "docs", "my file.txt"), "hello");
        const string password = "test-app-password";
        using var server = new LocalFtpServer(workspace.Root, "reader", password);
        var address = $"ftp://127.0.0.1:{server.Port}/";
        var location = new RemoteLocation("ftp", "127.0.0.1", server.Port, "/", address);
        var settings = FtpInternetSource.CreateSettings(location, new RemoteCredentials("reader", password, false));
        var folder = new CatalogRecord("source", "Remote folder", CatalogRecordKind.Folder)
        {
            SourceType = "ftp",
            Properties = new Dictionary<string, object?> { [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = settings.ToDictionary(setting => setting.Key, setting => (object?)setting.Value) }
        };
        var firstCatalog = new LiveSourceRegistrationTests.TestCatalog();
        var source = new FtpInternetSource([new FtpCatalogConnector(RemoteCatalogTestSetup.Icons)], firstCatalog);

        await source.RegisterAsync(folder, new LiveSourceRegistrationTests.TestToken(), CancellationToken.None);

        var file = Assert.Single(firstCatalog.Writes, write => write.Record.Kind == CatalogRecordKind.File).Record;
        Assert.Equal("docs/my file.txt", file.Path);
        Assert.Equal(5, file.Size);
        Assert.DoesNotContain(file.Properties, property => Equals(password, property.Value));
        var state = Assert.Single(firstCatalog.Writes, write => write.Record.Kind == CatalogRecordKind.Folder).Record;
        var restored = folder with { Properties = new Dictionary<string, object?> { [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = LiveSourceConfiguration.Read(folder.Properties).Concat(LiveSourceConfiguration.Read(state.Properties)).ToDictionary() } };
        server.Dispose();

        var reopenedCatalog = new LiveSourceRegistrationTests.TestCatalog();
        var reopened = new FtpInternetSource([new FtpCatalogConnector(RemoteCatalogTestSetup.Icons)], reopenedCatalog);
        await reopened.RegisterAsync(restored, new LiveSourceRegistrationTests.TestToken(), CancellationToken.None);

        Assert.Empty(reopenedCatalog.Writes);
        Assert.Empty(reopenedCatalog.Deletes);
    }
}
