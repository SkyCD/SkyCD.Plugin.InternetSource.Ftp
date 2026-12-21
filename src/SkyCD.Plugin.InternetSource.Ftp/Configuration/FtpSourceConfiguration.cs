using SkyCD.SDK.Sources.Live.Configuration;
using SkyCD.Plugin.InternetSource.Ftp.Sources;

namespace SkyCD.Plugin.InternetSource.Ftp.Configuration;

internal sealed record FtpSourceConfiguration : ILiveSourceConfigurationModel
{
    public bool IsEnabled { get; init; } = true;

    public string? ConnectionType { get; init; }

    public string? Host { get; init; }

    public int Port { get; init; }

    public string? Path { get; init; }

    public string? Username { get; init; }

    public string? Password { get; init; }

    public bool Anonymous { get; init; }

    public RemoteTlsMode TlsMode { get; init; }

    public RemoteAuthMethod AuthMethod { get; init; }

    public string? KeyFilePath { get; init; }

    public string? KeyFilePassphrase { get; init; }

    public bool InitialScanComplete { get; init; }
}
