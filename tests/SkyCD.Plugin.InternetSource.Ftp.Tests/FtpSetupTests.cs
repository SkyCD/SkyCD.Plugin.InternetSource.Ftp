using SkyCD.SDK.Capabilities.Sources;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.UI.Controls.Inputs;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class FtpSetupTests
{
    [Theory]
    [InlineData("ftp", 21)]
    [InlineData("ftps", 990)]
    [InlineData("sftp", 22)]
    public async Task FormUsesTheSelectedTransportDefaultPort(string folderType, int expectedPort)
    {
        var plugin = new FtpInternetSource(RemoteCatalogTestSetup.Icons, new RemoteCatalogTestSetup.TestSettingsStorage());
        using var page = Assert.IsAssignableFrom<ILiveSourceConfigurationArea>(await plugin.CreateConfigurationAreaAsync(folderType, null, null, null));
        var form = Assert.IsAssignableFrom<UserControl>(page.Content);
        var content = Assert.IsType<StackPanel>(form.Content);
        var port = Assert.Single(content.Children.OfType<SkyNumericUpDown>());
        Assert.Equal(expectedPort, port.Value);
        var sync = Assert.Single(content.Children.OfType<CheckBox>(), field => Equals(field.Content, "Sync automatically"));
        Assert.False(sync.IsChecked);
    }
}
