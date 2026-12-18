using System.Text.Json.Serialization;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Ftp.Configuration;

internal sealed class FtpSourceConfiguration : ILiveSourceConfigurationModel
{
    [JsonPropertyName(LiveSourceConfiguration.IsEnabledProperty)]
    public bool IsEnabled { get; init; } = true;

    [JsonPropertyName("skycd.remote_connection")]
    public string? Connection { get; init; }

    [JsonPropertyName("skycd.ftp_initial_scan_complete")]
    public bool InitialScanComplete { get; init; }

}
