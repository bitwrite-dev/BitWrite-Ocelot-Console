using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public sealed class PluginPackageStoreIntegrationTests : IAsyncLifetime
{
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly string _packageId = $"BitWrite.Plugin.Tests.{Guid.NewGuid():N}";
    private readonly string _pluginId = $"plugin-tests-{Guid.NewGuid():N}";
    private readonly string _storageRoot = Path.Combine(Path.GetTempPath(), "bitwrite-plugin-packages", Guid.NewGuid().ToString("N"));
    private readonly IDatabase _database;
    private readonly PluginPackageStore _store;

    public PluginPackageStoreIntegrationTests()
    {
        _database = _redis.GetDatabase();
        _store = new PluginPackageStore(_redis, _storageRoot, new PluginPackageInspector());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        var identity = PackageIdentity(_packageId, "1.0.0");
        await _database.KeyDeleteAsync($"ocelot:plugin-package:{identity}");
        await _database.SetRemoveAsync("ocelot:index:plugin-packages", identity);
        _redis.Dispose();
        if (Directory.Exists(_storageRoot)) Directory.Delete(_storageRoot, recursive: true);
    }

    [Fact]
    public async Task ImportAsync_StoresImmutableBytesAndMetadata_AndSupportsRetrieval()
    {
        var bytes = CreatePackage("first-build");

        var imported = await _store.ImportAsync(new MemoryStream(bytes), "integration-test");
        var loaded = await _store.GetAsync(_packageId, "1.0.0");
        var contentPath = await _store.GetContentPathAsync(_packageId, "1.0.0");
        var listed = await _store.ListAsync();
        var byPluginId = await _store.ListAsync(_pluginId, null, null);
        var byVersion = await _store.ListAsync(null, "1.0.0", null);
        var byDigest = await _store.ListAsync(null, null, imported.ContentDigest);
        var noMatch = await _store.ListAsync("plugin-does-not-exist", null, null);

        imported.ContentDigest.Should().Be(Digest(bytes));
        loaded.Should().NotBeNull();
        loaded!.PluginId.Should().Be(_pluginId);
        loaded.ContentDigest.Should().Be(imported.ContentDigest);
        contentPath.Should().NotBeNull();
        (await File.ReadAllBytesAsync(contentPath!)).Should().Equal(bytes);
        listed.Should().ContainSingle(x => x.PackageId == _packageId && x.PackageVersion == "1.0.0");
        byPluginId.Should().ContainSingle(x => x.PluginId == _pluginId);
        byVersion.Should().ContainSingle(x => x.PackageVersion == "1.0.0");
        byDigest.Should().ContainSingle(x => x.ContentDigest == imported.ContentDigest);
        noMatch.Should().BeEmpty();

        var duplicate = await _store.ImportAsync(new MemoryStream(bytes), "second-import");
        duplicate.ContentDigest.Should().Be(imported.ContentDigest);
        duplicate.ImportedBy.Should().Be("integration-test");
    }

    [Fact]
    public async Task ImportedRuntimePackage_IsAvailableThroughManifestCatalogWithoutLoadingItsAssembly()
    {
        var imported = await _store.ImportAsync(new MemoryStream(CreatePackage("runtime-plugin")), "integration-test");
        var configurationCatalog = new ConfigurationPluginCatalog(Array.Empty<IConfigurationPlugin>());
        var catalog = new PluginManifestCatalog(configurationCatalog, _store);

        var manifest = await catalog.FindAsync(_pluginId);
        var discovery = await catalog.GetDiscoveryAsync();

        manifest.Should().NotBeNull();
        manifest!.Id.Should().Be(_pluginId);
        manifest.PackageId.Should().Be(_packageId);
        manifest.PackageDigest.Should().Be(imported.ContentDigest);
        discovery.Available.Should().ContainSingle(entry =>
            entry.PluginId == _pluginId &&
            entry.Manifest!.PackageDigest == imported.ContentDigest);
    }

    [Fact]
    public async Task ImportAsync_RejectsDifferentBytesForExistingPackageVersion()
    {
        await _store.ImportAsync(new MemoryStream(CreatePackage("first-build")), "integration-test");

        var act = () => _store.ImportAsync(new MemoryStream(CreatePackage("different-build")), "integration-test");

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*already exists with different content*");
    }

    [Fact]
    public async Task GetContentPathAsync_RejectsCorruptedStoredBytes()
    {
        await _store.ImportAsync(new MemoryStream(CreatePackage("first-build")), "integration-test");
        var path = await _store.GetContentPathAsync(_packageId, "1.0.0");
        await File.WriteAllTextAsync(path!, "corrupted");

        var act = () => _store.GetContentPathAsync(_packageId, "1.0.0");

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*SHA-256 integrity*");
    }

    private byte[] CreatePackage(string assemblyMarker)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, $"{_packageId}.nuspec",
                $"<?xml version=\"1.0\"?><package><metadata><id>{_packageId}</id><version>1.0.0</version></metadata></package>");
            Add(archive, "bitwrite/manifest.json",
                $$"""
                {
                  "manifestVersion": "1.0",
                  "id": "{{_pluginId}}",
                  "name": "Package Store Test",
                  "version": "1.0.0",
                  "publisher": "BitWrite",
                  "packageId": "{{_packageId}}",
                  "group": "Gateway",
                  "compatibility": {
                    "minimumBitWriteVersion": "1.0.0",
                    "supportedTargetFrameworks": ["net10.0"],
                    "supportedOcelotVersions": ["20.0.0"]
                  }
                }
                """);
            Add(archive, "bitwrite/runtime.json",
                """
                {
                  "schemaVersion": "1.0",
                  "runtimeContractVersion": "1.0",
                  "targetFramework": "net10.0",
                  "entryAssembly": "lib/net10.0/Sample.dll",
                  "entryType": "Sample.SamplePlugin"
                }
                """);
            Add(archive, "lib/net10.0/Sample.dll", assemblyMarker);
            Add(archive, "lib/net10.0/Sample.deps.json", "{}");
        }
        return stream.ToArray();
    }

    private static void Add(ZipArchive archive, string path, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open(), Encoding.UTF8);
        writer.Write(content);
    }

    private static string Digest(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private static string PackageIdentity(string packageId, string version) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{packageId.ToLowerInvariant()}\n{version}")))
            .ToLowerInvariant();
}
