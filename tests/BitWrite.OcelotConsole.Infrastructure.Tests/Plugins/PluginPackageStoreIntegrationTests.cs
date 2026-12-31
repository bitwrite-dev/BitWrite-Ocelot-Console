using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Infrastructure.Services;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using StackExchange.Redis;
using Xunit;
using DomainEnvironmentName = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName;
using DomainEvent = BitWrite.OcelotConsole.Domain.Events.DomainEvent;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using DomainPublication = BitWrite.OcelotConsole.Domain.Aggregates.Publication.Publication;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using DomainSnapshotVersion = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.SnapshotVersion;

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
    public async Task GetSchemaAsync_ReadsSchemaAndDefaultsFromExactImmutablePackage()
    {
        var imported = await _store.ImportAsync(new MemoryStream(CreatePackage("schema-build")), "integration-test");

        var schema = await _store.GetSchemaAsync(
            _pluginId,
            _packageId,
            "1.0.0",
            imported.ContentDigest,
            ConfigurationScope.Gateway);

        schema.Should().NotBeNull();
        schema!.Scope.Should().Be(ConfigurationScope.Gateway);
        schema.SchemaVersion.Should().Be("1.0");
        schema.JsonSchema.Should().Contain("\"source\"");
        schema.DefaultConfiguration.Should().Be("""{"source":"Header","headerName":"X-Consumer-Id"}""");
        schema.ConfigurationRequirement.Should().Be(ConfigurationRequirement.Optional);
        ConfigurationSchemaValidator.Validate(
            schema,
            ConfigurationScope.Gateway,
            BitWrite.OcelotConsole.Plugin.Abstractions.PluginId.Create(_pluginId)).IsValid.Should().BeTrue();
        ConfigurationDocument.TryFromJson(schema.DefaultConfiguration, out var defaultDocument, out _).Should().BeTrue();
        ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            defaultDocument,
            ConfigurationScope.Gateway,
            BitWrite.OcelotConsole.Plugin.Abstractions.PluginId.Create(_pluginId)).IsValid.Should().BeTrue();

        var wrongDigest = await _store.GetSchemaAsync(
            _pluginId,
            _packageId,
            "1.0.0",
            new string('0', 64),
            ConfigurationScope.Gateway);
        wrongDigest.Should().BeNull();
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
    public async Task ImportedPackage_CanBeRegisteredCapturedLockedIntoSnapshotAndPublished()
    {
        var imported = await _store.ImportAsync(
            new MemoryStream(CreatePackage("release-lifecycle-build")),
            "integration-test");
        var localCatalog = new EmptyConfigurationPluginCatalog();
        var manifestCatalog = new PluginManifestCatalog(_store, localCatalog);

        DomainPlugin? registeredPlugin = null;
        var pluginRepository = new Mock<IPluginRepository>();
        pluginRepository.Setup(repository => repository.AddFencedAsync(
                It.IsAny<DomainPlugin>(),
                "test-fencing-token",
                It.IsAny<CancellationToken>()))
            .Callback<DomainPlugin, string, CancellationToken>((plugin, _, _) => registeredPlugin = plugin)
            .ReturnsAsync(new PluginRegistrationLifecycleToken(7, 1));
        var events = new TestDomainEventDispatcher();
        var fencedLock = new TestFencedDistributedLock();

        var registration = await new RegisterPluginCommandHandler(
            pluginRepository.Object,
            manifestCatalog,
            events,
            fencedLock).HandleAsync(new RegisterPluginCommand(_pluginId, "integration-test"));

        registration.PluginId.Should().Be(_pluginId);
        registration.Manifest.PackageDigest.Should().Be(imported.ContentDigest);
        registeredPlugin.Should().NotBeNull();
        registeredPlugin!.Metadata.Version.Should().Be(imported.PackageVersion);
        registeredPlugin.Metadata.PackageDigest.Should().Be(imported.ContentDigest);

        var profile = PluginActivationProfile.Create();
        var domainPluginId = DomainPluginId.From(_pluginId);
        profile.SetActivation(PluginActivationScope.Gateway, domainPluginId, PluginActivation.Enabled);
        profile.SetGatewayPluginOrder([domainPluginId]);
        pluginRepository.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([registeredPlugin]);

        var activationProfiles = new Mock<IPluginActivationProfileRepository>();
        activationProfiles.Setup(repository => repository.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(profile);
        var revisionStore = new Mock<IConfigurationRevisionStore>();
        revisionStore.Setup(store => store.GetCurrentAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(ConfigurationRevision.From(4));
        var routes = new Mock<IRouteRepository>();
        routes.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var services = new Mock<IServiceRepository>();
        services.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        var captureProvider = new PluginExecutionConfigurationCaptureProvider(
            routes.Object,
            services.Object,
            pluginRepository.Object,
            activationProfiles.Object,
            localCatalog,
            new FixedEnvironmentContext(DomainEnvironmentName.From("Production")),
            revisionStore.Object,
            Mock.Of<IPluginDefaultConfigurationRepository>(),
            _store);

        var capture = await captureProvider.CaptureAsync();
        capture.Plugins.Should().ContainSingle()
            .Which.ContentDigest.Should().Be(imported.ContentDigest);

        var plan = PluginExecutionPlanBuilder.Build(capture);
        plan.IsValid.Should().BeTrue(plan.Diagnostics.Select(item => item.Message).FirstOrDefault());
        plan.Plan.Should().NotBeNull();
        plan.Plan!.GatewayPlugins.Should().ContainSingle();
        plan.Plan.GatewayPlugins[0].PackageVersion.ToString().Should().Be(imported.PackageVersion);
        plan.Plan.GatewayPlugins[0].ContentDigest.Should().Be(imported.ContentDigest);
        plan.Plan.GatewayPlugins[0].Configuration.Json.Should()
            .Be("""{"source":"Header","headerName":"X-Consumer-Id"}""");

        const string ocelotJson = """{"GlobalConfiguration":{},"Routes":[]}""";
        var artifacts = SnapshotArtifactFactory.Create(
            ocelotJson,
            plan.Plan,
            new SnapshotManifestContext(capture.SourceRevision, "integration-test"));
        var snapshot = DomainSnapshot.Create(
            ocelotJson,
            ConfigurationHash.FromBytes(SHA256.HashData(Encoding.UTF8.GetBytes(ocelotJson))),
            DomainSnapshotVersion.From(2),
            "integration-test",
            validationResults: [new BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.ValidationResult
            {
                Rule = "Integration",
                IsValid = true,
            }],
            artifacts: artifacts);

        var consistencyValidator = new Mock<IConfigurationConsistencyValidator>();
        consistencyValidator.Setup(validator => validator.ValidateGlobalConfiguration(
                It.IsAny<BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.OcelotVersion>(),
                It.IsAny<IEnumerable<string>>()))
            .Returns(Array.Empty<BitWrite.OcelotConsole.Domain.Services.ValidationError>());
        var featureResolver = new Mock<IOcelotFeatureResolver>();
        featureResolver.Setup(resolver => resolver.IsFeatureSupported(
                It.IsAny<string>(),
                It.IsAny<BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.OcelotVersion>()))
            .Returns(true);
        var capturedGatewayPlugins = capture.Plugins
            .Where(plugin => plugin.Group == PluginGroup.Gateway)
            .ToDictionary(
                plugin => plugin.PluginId.Value,
                plugin => new CapturedGatewayPluginValidationMetadata(
                    plugin.GatewaySchema,
                    plugin.SupportedOcelotVersions),
                StringComparer.Ordinal);
        var snapshotValidation = new SnapshotValidator(
                localCatalog,
                consistencyValidator.Object,
                featureResolver.Object)
            .ValidateForSealing(snapshot, OcelotVersion.V20_0, capturedGatewayPlugins);
        snapshotValidation.IsValid.Should().BeTrue(
            string.Join("; ", snapshotValidation.Diagnostics.Select(diagnostic => diagnostic.Message)));

        SnapshotArtifactVerifier.Verify(
            snapshot.Artifacts,
            expectedOcelotContent: snapshot.Content).IsValid.Should().BeTrue();
        var lockEntry = SnapshotManifestBuilder.LockPlugins(plan.Plan).Should().ContainSingle().Subject;
        lockEntry.PluginId.Should().Be(_pluginId);
        lockEntry.PackageVersion.Should().Be(imported.PackageVersion);
        lockEntry.ContentDigest.Should().Be(imported.ContentDigest);

        var snapshotRepository = new Mock<ISnapshotRepository>();
        snapshotRepository.Setup(repository => repository.GetAsync(
                DomainSnapshotVersion.From(2),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(snapshot);
        snapshotRepository.Setup(repository => repository.UpdateMetadataAsync(
                snapshot,
                It.IsAny<long>(),
                It.IsAny<string>(),
                It.IsAny<string?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var publications = new Mock<IPublicationRepository>();
        publications.Setup(repository => repository.RegisterCurrentAsync(
                It.IsAny<DomainPublication>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPublication publication, CancellationToken _) =>
                new PublicationRegistrationResult(
                    PublicationRegistrationOutcome.Registered,
                    publication.Id));
        var gateways = new Mock<IGatewayRepository>();
        var distributedLock = new Mock<IDistributedLock>();
        distributedLock.Setup(lockService => lockService.AcquireAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new LockResult(true, "publish-lock", null));

        var publicationId = await new PublishSnapshotCommandHandler(
            snapshotRepository.Object,
            publications.Object,
            gateways.Object,
            new TestSnapshotIntegrityVerifier(),
            distributedLock.Object,
            new TestRedisPublisher(),
            events,
            Mock.Of<StackExchange.Redis.IConnectionMultiplexer>()).HandleAsync(
                new PublishSnapshotCommand(
                    snapshot.Version.Value.ToString(),
                    "integration-test",
                    DomainEnvironmentName.From("Production")));

        publicationId.Should().NotBeNull();
        snapshot.Status.ToString().Should().Be("Published");
        publications.Verify(repository => repository.RegisterCurrentAsync(
            It.Is<DomainPublication>(publication =>
                publication.SnapshotId == snapshot.Id &&
                publication.SnapshotVersion == snapshot.Version &&
                publication.Environment == DomainEnvironmentName.From("Production")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    private sealed class EmptyConfigurationPluginCatalog : IConfigurationPluginCatalog
    {
        public IReadOnlyList<PluginManifest> Manifests => [];
        public PluginDiscoveryResult Discovery { get; } = new([], []);
        public IConfigurationPlugin? Find(string pluginId) => null;
    }

    private sealed class TestFencedDistributedLock : IFencedDistributedLock
    {
        public Task<FencedLockResult> AcquireFencedAsync(
            string resource,
            TimeSpan expiry,
            TimeSpan? waitTimeout = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new FencedLockResult(true, "test-fencing-token", null));

        public Task<bool> RenewFencedAsync(
            string resource,
            string token,
            TimeSpan expiry,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task ReleaseAsync(
            string resource,
            string token,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class TestDomainEventDispatcher : IDomainEventDispatcher
    {
        public Task DispatchAsync<TEvent>(
            TEvent domainEvent,
            CancellationToken cancellationToken = default)
            where TEvent : DomainEvent =>
            Task.CompletedTask;

        public Task DispatchAsync(
            IEnumerable<DomainEvent> domainEvents,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class TestRedisPublisher : IRedisPublisher
    {
        public Task PublishAsync(
            string channel,
            string message,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task PublishAsync<T>(
            string channel,
            T message,
            CancellationToken cancellationToken = default)
            where T : class =>
            Task.CompletedTask;
    }

    private sealed class TestSnapshotIntegrityVerifier : ISnapshotIntegrityVerifier
    {
        public ConfigurationHash ComputeHash(string content) =>
            ConfigurationHash.FromBytes(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

        public bool VerifyHash(string content, ConfigurationHash expectedHash) =>
            ComputeHash(content) == expectedHash;

        public bool VerifyImmutability(string content, ConfigurationHash originalHash) =>
            VerifyHash(content, originalHash);

        public void ValidateIntegrity(
            string content,
            ConfigurationHash expectedHash,
            DomainSnapshotVersion version)
        {
            if (!VerifyHash(content, expectedHash))
                throw new InvalidOperationException($"Snapshot {version} integrity verification failed.");
        }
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
            Add(archive, "bitwrite/configuration.schema.json",
                """{"type":"object","properties":{"source":{"type":"string","enum":["Header","Claim"]}},"required":["source"]}""");
            Add(archive, "bitwrite/configuration.default.json",
                """{"source":"Header","headerName":"X-Consumer-Id"}""");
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
