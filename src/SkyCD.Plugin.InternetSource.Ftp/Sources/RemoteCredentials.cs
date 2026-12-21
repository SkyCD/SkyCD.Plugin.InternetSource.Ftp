namespace SkyCD.Plugin.InternetSource.Ftp.Sources;

/// <summary>Credentials a connector uses to open a remote catalog session.</summary>
/// <param name="username">User name, or null for an anonymous session.</param>
/// <param name="password">Password, or null when the connector does not need one.</param>
/// <param name="anonymous">True when the session is anonymous.</param>
/// <param name="authMethod">How the session authenticates.</param>
/// <param name="keyFilePath">Private key file path; used only with <see cref="RemoteAuthMethod.PrivateKey"/>.</param>
/// <param name="keyFilePassphrase">Optional private key passphrase; never included in any string representation.</param>
/// <param name="domain">Windows domain of the account; used only by the SMB connector.</param>
public sealed class RemoteCredentials(
    string? username,
    string? password,
    bool anonymous,
    RemoteAuthMethod authMethod = RemoteAuthMethod.Password,
    string? keyFilePath = null,
    string? keyFilePassphrase = null,
    string? domain = null)
{
    /// <summary>User name, or null for an anonymous session.</summary>
    public string? Username { get; } = username;

    /// <summary>Password, or null when the connector does not need one.</summary>
    public string? Password { get; } = password;

    /// <summary>True when the session is anonymous.</summary>
    public bool Anonymous { get; } = anonymous;

    /// <summary>How the session authenticates.</summary>
    public RemoteAuthMethod AuthMethod { get; } = authMethod;

    /// <summary>Private key file path; used only with <see cref="RemoteAuthMethod.PrivateKey"/>.</summary>
    public string? KeyFilePath { get; } = keyFilePath;

    /// <summary>Optional private key passphrase; never included in any string representation.</summary>
    public string? KeyFilePassphrase { get; } = keyFilePassphrase;

    /// <summary>Windows domain of the account; used only by the SMB connector.</summary>
    public string? Domain { get; } = domain;

    /// <summary>Returns a diagnostic description that never contains the password or the key passphrase.</summary>
    public override string ToString() =>
        $"RemoteCredentials user={Username} domain={Domain} anonymous={Anonymous} auth={AuthMethod}";
}
