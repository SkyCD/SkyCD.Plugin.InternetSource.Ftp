namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>A parsed remote catalog address handed to a connector.</summary>
/// <param name="Scheme">Lowercase URI scheme, such as <c>ftp</c>, <c>sftp</c>, <c>smb</c> or <c>webdav</c>.</param>
/// <param name="Host">Host name or address; Windows UNC shares are exposed through the SMB scheme.</param>
/// <param name="Port">Effective port, already resolved from the connector default when the address omits one.</param>
/// <param name="Path">Normalized absolute path inside the remote server.</param>
/// <param name="PublicUrl">Escaped address suitable for display and logging; never contains credentials.</param>
/// <param name="TlsMode">TLS mode selected for this address.</param>
public sealed record RemoteLocation(
    string Scheme,
    string Host,
    int Port,
    string Path,
    string PublicUrl,
    RemoteTlsMode TlsMode = RemoteTlsMode.Off);
