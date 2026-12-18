using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class SftpCatalogProviderTests : IDisposable
{
    private readonly TestWorkspace workspace = new();

    private string storePath => workspace.GetPath("sftp-known-hosts.json");

    [Fact]
    public void Defaults_AreRegisteredForTheSftpScheme()
    {
        var source = new FtpInternetSource(RemoteCatalogTestSetup.Icons, new RemoteCatalogTestSetup.TestSettingsStorage());
        var connector = Assert.Single(source.Connectors, transport => transport.Scheme == "sftp");

        Assert.IsType<SftpCatalogConnector>(connector);
        Assert.Equal("sftp", connector.Scheme);
        Assert.Equal(22, connector.DefaultPort);
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("a//b/../c/", "/a/c")]
    [InlineData("\\a\\b", "/a/b")]
    public void NormalizePath_IsStableDirectoryIdentity(string? path, string expected)
    {
        var connector = new SftpCatalogConnector(new SftpHostKeyService(new SftpHostKeyFileStore(storePath), SftpCatalogConnector.ProbeServer), RemoteCatalogTestSetup.Icons);

        Assert.Equal(expected, connector.NormalizePath(path));
    }

    [Fact]
    public void CanConfirmCredentials_GatesPasswordAndKeyAuthentication()
    {
        var connector = new SftpCatalogConnector(new SftpHostKeyService(new SftpHostKeyFileStore(storePath), SftpCatalogConnector.ProbeServer), RemoteCatalogTestSetup.Icons);

        Assert.False(connector.CanConfirmCredentials(new RemoteCredentials("alice", null, false)));
        Assert.False(connector.CanConfirmCredentials(new RemoteCredentials(null, "secret", false)));
        Assert.True(connector.CanConfirmCredentials(new RemoteCredentials("alice", "secret", false)));
        Assert.True(connector.CanConfirmCredentials(new RemoteCredentials("alice", "secret", true)));

        var keyAuth = new RemoteCredentials("alice", null, false, RemoteAuthMethod.PrivateKey);
        Assert.False(connector.CanConfirmCredentials(keyAuth));
        Assert.False(connector.CanConfirmCredentials(new RemoteCredentials("alice", null, false, RemoteAuthMethod.PrivateKey, "   ")));
        Assert.True(connector.CanConfirmCredentials(
            new RemoteCredentials("alice", null, false, RemoteAuthMethod.PrivateKey, @"C:\keys\id_ed25519")));
    }

    [Fact]
    public void ResolveCredentials_ValidatesBeforeAnyConnection()
    {
        var connector = new SftpCatalogConnector(new SftpHostKeyService(new SftpHostKeyFileStore(storePath), SftpCatalogConnector.ProbeServer), RemoteCatalogTestSetup.Icons);

        var (username, password) = connector.ResolveCredentials(new RemoteCredentials(" alice ", "secret", false));
        Assert.Equal("alice", username);
        Assert.Equal("secret", password);

        var (keyUser, keyPassword) = connector.ResolveCredentials(
            new RemoteCredentials("alice", null, false, RemoteAuthMethod.PrivateKey, @"C:\keys\id_ed25519", "passphrase"));
        Assert.Equal("alice", keyUser);
        Assert.Equal(string.Empty, keyPassword);

        Assert.Throws<RemoteAuthenticationException>(() =>
            connector.ResolveCredentials(new RemoteCredentials("alice", "", false)));
        Assert.Throws<RemoteAuthenticationException>(() =>
            connector.ResolveCredentials(new RemoteCredentials("", "secret", false)));
        Assert.Throws<RemoteAuthenticationException>(() =>
            connector.ResolveCredentials(new RemoteCredentials("alice", null, false, RemoteAuthMethod.PrivateKey)));
    }

    [Fact]
    public void ConnectionFailed_IsLocalizedTypedAndSecretSafe()
    {
        var connector = new SftpCatalogConnector(new SftpHostKeyService(new SftpHostKeyFileStore(storePath), SftpCatalogConnector.ProbeServer), RemoteCatalogTestSetup.Icons);
        var location = new RemoteLocation("sftp", "example.com", 2222, "/pub", "sftp://example.com:2222/pub");

        var exception = connector.ConnectionFailed(location, detail: "boom");

        Assert.Contains("SFTP", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("example.com:2222", exception.Message, StringComparison.Ordinal);
        Assert.Contains("(boom)", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RegistrationBuildsRecordsFromNestedListings()
    {
        var session = new FakeSftpSession();
        session.Directories["/"] =
        [
            new RemoteEntry("child", "/child", "/", true, 0, "rwxr-xr-x", null),
            new RemoteEntry("top.txt", "/top.txt", "/", false, 7, "rw-r--r--", null),
        ];
        session.Directories["/child"] =
        [
            new RemoteEntry("file.txt", "/child/file.txt", "/child", false, 42, "rw-r--r--", null),
        ];
        var connector = new FakeSftpConnector(session);

        var catalog = await RegisterAsync(connector);

        Assert.Contains(catalog.Writes, write => write.Record.Path == "child/file.txt" && write.Record.Size == 42);
        Assert.Contains(catalog.Writes, write => write.Record.Path == "top.txt" && write.Record.Size == 7);
    }

    [Fact]
    public async Task RegistrationSkipsASymlinkDirectoryCycle()
    {
        var session = new FakeSftpSession();
        session.Directories["/"] =
        [
            new RemoteEntry("a", "/a", "/", true, 0, null, null),
        ];
        session.Directories["/a"] =
        [
            new RemoteEntry("file.txt", "/a/file.txt", "/a", false, 42, null, null),

            // A symlinked directory that resolves back to the already visited root.
            new RemoteEntry("loop", "/a/loop", "/a", true, 0, null, null, VisitedIdentity: "/"),
        ];
        var connector = new FakeSftpConnector(session);

        var catalog = await RegisterAsync(connector);

        Assert.DoesNotContain("/a/loop", session.Listed);
        Assert.Contains(catalog.Writes, write => write.Record.Path == "a/file.txt");
    }

    private static async Task<LiveSourceRegistrationTests.TestCatalog> RegisterAsync(FakeSftpConnector connector)
    {
        var catalog = new LiveSourceRegistrationTests.TestCatalog();
        var source = new FtpInternetSource([connector], catalog);
        var location = new RemoteLocation("sftp", "example.com", 22, "/", "sftp://example.com/");
        var settings = FtpInternetSource.CreateSettings(location, new RemoteCredentials("alice", "secret", false));
        var folder = new CatalogRecord("sftp-test", "SFTP", CatalogRecordKind.Folder)
        {
            SourceType = "sftp",
            Properties = new Dictionary<string, object?> { [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = settings.ToDictionary(setting => setting.Key, setting => (object?)setting.Value) }
        };
        await source.RegisterAsync(folder, new LiveSourceRegistrationTests.TestToken(), CancellationToken.None);
        return catalog;
    }

    public void Dispose()
    {
        workspace.Dispose();
    }

    private sealed class FakeSftpConnector : IFtpTransport
    {
        private readonly IRemoteCatalogSession session;

        public FakeSftpConnector(IRemoteCatalogSession session) => this.session = session;

        public object Icon { get; } = new Avalonia.Media.DrawingImage();

        public string Scheme => "sftp";

        public int DefaultPort => 22;

        public RemoteTlsMode DefaultTlsMode => RemoteTlsMode.Off;
        public StringComparer PathComparer => StringComparer.Ordinal;

        public string NormalizePath(string? path) => FtpPath.Normalize(path);

        public bool CanConfirmCredentials(RemoteCredentials credentials) => true;

        public IRemoteCatalogSession Connect(RemoteLocation location, RemoteCredentials credentials,
            CancellationToken cancellationToken) => session;
    }

    private sealed class FakeSftpSession : IRemoteCatalogSession
    {
        public Dictionary<string, List<RemoteEntry>> Directories { get; } = new(StringComparer.Ordinal);

        public List<string> Listed { get; } = [];

        public IReadOnlyList<RemoteEntry> ListDirectory(string path)
        {
            Listed.Add(path);
            return Directories.TryGetValue(path, out var entries)
                ? entries
                : throw new RemoteDirectoryNotFoundException(path);
        }

        public void Dispose()
        {
        }
    }
}
