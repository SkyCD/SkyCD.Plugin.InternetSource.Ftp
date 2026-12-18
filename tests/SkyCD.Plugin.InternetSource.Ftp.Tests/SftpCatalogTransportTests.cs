using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FxSsh;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.TestSupport;
using Xunit;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

/// <summary>
/// Integration coverage for the SFTP transport (#624). Every test drives the real
/// <c>SftpCatalogConnector</c> against <see cref="ScriptedSftpServer"/>, so the SSH handshake, the
/// SFTP listings and the exception mapping are exercised end to end over a real loopback socket.
/// </summary>
public sealed class SftpCatalogTransportTests
{
    private static readonly DateTime Stamp = new(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc);
    private const string Username = "alice";
    private const string Password = "secret-pass";

    // ------------------------------------------------------------------ helpers

    private static RemoteLocation Location(int port, string path = "/nested") =>
        new("sftp", "127.0.0.1", port, path, $"sftp://127.0.0.1:{port}{path}");

    private static RemoteCredentials Credentials(string? password = Password) =>
        new(Username, password, anonymous: false);

    private static void AssertModified(DateTime expected, DateTime? actual)
    {
        Assert.True(actual.HasValue, "modified timestamp is missing");
        var delta = (expected - actual!.Value).Duration();
        Assert.True(delta <= TimeSpan.FromSeconds(5), $"expected modified {expected:O} but got {actual:O}");
    }

    private sealed class TempHostKeys : IDisposable
    {
        private readonly TestWorkspace workspace = new();

        public TempHostKeys()
        {
            Store = new SftpHostKeyFileStore(workspace.GetPath("sftp-known-hosts.json"));
            Service = new SftpHostKeyService(Store, SftpCatalogConnector.ProbeServer);
        }

        public SftpHostKeyFileStore Store { get; }

        public SftpHostKeyService Service { get; }

        public SftpHostKeyInfo Trust(ScriptedSftpServer server)
        {
            var presented = Service.FetchHostKey("127.0.0.1", server.Port, CancellationToken.None);
            Service.Trust("127.0.0.1", server.Port, presented);
            return presented;
        }

        public void Dispose()
        {
            workspace.Dispose();
        }
    }

    // ------------------------------------------------------------------ nested listings

    [Fact]
    public async Task RegistrationRequiresHostTrustBeforePublishingNestedFiles()
    {
        using var server = new ScriptedSftpServer();
        server.SeedFile("/nested/child/file.txt", 42, Stamp);
        using var hostKeys = new TempHostKeys();
        var catalog = new LiveSourceRegistrationTests.TestCatalog();
        var source = new FtpInternetSource([new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons)], catalog);
        var settings = FtpInternetSource.CreateSettings(Location(server.Port), Credentials());
        var folder = new CatalogRecord("sftp", "Secure folder", CatalogRecordKind.Folder)
        {
            SourceType = "sftp",
            Properties = new Dictionary<string, object?> { [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = settings.ToDictionary(setting => setting.Key, setting => (object?)setting.Value) }
        };
        var token = new LiveSourceRegistrationTests.TestToken();

        await Assert.ThrowsAsync<RemoteHostKeyException>(() => source.RegisterAsync(folder, token, CancellationToken.None));
        Assert.Empty(catalog.Writes);
        Assert.Empty(catalog.Deletes);

        hostKeys.Trust(server);
        await source.RegisterAsync(folder, token, CancellationToken.None);

        var file = Assert.Single(catalog.Writes, write => write.Record.Kind == CatalogRecordKind.File);
        Assert.Same(token, file.Token);
        Assert.Equal("child/file.txt", file.Record.Path);
        Assert.Equal(42, file.Record.Size);
    }

    [Fact]
    public void Connect_PasswordAuth_NestedListingsCarrySizeAndTimestamps()
    {
        using var server = new ScriptedSftpServer();
        server.SeedFile("/nested/child/file.txt", 42, Stamp);
        server.SeedFile("/nested/top.txt", 7, Stamp);
        using var hostKeys = new TempHostKeys();
        hostKeys.Trust(server);

        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        using var session = connector.Connect(Location(server.Port), Credentials(), CancellationToken.None);

        var nested = session.ListDirectory("/nested");
        Assert.Equal(2, nested.Count);

        var top = Assert.Single(nested, entry => entry.Name == "top.txt");
        Assert.False(top.IsDirectory);
        Assert.Equal(7, top.Size);
        Assert.Equal("rw-r--r--", top.Permission);
        AssertModified(Stamp, top.ModifiedUtc);
        Assert.Equal("/nested/top.txt", top.VisitedIdentity);

        var child = Assert.Single(nested, entry => entry.Name == "child");
        Assert.True(child.IsDirectory);
        Assert.Equal(0, child.Size);
        Assert.Equal("/nested/child", child.VisitedIdentity);

        var listing = session.ListDirectory("/nested/child");
        var file = Assert.Single(listing, entry => entry.Name == "file.txt");
        Assert.False(file.IsDirectory);
        Assert.Equal(42, file.Size);
        Assert.Equal("rw-r--r--", file.Permission);
        AssertModified(Stamp, file.ModifiedUtc);
        Assert.False(string.IsNullOrEmpty(file.VisitedIdentity));
        Assert.Equal("/nested/child/file.txt", file.VisitedIdentity);
    }

    [Fact]
    public void ListDirectory_SymlinksUseTargetAttributesAndIdentity()
    {
        using var server = new ScriptedSftpServer();
        server.SeedFile("/nested/actual/file.txt", 42, Stamp);
        server.SeedLink("/nested/alias", "actual");
        server.SeedLink("/nested/file-link", "/nested/alias/file.txt");
        server.SeedLink("/nested/actual/loop", "..");
        server.SeedLink("/nested/dangling", "missing");
        server.SeedLink("/nested/cycle", "cycle");
        using var hostKeys = new TempHostKeys();
        hostKeys.Trust(server);
        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        using var session = connector.Connect(Location(server.Port), Credentials(), CancellationToken.None);

        var entries = session.ListDirectory("/nested");
        var alias = Assert.Single(entries, entry => entry.Name == "alias");
        var actual = Assert.Single(entries, entry => entry.Name == "actual");
        Assert.True(alias.IsDirectory);
        Assert.Equal("/nested/alias", alias.FullName);
        Assert.Equal(actual.VisitedIdentity, alias.VisitedIdentity);
        Assert.Equal(actual.Permission, alias.Permission);

        var fileLink = Assert.Single(entries, entry => entry.Name == "file-link");
        Assert.False(fileLink.IsDirectory);
        Assert.Equal(42, fileLink.Size);
        Assert.Equal("/nested/actual/file.txt", fileLink.VisitedIdentity);
        AssertModified(Stamp, fileLink.ModifiedUtc);

        foreach (var name in new[] { "dangling", "cycle" })
        {
            var unresolved = Assert.Single(entries, entry => entry.Name == name);
            Assert.False(unresolved.IsDirectory);
            Assert.Equal(0, unresolved.Size);
            Assert.Equal("/nested/" + name, unresolved.VisitedIdentity);
        }

        var children = session.ListDirectory(alias.FullName);
        var child = Assert.Single(children, entry => entry.Name == "file.txt");
        Assert.Equal("/nested/alias/file.txt", child.FullName);
        Assert.Equal(fileLink.VisitedIdentity, child.VisitedIdentity);
        var loop = Assert.Single(children, entry => entry.Name == "loop");
        Assert.True(loop.IsDirectory);
        Assert.Equal("/nested", loop.VisitedIdentity);
    }

    // ------------------------------------------------------------------ authentication

    [Fact]
    public void Connect_PrivateKeyAuth_Connects()
    {
        using var server = new ScriptedSftpServer();
        server.SeedFile("/nested/top.txt", 7, Stamp);
        server.AcceptPublicKey = true;
        using var hostKeys = new TempHostKeys();
        hostKeys.Trust(server);

        using var workspace = new TestWorkspace();
        var keyPath = workspace.GetPath("id_rsa.pem");
        File.WriteAllText(keyPath, KeyGenerator.GenerateRsaKeyPem(2048));

        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        using var session = connector.Connect(
            Location(server.Port),
            new RemoteCredentials(Username, null, anonymous: false, RemoteAuthMethod.PrivateKey, keyPath, null),
            CancellationToken.None);

        var nested = session.ListDirectory("/nested");
        Assert.Contains(nested, entry => entry.Name == "top.txt");
        Assert.True(server.SawPublicKeyAuth);
    }

    [Fact]
    public void Connect_RejectedCredentials_FailsWithTypedAuthenticationError()
    {
        using var server = new ScriptedSftpServer();
        server.AcceptAuthentication = false;
        using var hostKeys = new TempHostKeys();
        hostKeys.Trust(server);

        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        const string wrongPassword = "wrong-secret-9234";
        var exception = Assert.Throws<RemoteAuthenticationException>(() =>
            connector.Connect(Location(server.Port), Credentials(wrongPassword), CancellationToken.None));

        Assert.True(server.UserAuthAttempts > 0);
        Assert.DoesNotContain(wrongPassword, exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(server.Password, exception.ToString(), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ host keys

    [Fact]
    public void Connect_UnknownHostKey_FailsWithTypedErrorAndNoImplicitTrust()
    {
        using var server = new ScriptedSftpServer();
        using var hostKeys = new TempHostKeys();

        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        var exception = Assert.Throws<RemoteHostKeyException>(() =>
            connector.Connect(Location(server.Port), Credentials(), CancellationToken.None));

        Assert.False(exception.Changed);
        Assert.Equal($"127.0.0.1:{server.Port}", exception.Target);
        Assert.StartsWith("SHA256:", exception.Fingerprint, StringComparison.Ordinal);
        Assert.Equal(server.ExpectedHostKeyFingerprint, exception.Fingerprint);

        // The failed attempt must not have persisted anything.
        Assert.Null(hostKeys.Service.Find("127.0.0.1", server.Port));
        Assert.Equal(SftpHostKeyState.Unknown, hostKeys.Service.Evaluate("127.0.0.1", server.Port, exception.Fingerprint));
    }

    [Fact]
    public void Connect_ChangedHostKey_FailsWithTypedErrorUntilReplaced()
    {
        using var server = new ScriptedSftpServer();
        server.SeedFile("/nested/top.txt", 7, Stamp);
        using var hostKeys = new TempHostKeys();
        var wrong = new SftpHostKeyInfo("SHA256:" + Convert.ToBase64String(new byte[32]).TrimEnd('='), "rsa-sha2-256");
        hostKeys.Service.Trust("127.0.0.1", server.Port, wrong);

        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        var exception = Assert.Throws<RemoteHostKeyException>(() =>
            connector.Connect(Location(server.Port), Credentials(), CancellationToken.None));

        Assert.True(exception.Changed);
        Assert.Equal(server.ExpectedHostKeyFingerprint, exception.Fingerprint);

        // Explicit replacement of the stored key unblocks the connection.
        hostKeys.Trust(server);
        using var session = connector.Connect(Location(server.Port), Credentials(), CancellationToken.None);
        Assert.Contains(session.ListDirectory("/nested"), entry => entry.Name == "top.txt");
    }

    // ------------------------------------------------------------------ cancellation and drops

    [Fact]
    public void Connect_CancelledToken_ThrowsOperationCanceled()
    {
        using var server = new ScriptedSftpServer();
        using var hostKeys = new TempHostKeys();
        hostKeys.Trust(server);

        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            connector.Connect(Location(server.Port), Credentials(), cancelled.Token));
    }

    [Fact]
    public void ListDirectory_AfterServerStops_FailsWithTypedConnectionError()
    {
        using var server = new ScriptedSftpServer();
        server.SeedFile("/nested/child/file.txt", 42, Stamp);
        using var hostKeys = new TempHostKeys();
        hostKeys.Trust(server);

        var connector = new SftpCatalogConnector(hostKeys.Service, RemoteCatalogTestSetup.Icons);
        using var session = connector.Connect(Location(server.Port), Credentials(), CancellationToken.None);
        Assert.Contains(session.ListDirectory("/nested"), entry => entry.Name == "child");

        server.StopAbruptly();

        var exception = Assert.Throws<RemoteConnectionException>(() => session.ListDirectory("/nested/child"));
        Assert.DoesNotContain(Password, exception.ToString(), StringComparison.Ordinal);
    }
}
