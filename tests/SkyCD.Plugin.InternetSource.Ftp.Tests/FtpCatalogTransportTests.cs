using System.Collections.Generic;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class FtpCatalogTransportTests
{
    private static readonly DateTime Stamp = new(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);

    private static ScriptedDirectory Tree()
    {
        var nested = new ScriptedDirectory("nested", Stamp);
        nested.Files.Add(new ScriptedFile("deep.txt", 7, Stamp));

        var docs = new ScriptedDirectory("docs", Stamp);
        docs.Files.Add(new ScriptedFile("readme.txt", 11, Stamp));
        docs.Children.Add(nested);

        var root = new ScriptedDirectory("/", Stamp);
        root.Files.Add(new ScriptedFile("top.txt", 3, Stamp));
        root.Children.Add(docs);
        return root;
    }

    private static ScriptedFtpServer Server()
    {
        var server = new ScriptedFtpServer();
        var tree = Tree();
        server.Directories["/"] = tree;
        server.Directories["/docs"] = tree.Children[0];
        server.Directories["/docs/nested"] = tree.Children[0].Children[0];
        return server;
    }

    [Fact]
    public async Task RegistrationTraversesAndMapsNestedFiles()
    {
        using var server = Server();
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        await RegisterAsync(catalog, server.Port);

        var files = catalog.Writes.Where(write => write.Record.Kind == CatalogRecordKind.File)
            .Select(write => write.Record).ToArray();
        Assert.Equal(21, files.Sum(file => file.Size));
        Assert.Contains(files, file => file.Path == "top.txt");
        Assert.Contains(files, file => file.Path == "docs/nested/deep.txt");
        var readme = Assert.Single(files, file => file.Name == "readme.txt");
        Assert.Equal(11, readme.Size);
        Assert.Equal("docs/readme.txt", readme.Path);
        Assert.Equal("/transport/docs/readme.txt", readme.Id);
        Assert.Equal("/docs", readme.Properties["RealPath"]);
        Assert.Equal("rw-r--r--", readme.Properties["Permission"]);
        Assert.Equal(Stamp.ToString("O"), readme.Properties["FileDateTime"]);
        Assert.Contains(server.Commands, command => command.StartsWith("LIST", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(server.Commands, command => !command.StartsWith("PASS ", StringComparison.Ordinal) &&
            command.Contains(server.Password, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegistrationUsesListWithOrWithoutAdvertisedFeatures(bool hasFeatures)
    {
        using var server = Server();
        server.SupportsFeat = hasFeatures;
        server.SupportsMlsd = hasFeatures;
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        await RegisterAsync(catalog, server.Port);

        Assert.Contains(catalog.Writes, write => write.Record.Name == "readme.txt");
        Assert.Contains(server.Commands, command => command.StartsWith("LIST", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task RegistrationRestrictsAListingToTheConfiguredDirectory()
    {
        using var server = Server();
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        await RegisterAsync(catalog, server.Port, "/docs");

        Assert.Contains(catalog.Writes, write => write.Record.Path == "readme.txt");
        Assert.Contains(catalog.Writes, write => write.Record.Path == "nested/deep.txt");
        Assert.DoesNotContain(catalog.Writes, write => write.Record.Name == "top.txt");
    }

    [Fact]
    public async Task RejectedCredentialsFailWithoutExposingThePassword()
    {
        using var server = Server();
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        var exception = await Assert.ThrowsAsync<RemoteAuthenticationException>(() =>
            RegisterAsync(catalog, server.Port, credentials: new RemoteCredentials("alice", "wrong-password", false)));

        Assert.DoesNotContain("wrong-password", exception.Message, StringComparison.Ordinal);
        Assert.Equal(1, server.ConnectionCount);
        Assert.Empty(catalog.Writes);
    }

    [Fact]
    public async Task AnonymousLoginUsesTheAnonymousIdentity()
    {
        using var server = new ScriptedFtpServer("anonymous", "anonymous@");
        var root = new ScriptedDirectory("/", Stamp);
        root.Files.Add(new ScriptedFile("top.txt", 3, Stamp));
        server.Directories["/"] = root;
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        await RegisterAsync(catalog, server.Port, credentials: new RemoteCredentials(null, null, true));

        Assert.Contains(catalog.Writes, write => write.Record.Name == "top.txt");
        Assert.Contains(server.Commands, command => command.StartsWith("USER anonymous", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("/gone", "/gone")]
    [InlineData("/docs/nested", "/")]
    public async Task MissingDirectoryLeavesThePreviousCatalogUntouched(string missingPath, string rootPath)
    {
        using var server = Server();
        server.MissingDirectories.Add(missingPath);
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        var exception = await Assert.ThrowsAsync<RemoteDirectoryNotFoundException>(() =>
            RegisterAsync(catalog, server.Port, rootPath));

        Assert.Contains(missingPath, exception.Message, StringComparison.Ordinal);
        Assert.Empty(catalog.Writes);
        Assert.Empty(catalog.Deletes);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/docs")]
    public async Task InterruptedListingCanBeRetriedWithoutApplyingPartialRecords(string path)
    {
        using var server = Server();
        server.DropListings.Add(path);
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        await Assert.ThrowsAsync<RemoteConnectionException>(() => RegisterAsync(catalog, server.Port));

        Assert.Empty(catalog.Writes);
        Assert.Empty(catalog.Deletes);
        server.DropListings.Remove(path);
        await RegisterAsync(catalog, server.Port);
        Assert.Contains(catalog.Writes, write => write.Record.Name == "deep.txt");
        Assert.True(server.ConnectionCount >= 2);
    }

    [Fact]
    public async Task UnreachableServerFailsWithASanitizedConnectionError()
    {
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        var exception = await Assert.ThrowsAsync<RemoteConnectionException>(() => RegisterAsync(catalog, 1));

        Assert.Contains("127.0.0.1:1", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-pass", exception.Message, StringComparison.Ordinal);
        Assert.Empty(catalog.Writes);
    }

    [Fact]
    public async Task CancellationBeforeRegistrationNeverConnects()
    {
        using var server = Server();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var catalog = new LiveSourceRegistrationTests.TestCatalog();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RegisterAsync(catalog, server.Port, cancellationToken: cancellation.Token));

        Assert.Empty(server.Commands);
        Assert.Empty(catalog.Writes);
    }

    [Fact]
    public void ConnectLineBreakInCredentialsIsRejectedBeforeAnyConnection()
    {
        using var server = Server();

        Assert.Throws<RemoteAuthenticationException>(() => new FtpCatalogConnector(RemoteCatalogTestSetup.Icons)
            .Connect(Location(server.Port, "/"), new RemoteCredentials("alice\r\nUSER root", "secret-pass", false),
                CancellationToken.None));

        Assert.Empty(server.Commands);
    }

    [Fact]
    public void Connect_TransportConfigNeverRetriesAndNormalizesTimesToUtc()
    {
        var config = FtpCatalogConnector.CreateConfig(RemoteTlsMode.Off);

        Assert.Equal(1, config.RetryAttempts);
        Assert.Equal(FluentFTP.FtpDate.UTC, config.TimeConversion);
        Assert.Equal(FluentFTP.FtpEncryptionMode.None, config.EncryptionMode);
        Assert.Equal(FluentFTP.FtpDataConnectionType.AutoPassive, config.DataConnectionType);
        Assert.Equal(FluentFTP.FtpParser.Auto, config.ListingParser);
        Assert.Equal(FluentFTP.FtpListOption.ForceList | FluentFTP.FtpListOption.SizeModify, FtpCatalogConnector.ListingOptions);
        Assert.Equal(20_000, config.ReadTimeout);
        Assert.Equal(15_000, config.ConnectTimeout);

        Assert.Equal(FluentFTP.FtpEncryptionMode.Explicit, FtpCatalogConnector.CreateConfig(RemoteTlsMode.Explicit).EncryptionMode);
        Assert.Equal(FluentFTP.FtpEncryptionMode.Implicit, FtpCatalogConnector.CreateConfig(RemoteTlsMode.Implicit).EncryptionMode);
    }

    private static Task RegisterAsync(LiveSourceRegistrationTests.TestCatalog catalog, int port,
        string path = "/", RemoteCredentials? credentials = null, CancellationToken cancellationToken = default)
    {
        var settings = FtpInternetSource.CreateSettings(Location(port, path),
            credentials ?? new RemoteCredentials("alice", "secret-pass", false));
        var folder = new CatalogRecord("transport", "Remote", CatalogRecordKind.Folder)
        {
            SourceType = "ftp",
            Properties = new Dictionary<string, object?> { [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = settings.ToDictionary(setting => setting.Key, setting => (object?)setting.Value) }
        };
        var source = new FtpInternetSource([new FtpCatalogConnector(RemoteCatalogTestSetup.Icons)], catalog);
        return source.RegisterAsync(folder, new LiveSourceRegistrationTests.TestToken(), cancellationToken);
    }

    private static RemoteLocation Location(int port, string path) =>
        new("ftp", "127.0.0.1", port, path, $"ftp://127.0.0.1:{port}{path}");
}
