using System.Runtime.CompilerServices;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Services;
using SkyCD.SDK.Capabilities.Storage;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

internal static class RemoteCatalogTestSetup
{
    internal static IPluginIconResolver Icons { get; } = new HeadlessIconResolver();

    [ModuleInitializer]
    internal static void Initialize() =>
        RemoteCatalogProviderRegistry.SetEnabledProviders([new FtpInternetSource(Icons, new TestSettingsStorage())]);

    internal sealed class TestSettingsStorage : IPluginDocumentService
    {
        private readonly SftpHostKeyStoreTests.InMemoryPluginCollection collection = new();

        public IPluginTemporaryCollection CreateTemporaryCollection(string name) =>
            throw new System.NotSupportedException();

        public IPluginCollection OpenCollection(string name)
        {
            Xunit.Assert.Equal(collection.Name, name);
            return collection;
        }
    }

    private sealed class HeadlessIconResolver : IPluginIconResolver
    {
        public object ResolveEmoji(string emoji) => throw new PluginIconResolutionException(emoji);

        public object ResolveImage(byte[] encodedImage) => throw new PluginIconResolutionException("encoded artwork");
    }
}
