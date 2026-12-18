using System.Text.Json.Serialization;
using SkyCD.SDK.Capabilities.Sources;

namespace SkyCD.Plugin.InternetSource.Ftp.Configuration;

internal sealed class FtpSourceConfiguration : ILiveSourceConfigurationModel
{
    [JsonPropertyName("skycd.remote_connection")]
    public string? Connection { get; init; }

    [JsonPropertyName("skycd.ftp_initial_scan_complete")]
    public bool InitialScanComplete { get; init; }

    [JsonPropertyName("skycd.remote_sync_enabled")]
    public object? AutomaticRefresh { get; init; }
}
