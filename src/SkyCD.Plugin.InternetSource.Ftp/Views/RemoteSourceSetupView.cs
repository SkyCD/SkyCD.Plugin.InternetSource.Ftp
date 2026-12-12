using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Configuration;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.UI.Controls.Inputs;

namespace SkyCD.Plugin.InternetSource.Ftp.Views;

internal sealed class RemoteSourceSetupView : UserControl
{
    private readonly IFtpTransport connector;
    private readonly TextBox host;
    private readonly SkyNumericUpDown port;
    private readonly TextBox path;
    private readonly TextBox username;
    private readonly TextBox password;
    private readonly TextBox keyFile;
    private readonly TextBox keyPassphrase;
    private readonly CheckBox anonymous;
    private readonly CheckBox useKeyFile;
    private readonly CheckBox keepUpdated;
    private readonly ComboBox tls;
    private readonly Endpoint endpoint = new();
    private readonly SftpHostKeyFieldsViewModel? trust;

    internal RemoteSourceSetupView(IFtpTransport connector)
    {
        this.connector = connector;
        var isSftp = connector is SftpCatalogConnector;
        var fields = new StackPanel();
        fields.Bind(StackPanel.SpacingProperty, fields.GetResourceObservable("SkySpaceSm"));
        host = AddField(fields, "Host");
        port = new SkyNumericUpDown { Minimum = 1, Maximum = 65535, Value = connector.DefaultPort, Watermark = "Port" };
        AutomationProperties.SetName(port, "Port");
        fields.Children.Add(port);
        path = AddField(fields, "Remote folder", "/");
        anonymous = new CheckBox { Content = "Anonymous", IsChecked = !isSftp, IsVisible = !isSftp };
        fields.Children.Add(anonymous);

        username = AddField(fields, "Username");
        password = AddField(fields, "Password", secret: true);
        useKeyFile = new CheckBox { Content = "Use an SSH private key", IsVisible = isSftp };
        fields.Children.Add(useKeyFile);
        keyFile = AddField(fields, "Private key file");
        keyPassphrase = AddField(fields, "Private key passphrase", secret: true);
        tls = new ComboBox
        {
            ItemsSource = new[] { "Off", "Explicit TLS", "Implicit TLS" },
            SelectedIndex = (int)connector.DefaultTlsMode,
            Classes = { "source-field" },
            IsVisible = !isSftp,
        };
        AutomationProperties.SetName(tls, "TLS mode");
        fields.Children.Add(tls);
        keepUpdated = new CheckBox { Content = "Sync automatically", IsChecked = false };
        fields.Children.Add(keepUpdated);
        if (!isSftp)
        {
            var defaultPort = connector.DefaultPort;
            tls.SelectionChanged += (_, _) =>
            {
                var previousDefault = defaultPort;
                defaultPort = tls.SelectedIndex == (int)RemoteTlsMode.Implicit ? 990 : 21;
                if (port.Value == previousDefault)
                {
                    port.Value = defaultPort;
                }
            };
        }

        void RefreshCredentials()
        {
            var useAnonymous = anonymous.IsChecked == true;
            var useKey = useKeyFile.IsChecked == true;
            username.IsEnabled = !useAnonymous;
            password.IsVisible = !useKey;
            password.IsEnabled = !useAnonymous;
            keyFile.IsVisible = useKey;
            keyPassphrase.IsVisible = useKey;
        }

        anonymous.IsCheckedChanged += (_, _) => RefreshCredentials();
        useKeyFile.IsCheckedChanged += (_, _) => RefreshCredentials();
        RefreshCredentials();
        if (connector is SftpCatalogConnector sftp)
        {
            trust = new SftpHostKeyFieldsViewModel(endpoint, sftp.HostKeys);
            fields.Children.Add(new SftpHostKeyFields { DataContext = trust });
        }

        host.TextChanged += (_, _) => UpdateEndpoint();
        port.ValueChanged += (_, _) => UpdateEndpoint();
        UpdateEndpoint();
        Content = fields;
    }

    private void UpdateEndpoint()
    {
        endpoint.Host = host.Text?.Trim() ?? string.Empty;
        endpoint.Port = port.Value is >= 1 and <= 65535 ? (int)port.Value.Value : 0;
    }

    private static TextBox AddField(Panel fields, string label, string? value = null, bool secret = false)
    {
        var input = new TextBox
        {
            Text = value,
            PlaceholderText = label,
            Classes = { "source-field" },
            PasswordChar = secret ? '●' : '\0',
        };
        AutomationProperties.SetName(input, label);
        fields.Children.Add(input);
        return input;
    }

    internal async Task<PluginConfigurationResult> AcceptAsync(CancellationToken cancellationToken)
    {
        UpdateEndpoint();
        if (Uri.CheckHostName(endpoint.Host) == UriHostNameType.Unknown || endpoint.Port is < 1 or > 65535)
        {
            return new PluginConfigurationResult { Success = false, Error = "Enter a valid server host and port." };
        }

        if (trust is { HostKeyIsTrusted: false })
        {
            return new PluginConfigurationResult { Success = false, Error = "Check and confirm the SSH host key first." };
        }

        var location = new RemoteLocation(connector.Scheme, endpoint.Host, endpoint.Port, connector.NormalizePath(path.Text),
            new UriBuilder(connector.Scheme, endpoint.Host, endpoint.Port).Uri.AbsoluteUri, (RemoteTlsMode)tls.SelectedIndex);
        var credentials = new RemoteCredentials(username.Text, password.Text, anonymous.IsChecked == true,
            useKeyFile.IsChecked == true ? RemoteAuthMethod.PrivateKey : RemoteAuthMethod.Password,
            keyFile.Text, keyPassphrase.Text);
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
                Settings = FtpInternetSource.CreateSettings(location, credentials, keepUpdated.IsChecked == true),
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
