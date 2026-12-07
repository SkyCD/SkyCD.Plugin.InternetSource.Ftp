using Avalonia.Media;
using System.Linq;
using SkyCD.Plugin.Runtime.Factories;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class RemoteCatalogProviderTests
{
    [Fact]
    public void FtpPluginAdvertisesAllThreeSchemesThroughDiscovery()
    {
        var plugin = new DiscoveredPluginFactory().BuildFromAssembly(typeof(FtpInternetSource).Assembly);
        Assert.Equal("SkyCD.Plugin.InternetSource.Ftp", plugin.Id);
        var provider = Assert.Single(plugin.Capabilities.OfType<IRemoteCatalogConnectorProvider>());
        var icons = provider.Connectors.Select(connector => Assert.IsAssignableFrom<IImage>(connector.Icon)).ToArray();
        Assert.All(icons, icon => Assert.True(icon.Size.Width > 0 && icon.Size.Height > 0));
        Assert.Equal(icons.Length, icons.Distinct().Count());
        Assert.Collection(provider.Connectors,
            connector => Assert.Equal("ftp", connector.Scheme),
            connector => Assert.Equal("ftps", connector.Scheme),
            connector => Assert.Equal("sftp", connector.Scheme));
        var connectionUi = Assert.Single(plugin.Capabilities.OfType<IRemoteConnectionUiCapability>());
        Assert.Equal(["ftp", "ftps", "sftp"], connectionUi.Schemes);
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
}
