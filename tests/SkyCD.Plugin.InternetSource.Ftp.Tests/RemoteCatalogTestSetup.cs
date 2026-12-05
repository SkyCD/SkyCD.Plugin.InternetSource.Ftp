using System.Runtime.CompilerServices;
using SkyCD.Presentation.Scanning;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

internal static class RemoteCatalogTestSetup
{
    [ModuleInitializer]
    internal static void Initialize() =>
        RemoteCatalogProviderRegistry.SetEnabledProviders([new FtpInternetSource()]);
}
