using System.Collections.Generic;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using FluentFTP;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using Xunit;
using SkyCD.SDK.Capabilities.Catalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog.Exceptions;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

/// <summary>
/// Integration coverage for the FluentFTP-based FTPS transport (#623). Every test drives the real
/// <c>FtpCatalogConnector</c> against a TLS-enabled <see cref="LocalFtpServer"/>, so the implicit
/// and explicit handshakes, the protected data channel and the exception mapping are exercised
/// end to end over real loopback sockets.
/// </summary>
public sealed class FtpsCatalogTransportTests
{
    private const string Username = "catalog-user";
    private const string Password = "s3cret-pass";

    // ------------------------------------------------------------------ helpers

    private static RemoteLocation Location(int port, string path = "/nested") =>
        new("ftps", "127.0.0.1", port, path, $"ftps://127.0.0.1:{port}{path}", RemoteTlsMode.Implicit);

    private static RemoteLocation ExplicitTlsLocation(int port, string path = "/nested") =>
        new("ftp", "127.0.0.1", port, path, $"ftp://127.0.0.1:{port}{path}", RemoteTlsMode.Explicit);

    private static RemoteCredentials Credentials(string? password = Password) =>
        new(Username, password, anonymous: false);

    /// <summary>
    /// Trust policy for the fixture's self-signed certificate: the exact certificate presented by
    /// <paramref name="server"/> is accepted, anything else must fail validation.
    /// </summary>
    private static FtpSslValidation TrustCertificate(X509Certificate2 trusted) =>
        (control, args) =>
        {
            var presented = args.Certificate?.GetRawCertData();
            if (presented is not null && presented.AsSpan().SequenceEqual(trusted.RawData))
            {
                args.Accept = true;
            }
        };

    private static FtpCatalogConnector TrustingConnector(LocalFtpServer server) =>
        new("ftps", 990, RemoteTlsMode.Implicit, RemoteCatalogTestSetup.Icons, TrustCertificate(server.Certificate!));

    private static void AssertTarget(RemoteTlsException exception, int port) =>
        Assert.Equal($"127.0.0.1:{port}", exception.Target);

    private sealed class TempTree : IDisposable
    {
        public TempTree()
        {
            Root = Directory.CreateTempSubdirectory("skycd-ftps-").FullName;
            Directory.CreateDirectory(Path.Combine(Root, "nested", "child"));
            Write("nested/top.txt", 7);
            Write("nested/child/file.txt", 42);
        }

        public string Root { get; }

        public void Write(string relativePath, int size)
        {
            var path = Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, new byte[size]);
            File.SetLastWriteTimeUtc(path, new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc));
        }

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    // ------------------------------------------------------------------ implicit and explicit TLS

    [Fact]
    public void Connect_ImplicitTls_ListsNestedEntriesOverProtectedChannels()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(tree.Root, Username, Password, tlsMode: RemoteTlsMode.Implicit);
        var connector = TrustingConnector(server);

        using var session = connector.Connect(Location(server.Port), Credentials(), CancellationToken.None);
        var nested = session.ListDirectory("/nested");

        var top = Assert.Single(nested, entry => entry.Name == "top.txt");
        Assert.False(top.IsDirectory);
        Assert.Equal(7, top.Size);
        Assert.Equal("/nested/top.txt", top.FullName);

        var child = Assert.Single(nested, entry => entry.Name == "child");
        Assert.True(child.IsDirectory);

        var listing = session.ListDirectory("/nested/child");
        var file = Assert.Single(listing, entry => entry.Name == "file.txt");
        Assert.Equal(42, file.Size);
        Assert.Equal(
            new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc),
            file.ModifiedUtc);
    }

    [Fact]
    public void Connect_ExplicitTls_ListsNestedEntriesOverProtectedChannels()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(tree.Root, Username, Password, tlsMode: RemoteTlsMode.Explicit);
        var connector = TrustingConnector(server);

        using var session = connector.Connect(ExplicitTlsLocation(server.Port), Credentials(), CancellationToken.None);
        var nested = session.ListDirectory("/nested");

        Assert.Contains(nested, entry => entry.Name == "top.txt");
        Assert.Contains(nested, entry => entry.Name == "child");
        Assert.Equal(42, Assert.Single(session.ListDirectory("/nested/child"), entry => entry.Name == "file.txt").Size);
    }

    // ------------------------------------------------------------------ certificate validation

    [Fact]
    public void Connect_UntrustedCertificate_FailsWithTypedLocalizedCertificateError()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(tree.Root, Username, Password, tlsMode: RemoteTlsMode.Implicit);

        // The production connector validates against the system trust store: the fixture's
        // self-signed certificate must be rejected, never accepted silently.
        var connector = new FtpCatalogConnector(RemoteCatalogTestSetup.Icons);
        var exception = Assert.Throws<RemoteCertificateValidationException>(() =>
            connector.Connect(Location(server.Port), Credentials(), CancellationToken.None));

        AssertTarget(exception, server.Port);
        Assert.Equal(
            RemoteCatalogMessages.Provider.Format(RemoteCatalogMessageKeys.CertificateValidationFailed, $"127.0.0.1:{server.Port}"),
            exception.Message);
        Assert.DoesNotContain(Password, exception.ToString(), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ rejected TLS upgrades

    [Fact]
    public void Connect_AuthTlsRejected_FailsWithTypedUpgradeError()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(
            tree.Root, Username, Password, tlsMode: RemoteTlsMode.Explicit, rejectAuthTls: true);
        var connector = TrustingConnector(server);

        var exception = Assert.Throws<RemoteTlsUpgradeException>(() =>
            connector.Connect(ExplicitTlsLocation(server.Port), Credentials(), CancellationToken.None));

        AssertTarget(exception, server.Port);
        Assert.Equal(
            RemoteCatalogMessages.Provider.Format(RemoteCatalogMessageKeys.TlsUpgradeRejected, $"127.0.0.1:{server.Port}"),
            exception.Message);
    }

    [Fact]
    public void Connect_ProtPRejected_FailsWithTypedDataProtectionError()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(
            tree.Root, Username, Password, tlsMode: RemoteTlsMode.Implicit, rejectProtP: true);
        var connector = TrustingConnector(server);

        var exception = Assert.Throws<RemoteTlsDataProtectionException>(() =>
            connector.Connect(Location(server.Port), Credentials(), CancellationToken.None));

        AssertTarget(exception, server.Port);
        Assert.Equal(
            RemoteCatalogMessages.Provider.Format(RemoteCatalogMessageKeys.TlsDataProtectionRejected, $"127.0.0.1:{server.Port}"),
            exception.Message);
        Assert.DoesNotContain(Password, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_TlsExpected_ServerSpeaksPlaintext_FailsWithTypedHandshakeError()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(tree.Root, Username, Password);
        var connector = TrustingConnector(server);

        var exception = Assert.Throws<RemoteTlsHandshakeException>(() =>
            connector.Connect(Location(server.Port), Credentials(), CancellationToken.None));

        AssertTarget(exception, server.Port);
        Assert.Equal(
            RemoteCatalogMessages.Provider.Format(RemoteCatalogMessageKeys.TlsHandshakeFailed, $"127.0.0.1:{server.Port}"),
            exception.Message);
    }

    // ------------------------------------------------------------------ authentication, cancellation, drops

    [Fact]
    public void Connect_RejectedCredentials_OverTls_FailsWithTypedAuthenticationError()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(tree.Root, Username, Password, tlsMode: RemoteTlsMode.Implicit);
        var connector = TrustingConnector(server);
        const string wrongPassword = "wrong-secret-9234";

        var exception = Assert.Throws<RemoteAuthenticationException>(() =>
            connector.Connect(Location(server.Port), Credentials(wrongPassword), CancellationToken.None));

        Assert.DoesNotContain(wrongPassword, exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Password, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Connect_CancelledToken_ThrowsOperationCanceled()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(tree.Root, Username, Password, tlsMode: RemoteTlsMode.Implicit);
        var connector = TrustingConnector(server);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            connector.Connect(Location(server.Port), Credentials(), cancelled.Token));
    }

    [Fact]
    public void ListDirectory_AfterControlConnectionDrops_FailsWithTypedConnectionError()
    {
        using var tree = new TempTree();

        // The fixture drops the control connection right after the second listing, so the first
        // directory is catalogued and the follow-up listing meets an interrupted connection.
        using var server = new LocalFtpServer(
            tree.Root, Username, Password, dropConnectionAfterListings: 2, tlsMode: RemoteTlsMode.Implicit);
        var connector = TrustingConnector(server);
        using var session = connector.Connect(Location(server.Port), Credentials(), CancellationToken.None);
        Assert.Contains(session.ListDirectory("/nested"), entry => entry.Name == "top.txt");

        var exception = Assert.Throws<RemoteConnectionException>(() => session.ListDirectory("/nested/child"));
        Assert.DoesNotContain(Password, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RegistrationOverImplicitTlsPreservesNestedPaths()
    {
        using var tree = new TempTree();
        using var server = new LocalFtpServer(tree.Root, Username, Password, tlsMode: RemoteTlsMode.Implicit);
        var catalog = new LiveSourceRegistrationTests.TestCatalog();
        var source = new FtpInternetSource([TrustingConnector(server)], catalog);
        var settings = FtpInternetSource.CreateSettings(Location(server.Port, "/"), Credentials());
        var folder = new CatalogRecord("ftps", "Protected folder", CatalogRecordKind.Folder)
        {
            SourceType = "ftps",
            Properties = new Dictionary<string, object?> { [SkyCD.SDK.Properties.KnownPropertyKeys.LiveSourceConfiguration] = settings.ToDictionary(setting => setting.Key, setting => (object?)setting.Value) }
        };

        await source.RegisterAsync(folder, new LiveSourceRegistrationTests.TestToken(), CancellationToken.None);

        Assert.Contains(catalog.Writes, write => write.Record.Path == "nested/top.txt");
        Assert.Contains(catalog.Writes, write => write.Record.Path == "nested/child/file.txt");
        Assert.Empty(catalog.Deletes);
    }
}
