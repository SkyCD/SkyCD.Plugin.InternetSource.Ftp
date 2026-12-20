using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.InternetSource.Ftp.Configuration;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp.Views;

internal sealed partial class RemoteSourceSetupView : UserControl, ILiveSourceConfigurationArea
{
    private readonly IFtpTransport connector;
    private readonly Endpoint endpoint = new();
    private readonly SftpHostKeyFieldsViewModel? trust;
    private readonly FtpSourceConfiguration original;
    private FtpSourceConfiguration validated;
    private readonly bool initialScanComplete;

    internal RemoteSourceSetupView(IFtpTransport connector, FtpSourceConfiguration? initial = null)
    {
        this.connector = connector;
        var isSftp = connector is SftpCatalogConnector;
        InitializeComponent();
        Port.Value = connector.DefaultPort;
        Anonymous.IsChecked = !isSftp;
        Anonymous.IsVisible = !isSftp;
        UseKeyFile.IsVisible = isSftp;
        Tls.ItemsSource = new[] { "Off", "Explicit TLS", "Implicit TLS" };
        Tls.SelectedIndex = (int)connector.DefaultTlsMode;
        Tls.IsVisible = !isSftp;
        if (!isSftp)
        {
            var defaultPort = connector.DefaultPort;
            Tls.SelectionChanged += (_, _) =>
            {
                var previousDefault = defaultPort;
                defaultPort = Tls.SelectedIndex == (int)RemoteTlsMode.Implicit ? 990 : 21;
                if (Port.Value == previousDefault)
                {
                    Port.Value = defaultPort;
                }
            };
        }

        void RefreshCredentials()
        {
            var useAnonymous = Anonymous.IsChecked == true;
            var useKey = UseKeyFile.IsChecked == true;
            Username.IsEnabled = !useAnonymous;
            Password.IsVisible = !useKey;
            Password.IsEnabled = !useAnonymous;
            KeyFile.IsVisible = useKey;
            KeyPassphrase.IsVisible = useKey;
        }

        Anonymous.IsCheckedChanged += (_, _) => RefreshCredentials();
        UseKeyFile.IsCheckedChanged += (_, _) => RefreshCredentials();
        RefreshCredentials();
        if (connector is SftpCatalogConnector sftp)
        {
            trust = new SftpHostKeyFieldsViewModel(endpoint, sftp.HostKeys);
            HostKeyFields.DataContext = trust;
            HostKeyFields.IsVisible = true;
        }

        Host.TextChanged += (_, _) => UpdateEndpoint();
        Port.ValueChanged += (_, _) => UpdateEndpoint();
        if (initial is not null)
        {
            Host.Text = initial.Host;
            Tls.SelectedIndex = (int)initial.TlsMode;
            Port.Value = initial.Port;
            Path.Text = initial.Path;
            Username.Text = initial.Username;
            Password.Text = initial.Password;
            Anonymous.IsChecked = initial.Anonymous;
            UseKeyFile.IsChecked = initial.AuthMethod == RemoteAuthMethod.PrivateKey;
            KeyFile.Text = initial.KeyFilePath;
            KeyPassphrase.Text = initial.KeyFilePassphrase;
            KeepUpdated.IsChecked = initial.IsEnabled;
        }
        initialScanComplete = initial?.InitialScanComplete ?? false;
        UpdateEndpoint();
        original = Snapshot();
        validated = original;
    }

    object IConfigurationArea.Content => this;
    public bool IsChanged => original != Snapshot();
    public ILiveSourceConfigurationModel Configuration => validated;
    public void Dispose() => Release();

    private FtpSourceConfiguration Snapshot() => new()
    {
        ConnectionType = connector.Scheme,
        Host = Host.Text?.Trim(),
        Port = (int)(Port.Value ?? 0),
        Path = Path.Text,
        Username = Anonymous.IsChecked == true ? null : Username.Text,
        Password = Anonymous.IsChecked == true || UseKeyFile.IsChecked == true ? null : Password.Text,
        Anonymous = Anonymous.IsChecked == true,
        TlsMode = (RemoteTlsMode)Tls.SelectedIndex,
        AuthMethod = Anonymous.IsChecked != true && UseKeyFile.IsChecked == true ? RemoteAuthMethod.PrivateKey : RemoteAuthMethod.Password,
        KeyFilePath = Anonymous.IsChecked != true && UseKeyFile.IsChecked == true ? KeyFile.Text : null,
        KeyFilePassphrase = Anonymous.IsChecked != true && UseKeyFile.IsChecked == true ? KeyPassphrase.Text : null,
        IsEnabled = KeepUpdated.IsChecked == true,
        InitialScanComplete = initialScanComplete
    };

    private bool Error(string message)
    {
        DataValidationErrors.SetErrors(Host, new[] { message });
        return false;
    }

    private void UpdateEndpoint()
    {
        endpoint.Host = Host.Text?.Trim() ?? string.Empty;
        endpoint.Port = Port.Value is >= 1 and <= 65535 ? (int)Port.Value.Value : 0;
    }

    public async Task<bool> ValidateAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DataValidationErrors.SetErrors(Host, null);
        UpdateEndpoint();
        if (Uri.CheckHostName(endpoint.Host) == UriHostNameType.Unknown || endpoint.Port is < 1 or > 65535)
        {
            return Error("Enter a valid server host and Port.");
        }

        if (trust is { HostKeyIsTrusted: false })
        {
            return Error("Check and confirm the SSH host key first.");
        }

        var location = new RemoteLocation(connector.Scheme, endpoint.Host, endpoint.Port, connector.NormalizePath(Path.Text),
            new UriBuilder(connector.Scheme, endpoint.Host, endpoint.Port).Uri.AbsoluteUri, (RemoteTlsMode)Tls.SelectedIndex);
        var credentials = new RemoteCredentials(Username.Text, Password.Text, Anonymous.IsChecked == true,
            UseKeyFile.IsChecked == true ? RemoteAuthMethod.PrivateKey : RemoteAuthMethod.Password,
            KeyFile.Text, KeyPassphrase.Text);
        if (!connector.CanConfirmCredentials(credentials))
        {
            return Error("Enter the credentials required by the server.");
        }

        try
        {
            await Task.Run(() =>
            {
                using var session = connector.Connect(location, credentials, cancellationToken);
                session.ListDirectory(location.Path);
            }, cancellationToken);
            validated = Snapshot() with { Path = location.Path };
            return true;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Error(SecretSanitizer.Sanitize(exception.Message));
        }
    }

    internal void Release() => trust?.Dispose();

    private sealed class Endpoint : ObservableObject, IRemoteConnectionEndpoint
    {
        private string host = string.Empty;
        private int port;
        public string Host { get => host; set => SetProperty(ref host, value); }
        public int Port { get => port; set => SetProperty(ref port, value); }
    }
}
