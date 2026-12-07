using System.Linq;
using Avalonia.Media;
using SkyCD.SDK.Services;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class RemoteCatalogProviderTests
{
    [Fact]
    public void FtpPluginAdvertisesAllThreeSchemesWithResolvedIcons()
    {
        var resolver = new RecordingIconResolver();
        var provider = new FtpInternetSource(resolver, new RemoteCatalogTestSetup.TestSettingsStorage());
        var icons = provider.Connectors.Select(connector => connector.Icon).ToArray();
        Assert.All(icons, icon => Assert.Same(resolver.Image, icon));
        Assert.Equal(["📂", "🔒", "🔑"], resolver.Requests);
        Assert.Collection(provider.Connectors,
            connector => Assert.Equal("ftp", connector.Scheme),
            connector => Assert.Equal("ftps", connector.Scheme),
            connector => Assert.Equal("sftp", connector.Scheme));
        Assert.Equal(["ftp", "ftps", "sftp"], provider.Schemes);
    }

    [Fact]
    public void FtpSourceRequiresAnIconResolver()
    {
        Assert.Single(typeof(FtpInternetSource).GetConstructors());
        Assert.Throws<System.ArgumentNullException>(() => new FtpInternetSource(null!, new RemoteCatalogTestSetup.TestSettingsStorage()));
    }

    [Fact]
    public void SftpTrustUsesTheInjectedSettingsAcrossProviderInstances()
    {
        var storage = new RemoteCatalogTestSetup.TestSettingsStorage();
        var provider = new FtpInternetSource(RemoteCatalogTestSetup.Icons, storage);
        var sftp = Assert.Single(provider.Connectors.OfType<SftpCatalogConnector>());
        sftp.HostKeys.Trust("settings-storage.example", 22, new SftpHostKeyInfo("SHA256:abc", "ssh-ed25519"));

        var reopened = new FtpInternetSource(RemoteCatalogTestSetup.Icons, storage);
        var reloaded = Assert.Single(reopened.Connectors.OfType<SftpCatalogConnector>());
        Assert.Equal(SftpHostKeyState.Trusted,
            reloaded.HostKeys.Evaluate("settings-storage.example", 22, "SHA256:abc"));
    }

    [Theory]
    [InlineData("example.com", 21, "/")]
    [InlineData("ftp://example.com/a//b/../c/", 21, "/a/c")]
    [InlineData("ftp://example.com:2121/a%20b/", 2121, "/a b")]
    public void Parse_FtpDefaultsAndNormalizesPath(string address, int port, string path)
    {
        var location = RemoteLocationParser.Parse(address);
        Assert.Equal("ftp", location.Scheme);
        Assert.Equal(port, location.Port);
        Assert.Equal(path, location.Path);
    }

    [Fact]
    public void Registry_FtpsScheme_UsesImplicitTlsAndPort990()
    {
        var ftps = RemoteCatalogProviderRegistry.Default.Get("ftps");
        Assert.IsType<FtpCatalogConnector>(ftps);
        Assert.Equal(990, ftps.DefaultPort);
        Assert.Equal(RemoteTlsMode.Implicit, ftps.DefaultTlsMode);
        Assert.Equal(RemoteTlsMode.Off, RemoteCatalogProviderRegistry.Default.Get("ftp").DefaultTlsMode);
    }
    private sealed class RecordingIconResolver : IPluginIconResolver
    {
        public DrawingImage Image { get; } = new();

        public System.Collections.Generic.List<string> Requests { get; } = [];

        public object ResolveEmoji(string emoji)
        {
            Requests.Add(emoji);
            return Image;
        }

        public object ResolveImage(byte[] encodedImage) => throw new System.NotSupportedException();
    }

}
