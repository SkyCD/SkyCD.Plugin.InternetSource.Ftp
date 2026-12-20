using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Models;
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
        var folder = new CatalogItem("source", "Remote folder", CatalogItemKind.Folder)
        {
            SourceType = "ftp",
            Properties = new SkyCD.SDK.Properties.PropertiesCollection(LiveSourceRegistrationTests.CreateConfigurationProperties(settings))
        };
        var firstCatalog = new LiveSourceRegistrationTests.TestCatalog();
        var source = new FtpInternetSource([new FtpCatalogConnector(RemoteCatalogTestSetup.Icons)], firstCatalog);

        await source.RegisterAsync(folder, CancellationToken.None);

        var file = Assert.Single(firstCatalog.Writes, write => write.Kind == CatalogItemKind.File);
        Assert.Equal("docs/my file.txt", file.Path);
        Assert.Equal(5, file.Size);
        Assert.DoesNotContain(file.Properties, property => Equals(password, property.Value));
        var state = Assert.Single(firstCatalog.Writes, write => write.Kind == CatalogItemKind.Folder);
        var restored = folder with { Properties = new SkyCD.SDK.Properties.PropertiesCollection(LiveSourceRegistrationTests.ApplyConfigurationPatch(folder, state)) };
        server.Dispose();

        var reopenedCatalog = new LiveSourceRegistrationTests.TestCatalog();
        var reopened = new FtpInternetSource([new FtpCatalogConnector(RemoteCatalogTestSetup.Icons)], reopenedCatalog);
        await reopened.RegisterAsync(restored, CancellationToken.None);

        Assert.Empty(reopenedCatalog.Writes);
        Assert.Empty(reopenedCatalog.Deletes);
    }
}
