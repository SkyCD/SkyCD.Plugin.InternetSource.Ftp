using SkyCD.SDK.Services;
using SkyCD.SDK.Services.Exceptions;
using SkyCD.SDK.Collections;
using SkyCD.SDK.Models;

namespace SkyCD.Plugin.InternetSource.Ftp.Tests;

internal static class RemoteCatalogTestSetup
{
    internal static IPluginIconResolver Icons { get; } = new HeadlessIconResolver();

    internal sealed class TestSettingsStorage : IPluginDatabaseService
    {
        private readonly SftpHostKeyStoreTests.InMemoryPluginCollection collection = new();

        public IPluginSettingsCollection<TSettings, TId> GetSettingsCollection<TSettings, TId>() where TSettings : class, IModel<TId>, new() where TId : notnull => throw new System.NotSupportedException();

        public IPluginTemporaryCollection<TRecord, TId> CreateTemporaryCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull =>
            throw new System.NotSupportedException();

        public IPluginCollection<TRecord, TId> GetCollection<TRecord, TId>(string name) where TRecord : class, IModel<TId> where TId : notnull
        {
            Xunit.Assert.Equal(collection.Name, name);
            return (IPluginCollection<TRecord, TId>)(object)collection;
        }
    }

    private sealed class HeadlessIconResolver : IPluginIconResolver
    {
        public object ResolveEmoji(string emoji) => throw new PluginIconResolutionException(emoji);

        public object ResolveImage(byte[] encodedImage) => throw new PluginIconResolutionException("encoded artwork");
    }
}
