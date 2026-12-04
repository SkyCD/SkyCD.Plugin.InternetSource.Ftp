using System;
using System.ComponentModel;
using System.Threading.Tasks;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.Plugin.InternetSource.Ftp.Views;
using SkyCD.SDK.Capabilities.Sources;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class SftpHostKeyFieldsViewModelTests : IDisposable
{
    private readonly string directory = System.IO.Path.Combine(
        System.IO.Path.GetTempPath(), "skycd-sftp-ui-tests-" + Guid.NewGuid().ToString("N"));

    private string StorePath => System.IO.Path.Combine(directory, "sftp-known-hosts.json");

    [Fact]
    public async Task CheckAndTrust_IsExplicitAndPersistent()
    {
        var service = new SftpHostKeyService(new SftpHostKeyFileStore(StorePath), (_, _, _) =>
            new SftpHostKeyInfo("SHA256:probe", "ssh-ed25519"));
        using var endpoint = new FakeEndpoint { Host = "example.com", Port = 22 };
        using var fields = new SftpHostKeyFieldsViewModel(endpoint, service);

        Assert.False(fields.TrustHostKeyCommand.CanExecute(null));

        await fields.CheckHostKeyCommand.ExecuteAsync(null);
        Assert.Equal("SHA256:probe", fields.HostKeyFingerprint);
        Assert.False(fields.HostKeyIsTrusted);
        Assert.True(fields.TrustHostKeyCommand.CanExecute(null));

        fields.TrustHostKeyCommand.Execute(null);
        Assert.True(fields.HostKeyIsTrusted);
        Assert.Equal(SftpHostKeyState.Trusted, service.Evaluate("example.com", 22, "SHA256:probe"));

        using var reopened = new SftpHostKeyFieldsViewModel(endpoint, service);
        Assert.True(reopened.HostKeyIsTrusted);
        Assert.Equal("SHA256:probe", reopened.HostKeyFingerprint);
    }

    [Fact]
    public async Task ChangedHostKey_OffersReplacement()
    {
        var service = new SftpHostKeyService(new SftpHostKeyFileStore(StorePath), (_, _, _) =>
            new SftpHostKeyInfo("SHA256:new", "ssh-ed25519"));
        service.Trust("example.com", 22, new SftpHostKeyInfo("SHA256:old", "ssh-rsa"));
        using var endpoint = new FakeEndpoint { Host = "example.com", Port = 22 };
        using var fields = new SftpHostKeyFieldsViewModel(endpoint, service);

        await fields.CheckHostKeyCommand.ExecuteAsync(null);

        Assert.False(fields.HostKeyIsTrusted);
        Assert.Equal("SHA256:new", fields.HostKeyFingerprint);
        Assert.Equal("Replace", fields.HostKeyTrustButtonLabel);
    }

    [Fact]
    public void EndpointChange_ResetsThePresentedKey()
    {
        var service = new SftpHostKeyService(new SftpHostKeyFileStore(StorePath), (_, _, _) => throw new InvalidOperationException());
        service.Trust("example.com", 22, new SftpHostKeyInfo("SHA256:old", "ssh-rsa"));
        using var endpoint = new FakeEndpoint { Host = "example.com", Port = 22 };
        using var fields = new SftpHostKeyFieldsViewModel(endpoint, service);
        Assert.True(fields.HostKeyIsTrusted);

        endpoint.Port = 2222;

        Assert.False(fields.HostKeyIsTrusted);
        Assert.Equal(string.Empty, fields.HostKeyFingerprint);
    }

    public void Dispose()
    {
        if (System.IO.Directory.Exists(directory))
        {
            System.IO.Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class FakeEndpoint : IRemoteConnectionEndpoint, IDisposable
    {
        private string host = string.Empty;
        private int port;

        public string Host
        {
            get => host;
            set
            {
                host = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Host)));
            }
        }

        public int Port
        {
            get => port;
            set
            {
                port = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Port)));
            }
        }

        public event PropertyChangedEventHandler? PropertyChanged;

        public void Dispose()
        {
        }
    }
}
