using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using SkyCD.SDK.Capabilities.Configuration;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class FtpSetupTests
{
    [Theory]
    [InlineData("ftp", "21")]
    [InlineData("ftps", "990")]
    [InlineData("sftp", "22")]
    public async Task FormUsesTheSelectedTransportDefaultPort(string folderType, string expectedPort)
    {
        var plugin = new FtpInternetSource(RemoteCatalogTestSetup.Icons, new RemoteCatalogTestSetup.TestSettingsStorage());
        using var page = Assert.IsType<PluginConfigurationPage>(await plugin.GetFormFieldsForCreateAsync(folderType, null, null));
        var form = Assert.IsAssignableFrom<UserControl>(page.Content);
        var content = Assert.IsType<StackPanel>(form.Content);
        var port = Assert.Single(content.Children.OfType<TextBox>(), field => field.PlaceholderText == "Port");
        Assert.Equal(expectedPort, port.Text);
        var sync = Assert.Single(content.Children.OfType<CheckBox>(), field => Equals(field.Content, "Sync automatically"));
        Assert.False(sync.IsChecked);
    }
}
