using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp.Views;

internal sealed partial class RemoteSourceSetupView : UserControl
{
    private readonly IFtpTransport connector;
    private readonly Endpoint endpoint = new();
    private readonly SftpHostKeyFieldsViewModel? trust;

    internal RemoteSourceSetupView(IFtpTransport connector)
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
        UpdateEndpoint();
    }

    private void UpdateEndpoint()
    {
        endpoint.Host = Host.Text?.Trim() ?? string.Empty;
        endpoint.Port = Port.Value is >= 1 and <= 65535 ? (int)Port.Value.Value : 0;
    }

    internal async Task<PluginConfigurationResult> AcceptAsync(CancellationToken cancellationToken)
    {
        UpdateEndpoint();
        if (Uri.CheckHostName(endpoint.Host) == UriHostNameType.Unknown || endpoint.Port is < 1 or > 65535)
        {
            return new PluginConfigurationResult { Success = false, Error = "Enter a valid server host and Port." };
        }

        if (trust is { HostKeyIsTrusted: false })
        {
            return new PluginConfigurationResult { Success = false, Error = "Check and confirm the SSH host key first." };
        }

        var location = new RemoteLocation(connector.Scheme, endpoint.Host, endpoint.Port, connector.NormalizePath(Path.Text),
            new UriBuilder(connector.Scheme, endpoint.Host, endpoint.Port).Uri.AbsoluteUri, (RemoteTlsMode)Tls.SelectedIndex);
        var credentials = new RemoteCredentials(Username.Text, Password.Text, Anonymous.IsChecked == true,
            UseKeyFile.IsChecked == true ? RemoteAuthMethod.PrivateKey : RemoteAuthMethod.Password,
            KeyFile.Text, KeyPassphrase.Text);
        if (!connector.CanConfirmCredentials(credentials))
        {
            return new PluginConfigurationResult { Success = false, Error = "Enter the credentials required by the server." };
        }

        try
        {
            await Task.Run(() =>
            {
                using var session = connector.Connect(location, credentials, cancellationToken);
                session.ListDirectory(location.Path);
            }, cancellationToken);
            return new PluginConfigurationResult
            {
                Success = true,
                Settings = FtpInternetSource.CreateSettings(location, credentials, KeepUpdated.IsChecked == true),
            };
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return new PluginConfigurationResult
            {
                Success = false,
                Error = SecretSanitizer.Sanitize(exception.Message),
            };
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
