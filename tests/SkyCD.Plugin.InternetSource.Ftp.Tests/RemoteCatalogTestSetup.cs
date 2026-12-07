using System.Runtime.CompilerServices;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Services;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

internal static class RemoteCatalogTestSetup
{
    [ModuleInitializer]
    internal static void Initialize() =>
        RemoteCatalogProviderRegistry.SetEnabledProviders([new FtpInternetSource(new HeadlessIconResolver())]);

    private sealed class HeadlessIconResolver : IPluginIconResolver
    {
        public object ResolveEmoji(string emoji) => throw new PluginIconResolutionException(emoji);

        public object ResolveImage(byte[] encodedImage) => throw new PluginIconResolutionException("encoded artwork");
    }
}
