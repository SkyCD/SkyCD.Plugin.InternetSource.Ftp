using System;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;

namespace SkyCD.Plugin.InternetSource.Ftp.Views;

/// <summary>
/// Explicit SSH host-key confirmation for the SFTP connection form. The presented key is only
/// read on request, and trust is persisted solely when the user confirms it.
/// </summary>
public sealed partial class SftpHostKeyFieldsViewModel : ObservableObject, IDisposable
{
    private readonly IRemoteConnectionEndpoint endpoint;
    private readonly SftpHostKeyService hostKeys;
    private readonly CancellationTokenSource lifetime = new();
    private SftpHostKeyInfo? presentedHostKey;
    private bool disposed;

    internal SftpHostKeyFieldsViewModel(IRemoteConnectionEndpoint endpoint, SftpHostKeyService hostKeys)
    {
        this.endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        this.hostKeys = hostKeys ?? throw new ArgumentNullException(nameof(hostKeys));
        endpoint.PropertyChanged += OnEndpointChanged;
        RefreshState();
    }

    public bool IsTrustAvailable => presentedHostKey is not null && !HostKeyIsTrusted;

    [ObservableProperty] private string hostKeyStatus = string.Empty;

    [ObservableProperty] private string hostKeyFingerprint = string.Empty;

    [ObservableProperty] private bool hostKeyIsTrusted;

    [ObservableProperty] private string hostKeyTrustButtonLabel = string.Empty;

    private bool CanCheckHostKey() => HostKeysAllowed();

    [RelayCommand(CanExecute = nameof(CanCheckHostKey))]
    private async Task CheckHostKeyAsync()
    {
        if (!HostKeysAllowed())
        {
            return;
        }

        var host = endpoint.Host;
        var port = endpoint.Port;
        HostKeyStatus = $"Checking the SSH host key of {host}...";
        HostKeyFingerprint = string.Empty;
        presentedHostKey = null;
        NotifyHostKeyChanged();

        try
        {
            var token = lifetime.Token;
            var presented = await Task.Run(() => hostKeys.FetchHostKey(host, port, token), token);
            if (!IsSameEndpoint(host, port))
            {
                return;
            }

            presentedHostKey = presented;
            HostKeyFingerprint = presented.Fingerprint;
            SetHostKeyState(hostKeys.Evaluate(host, port, presented.Fingerprint));
        }
        catch (Exception ex)
        {
            if (!IsSameEndpoint(host, port))
            {
                return;
            }

            HostKeyIsTrusted = false;
            HostKeyTrustButtonLabel = "Trust";
            HostKeyStatus = $"Could not check the SSH host key of {host}: {SecretSanitizer.Sanitize(ex.Message)}";
            NotifyHostKeyChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(IsTrustAvailable))]
    private void TrustHostKey()
    {
        if (presentedHostKey is null)
        {
            return;
        }

        hostKeys.Trust(endpoint.Host, endpoint.Port, presentedHostKey);
        SetHostKeyState(SftpHostKeyState.Trusted);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        lifetime.Cancel();
        lifetime.Dispose();
        endpoint.PropertyChanged -= OnEndpointChanged;
    }

    private void OnEndpointChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(IRemoteConnectionEndpoint.Host) or nameof(IRemoteConnectionEndpoint.Port)))
        {
            return;
        }

        presentedHostKey = null;
        HostKeyFingerprint = string.Empty;
        RefreshState();
        CheckHostKeyCommand.NotifyCanExecuteChanged();
    }

    private bool HostKeysAllowed() =>
        !disposed && !string.IsNullOrWhiteSpace(endpoint.Host) && endpoint.Port is >= 1 and <= 65535;

    private bool IsSameEndpoint(string host, int port) => !disposed && endpoint.Host == host && endpoint.Port == port;

    private void RefreshState()
    {
        var record = HostKeysAllowed() ? hostKeys.Find(endpoint.Host, endpoint.Port) : null;
        if (record is null)
        {
            HostKeyFingerprint = string.Empty;
            SetHostKeyState(SftpHostKeyState.Unknown);
            return;
        }

        HostKeyFingerprint = record.Fingerprint;
        SetHostKeyState(SftpHostKeyState.Trusted);
    }

    private void SetHostKeyState(SftpHostKeyState state)
    {
        HostKeyIsTrusted = state == SftpHostKeyState.Trusted;
        HostKeyStatus = state switch
        {
            SftpHostKeyState.Trusted => "The SSH host key is trusted.",
            SftpHostKeyState.Changed => "The SSH host key has changed.",
            _ => "The SSH host key is not trusted.",
        };
        HostKeyTrustButtonLabel = state == SftpHostKeyState.Changed ? "Replace" : "Trust";
        NotifyHostKeyChanged();
    }

    private void NotifyHostKeyChanged()
    {
        TrustHostKeyCommand.NotifyCanExecuteChanged();
        CheckHostKeyCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(IsTrustAvailable));
    }
}
