namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>How a remote catalog connector authenticates the user.</summary>
public enum RemoteAuthMethod
{
    /// <summary>Username and password (or an anonymous session).</summary>
    Password = 0,

    /// <summary>Username and a private key file.</summary>
    PrivateKey = 1,
}
