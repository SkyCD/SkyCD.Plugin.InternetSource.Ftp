using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Ftp.Configuration;

internal sealed class FtpSourceConfiguration : ILiveSourceConfigurationModel
{
    public bool IsEnabled { get; init; } = true;

    public string? Connection { get; init; }

    public bool InitialScanComplete { get; init; }
}
