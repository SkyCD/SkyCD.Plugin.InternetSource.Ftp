using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkyCD.Plugin.InternetSource.Ftp.Sources;
using SkyCD.SDK.Database.PluginData;
using System.Collections;
using System.Linq.Expressions;
using Xunit;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

public sealed class SftpHostKeyStoreTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "skycd-sftp-tests-" + Guid.NewGuid().ToString("N"));

    private string StorePath => Path.Combine(directory, "sftp-known-hosts.json");

    [Fact]
    public void FileStore_Find_EmptyStore_ReturnsNull()
    {
        Assert.Null(new SftpHostKeyFileStore(StorePath).Find("example.com", 22));
    }

    [Fact]
    public void FileStore_Trust_PersistsTheRecordAndMatchesHostCaseInsensitively()
    {
        var store = new SftpHostKeyFileStore(StorePath);
        store.Trust("Example.COM", 22, new SftpHostKeyInfo("SHA256:abc", "ssh-ed25519"));

        var record = new SftpHostKeyFileStore(StorePath).Find("example.com", 22);

        Assert.NotNull(record);
        Assert.Equal("SHA256:abc", record!.Fingerprint);
        Assert.Equal("ssh-ed25519", record.KeyName);
        Assert.Equal(22, record.Port);
    }

    [Fact]
    public void StorageStore_TrustMatchesCaseInsensitivelyAndReplacesTheSameEndpoint()
    {
        var store = new SftpHostKeyStorageStore(new InMemoryPluginCollection());
        store.Trust("Example.COM", 22, new SftpHostKeyInfo("SHA256:old", "ssh-rsa"));
        store.Trust("example.com", 22, new SftpHostKeyInfo("SHA256:new", "ssh-ed25519"));

        var record = store.Find("example.com", 22);

        Assert.NotNull(record);
        Assert.Equal("SHA256:new", record!.Fingerprint);
        Assert.Equal(22, record.Port);
    }

    [Fact]
    public void StorageStore_DoesNotMatchOtherPortsOrHostsAndRemovesOnlyTheMatch()
    {
        var store = new SftpHostKeyStorageStore(new InMemoryPluginCollection());
        store.Trust("example.com", 22, new SftpHostKeyInfo("SHA256:abc", "ssh-rsa"));

        Assert.Null(store.Find("example.com", 2222));
        Assert.Null(store.Find("other.com", 22));
        Assert.True(store.Remove("EXAMPLE.com", 22));
        Assert.False(store.Remove("example.com", 22));
    }

    [Fact]
    public void StorageStore_SurvivesWhenRebuiltOverTheSameCollection()
    {
        var collection = new InMemoryPluginCollection();
        new SftpHostKeyStorageStore(collection).Trust("example.com", 22, new SftpHostKeyInfo("SHA256:abc", "ssh-ed25519"));

        var record = new SftpHostKeyStorageStore(collection).Find("example.com", 22);

        Assert.NotNull(record);
        Assert.Equal("SHA256:abc", record!.Fingerprint);
    }

    [Fact]
    public void MigrateFrom_ImportsLegacyKeysOnceAndDoesNotDuplicate()
    {
        var legacy = new SftpHostKeyFileStore(StorePath);
        legacy.Trust("example.com", 22, new SftpHostKeyInfo("SHA256:abc", "ssh-rsa"));
        legacy.Trust("other.com", 22, new SftpHostKeyInfo("SHA256:def", "ssh-ed25519"));

        var collection = new InMemoryPluginCollection();
        var store = new SftpHostKeyStorageStore(collection);
        store.MigrateFrom(legacy);
        store.MigrateFrom(legacy);

        Assert.Equal("SHA256:abc", store.Find("example.com", 22)!.Fingerprint);
        Assert.Equal("SHA256:def", store.Find("other.com", 22)!.Fingerprint);
        Assert.Equal(2, collection.Documents.Count);
    }

    [Fact]
    public void Evaluate_UnknownTrustedAndChangedFollowTheStore()
    {
        var service = new SftpHostKeyService(new SftpHostKeyStorageStore(new InMemoryPluginCollection()), (_, _, _) => throw new InvalidOperationException());

        Assert.Equal(SftpHostKeyState.Unknown, service.Evaluate("example.com", 22, "SHA256:abc"));

        service.Trust("example.com", 22, new SftpHostKeyInfo("SHA256:abc", "ssh-rsa"));
        Assert.Equal(SftpHostKeyState.Trusted, service.Evaluate("example.com", 22, "SHA256:abc"));
        Assert.Equal(SftpHostKeyState.Changed, service.Evaluate("example.com", 22, "SHA256:other"));
    }

    [Fact]
    public void FetchHostKey_ReturnsThePresentedKeyWithoutPersistingTrust()
    {
        var presented = new SftpHostKeyInfo("SHA256:probe", "ssh-ed25519");
        var service = new SftpHostKeyService(new SftpHostKeyStorageStore(new InMemoryPluginCollection()), (_, _, _) => presented);

        var fetched = service.FetchHostKey("example.com", 22, default);

        Assert.Same(presented, fetched);
        Assert.Equal(SftpHostKeyState.Unknown, service.Evaluate("example.com", 22, "SHA256:probe"));
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    internal sealed class InMemoryPluginCollection : IPluginCollection<SftpHostKeyRecord, string>
    {
        public Dictionary<string, SftpHostKeyRecord> Documents { get; } = new(StringComparer.Ordinal);
        public string Name => "sftp-known-hosts";
        public event EventHandler<SftpHostKeyRecord>? Changed { add { } remove { } }
        public SftpHostKeyRecord? FindById(string id) => Documents.GetValueOrDefault(id);
        public SftpHostKeyRecord? this[string id] { get => FindById(id); set { if (value is null) Documents.Remove(id); else Documents[id] = value; } }
        private IQueryable<SftpHostKeyRecord> Query => Documents.Values.AsQueryable();
        public Type ElementType => Query.ElementType;
        public Expression Expression => Query.Expression;
        public IQueryProvider Provider => Query.Provider;
        public bool IsReadOnly => false;
        public void Add(SftpHostKeyRecord item) => Documents[item.Id] = item;
        public void Clear() => Documents.Clear();
        public bool Contains(SftpHostKeyRecord item) => Equals(FindById(item.Id), item);
        public bool Remove(SftpHostKeyRecord item) => Documents.Remove(item.Id);
        public IEnumerator<SftpHostKeyRecord> GetEnumerator() => Query.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
