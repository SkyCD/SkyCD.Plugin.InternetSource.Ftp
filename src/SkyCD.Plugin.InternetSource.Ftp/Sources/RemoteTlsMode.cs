namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>TLS protection a remote catalog connector applies to its transport.</summary>
public enum RemoteTlsMode
{
    /// <summary>No TLS; the connection stays in plaintext.</summary>
    Off = 0,

    /// <summary>Plaintext connection upgraded to TLS with an explicit TLS negotiation.</summary>
    Explicit = 1,

    /// <summary>TLS from the first byte (implicit TLS).</summary>
    Implicit = 2,
}
