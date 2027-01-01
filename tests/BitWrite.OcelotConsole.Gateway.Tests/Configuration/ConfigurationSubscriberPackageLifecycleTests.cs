using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.Official.RuntimePlugin;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using NuGet.Packaging.Signing;
using ocelot.gateway.node1.Activation;
using ocelot.gateway.node1.Configuration;
using StackExchange.Redis;
using Xunit;
using CryptoHashAlgorithmName = System.Security.Cryptography.HashAlgorithmName;

namespace BitWrite.OcelotConsole.Gateway.Tests.Configuration;

/// <summary>
/// Runs two independent ConfigurationSubscribers against the same immutable
/// Snapshot and signed Plugin package. This covers the existing CurrentVersion,
/// package resolution, verification, Runtime preparation/start, dispatch-cache,
/// Ocelot acknowledgement, and Request Gate activation path.
/// </summary>
public sealed class ConfigurationSubscriberPackageLifecycleTests
{
    private const string PluginIdValue = "com.bitwrite.release-lifecycle-sample";
    private const string PackageId = "BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample";
    private const string PackageVersion = "1.0.0-preview.1";
    private const string MiddlewareHeader = "X-BitWrite-Release-Lifecycle-Sample";

    [Fact]
    public async Task RollbackToHistoricalPublication_RetrievesAndActivatesItsExactPluginPackage()
    {
        using var publisher = CreatePublisherCertificate();
        var publisherFingerprint = Fingerprint(publisher);
        var historicalPackageVersion = "1.0.0-preview.1";
        var currentPackageVersion = "1.0.0-preview.2";
        var historicalPackageBytes = await CreateSignedPackageAsync(publisher, historicalPackageVersion);
        var currentPackageBytes = await CreateSignedPackageAsync(publisher, currentPackageVersion);
        var historicalDigest = Convert.ToHexString(SHA256.HashData(historicalPackageBytes)).ToLowerInvariant();
        var currentDigest = Convert.ToHexString(SHA256.HashData(currentPackageBytes)).ToLowerInvariant();
        var historicalPublicationId = Guid.NewGuid().ToString();
        var currentPublicationId = Guid.NewGuid().ToString();
        var historicalSnapshotId = Guid.NewGuid().ToString();
        var currentSnapshotId = Guid.NewGuid().ToString();
        const string ocelotJson = """{"globalConfiguration":{"baseUrl":"http://orders:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";

        await using var node = await GatewayNodeHarness.StartAsync(
            "gateway-node-rollback",
            "33333333-3333-3333-3333-333333333333",
            currentPackageBytes,
            publisherFingerprint,
            CreateSnapshotDocument(ocelotJson, currentDigest, currentSnapshotId, currentPackageVersion, 3),
            currentPublicationId,
            currentSnapshotId,
            "3",
            historicalPublicationId,
            historicalSnapshotId,
            CreateSnapshotDocument(ocelotJson, historicalDigest, historicalSnapshotId, historicalPackageVersion, 2),
            "2",
            historicalPackageBytes,
            historicalDigest);

        node.ActiveExecution.Release.PublicationId.Should().Be(currentPublicationId);
        node.ActiveExecution.Runtime!.Packages.Single().Manifest.Version.Should().Be(currentPackageVersion);
        node.ActiveExecution.Runtime.Packages.Single().ContentDigest.Should().Be(currentDigest.ToUpperInvariant());

        await node.RollbackToAsync(historicalPublicationId);

        node.ActiveExecution.Release.PublicationId.Should().Be(historicalPublicationId);
        node.ActiveExecution.Release.SnapshotId.Should().Be(historicalSnapshotId);
        node.ActiveExecution.Runtime!.Packages.Should().ContainSingle();
        node.ActiveExecution.Runtime.Packages.Single().Manifest.Version.Should().Be(historicalPackageVersion);
        node.ActiveExecution.Runtime.Packages.Single().ContentDigest.Should().Be(historicalDigest.ToUpperInvariant());
        node.ControlPlane.Downloads.Should().Contain(download =>
            download.PackageVersion == historicalPackageVersion &&
            download.Digest == historicalDigest &&
            download.GatewayId == node.GatewayId);
        node.Gate.IsOpen.Should().BeTrue();
        (await ExecutePluginMiddlewareAsync(node.ActiveExecution)).Should().Be("active");
    }

    [Fact]
    public async Task PublishedSnapshot_ActivatesTheSameVerifiedPackageThroughBothGatewaySubscribers()
    {
        using var publisher = CreatePublisherCertificate();
        var publisherFingerprint = Fingerprint(publisher);
        var packageBytes = await CreateSignedPackageAsync(publisher);
        var contentDigest = Convert.ToHexString(SHA256.HashData(packageBytes)).ToLowerInvariant();
        var publicationId = Guid.NewGuid().ToString();
        var snapshotId = Guid.NewGuid().ToString();
        var ocelotJson = """{"globalConfiguration":{"baseUrl":"http://orders:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";
        var snapshot = CreateSnapshotDocument(ocelotJson, contentDigest, snapshotId);

        await using var node1 = await GatewayNodeHarness.StartAsync(
            "gateway-node-1",
            "11111111-1111-1111-1111-111111111111",
            packageBytes,
            publisherFingerprint,
            snapshot,
            publicationId,
            snapshotId);
        await using var node2 = await GatewayNodeHarness.StartAsync(
            "gateway-node-2",
            "22222222-2222-2222-2222-222222222222",
            packageBytes,
            publisherFingerprint,
            snapshot,
            publicationId,
            snapshotId);

        foreach (var node in new[] { node1, node2 })
        {
            node.ActiveExecution.Release.PublicationId.Should().Be(publicationId);
            node.ActiveExecution.Release.SnapshotId.Should().Be(snapshotId);
            node.ActiveExecution.Release.SnapshotVersion.Should().Be("2");
            node.ActiveExecution.Runtime.Should().NotBeNull();

            var runtime = node.ActiveExecution.Runtime!;
            runtime.Packages.Should().ContainSingle().Which.ContentDigest.Should().Be(contentDigest.ToUpperInvariant());
            runtime.Packages.Single().Manifest.Id.Should().Be(PluginIdValue);
            runtime.Packages.Single().Manifest.Version.Should().Be(PackageVersion);
            runtime.GetLifecycleSnapshot().Should().ContainSingle()
                .Which.Start.Should().Be(RuntimeStartPhase.Started);
            runtime.Extensions.Middleware.Should().ContainSingle();

            node.Gate.IsOpen.Should().BeTrue();
            File.ReadAllText(node.ConfigurationPath).Should().Contain("http://orders:5000");

            var marker = await ExecutePluginMiddlewareAsync(node.ActiveExecution);
            marker.Should().Be("active");
        }

        node1.ActiveExecution.Runtime!.Packages.Single().ContentDigest
            .Should().Be(node2.ActiveExecution.Runtime!.Packages.Single().ContentDigest);
        node1.ActiveExecution.Runtime.Packages.Single().LoadContext
            .Should().NotBeSameAs(node2.ActiveExecution.Runtime.Packages.Single().LoadContext);

        node1.ControlPlane.LastDownload.Should().Be((PluginIdValue, PackageVersion, contentDigest));
        node2.ControlPlane.LastDownload.Should().Be((PluginIdValue, PackageVersion, contentDigest));
        node1.ControlPlane.LastGatewayId.Should().Be("11111111-1111-1111-1111-111111111111");
        node2.ControlPlane.LastGatewayId.Should().Be("22222222-2222-2222-2222-222222222222");
    }

    private static async Task<string> ExecutePluginMiddlewareAsync(ActiveReleaseExecution execution)
    {
        var stage = execution.Chains.For(GatewayPipelineStage.PreErrorResponder)
            ?? throw new InvalidOperationException("The Release has no PreErrorResponder dispatch chain.");
        var chain = stage.GatewayChain;
        var context = new DefaultHttpContext();
        await using var response = new MemoryStream();
        context.Response.Body = response;

        var continuationItem = typeof(PluginDispatchChainFactory)
            .GetField("ContinuationItem", BindingFlags.Static | BindingFlags.NonPublic)!
            .GetValue(null)!;
        context.Items[continuationItem] = (Func<Task>)(() => Task.CompletedTask);

        await chain(context);

        return context.Response.Headers[MiddlewareHeader].ToString();
    }

    private static string CreateSnapshotDocument(
        string ocelotJson,
        string contentDigest,
        string snapshotId,
        string packageVersion = PackageVersion,
        int snapshotVersion = 2)
    {
        var extensionsJson = JsonSerializer.Serialize(new
        {
            kind = "bitwrite.extensions",
            schemaVersion = "1.0",
            plan = new
            {
                contractVersion = 1,
                gatewayDeploymentId = "gateway-deployment-1",
                gatewayPlugins = new[]
                {
                    new
                    {
                        pluginId = PluginIdValue,
                        packageVersion,
                        contentDigest,
                        configuration = (object?)null,
                    },
                },
                serviceRoutePlans = new Dictionary<string, object>(),
            },
        }, JsonOptions());

        var ocelotDigest = Digest(ocelotJson);
        var extensionsDigest = Digest(extensionsJson);
        var manifestJson = JsonSerializer.Serialize(new
        {
            kind = "bitwrite.manifest",
            schemaVersion = "1.0",
            formatVersion = 1,
            planContractVersion = 1,
            gatewayDeploymentId = "gateway-deployment-1",
            artifacts = new[]
            {
                new
                {
                    fileName = "ocelot.json",
                    sha256 = ocelotDigest,
                    byteLength = Encoding.UTF8.GetByteCount(ocelotJson),
                },
                new
                {
                    fileName = "bitwrite.extensions.json",
                    sha256 = extensionsDigest,
                    byteLength = Encoding.UTF8.GetByteCount(extensionsJson),
                },
            },
            plugins = new[]
            {
                new
                {
                    pluginId = PluginIdValue,
                    packageVersion,
                    contentDigest,
                },
            },
        }, JsonOptions());

        return JsonSerializer.Serialize(new
        {
            id = snapshotId,
            version = snapshotVersion,
            hash = Digest(ocelotJson),
            content = ocelotJson,
            artifacts = new
            {
                formatVersion = 1,
                ocelotJson,
                extensionsJson,
                manifestJson,
                aggregateHash = new string('a', 64),
            },
        });
    }

    private static string Digest(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static async Task<byte[]> CreateSignedPackageAsync(
        X509Certificate2 certificate,
        string packageVersion = PackageVersion)
    {
        var assemblyPath = Assembly.GetExecutingAssembly().Location;
        var assemblyName = Path.GetFileName(assemblyPath);
        var depsPath = Path.ChangeExtension(assemblyPath, ".deps.json");
        IRuntimePlugin plugin = packageVersion == "1.0.0-preview.2"
            ? new ReleaseLifecycleSamplePluginV2()
            : new ReleaseLifecycleSamplePlugin();
        var entryType = plugin.GetType().FullName
            ?? throw new InvalidOperationException("The Runtime Plugin entry type has no full name.");
        var manifest = plugin.Manifest;

        var runtime = new
        {
            schemaVersion = "1.0",
            runtimeContractVersion = "1.0",
            targetFramework = "net10.0",
            entryAssembly = $"lib/net10.0/{assemblyName}",
            entryType,
        };

        using var unsigned = new MemoryStream();
        using (var archive = new ZipArchive(unsigned, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(
                archive,
                $"{PackageId}.nuspec",
                $"""
                <?xml version="1.0"?>
                <package>
                  <metadata>
                    <id>{PackageId}</id>
                    <version>{packageVersion}</version>
                    <authors>BitWrite Tests</authors>
                    <description>Gateway subscriber package lifecycle integration test</description>
                  </metadata>
                </package>
                """);
            var manifestJson = JsonSerializer.Serialize(manifest, JsonOptions());
            WriteEntry(archive, "bitwrite/manifest.json", manifestJson);
            WriteEntry(archive, "bitwrite/runtime.json", JsonSerializer.Serialize(runtime, JsonOptions()));

            var depsEntry = archive.CreateEntry($"lib/net10.0/{Path.GetFileNameWithoutExtension(assemblyName)}.deps.json");
            await using (var output = depsEntry.Open())
            await using (var input = File.OpenRead(depsPath))
            {
                await input.CopyToAsync(output);
            }

            foreach (var runtimeAssemblyPath in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
            {
                WriteEntry(
                    archive,
                    $"lib/net10.0/{Path.GetFileName(runtimeAssemblyPath)}",
                    await File.ReadAllBytesAsync(runtimeAssemblyPath));
            }
        }

        unsigned.Position = 0;
        using var signed = new MemoryStream();
        // The NuGet signing request takes ownership of its certificate.
        // Use a private-key clone for each package so signing the historical
        // package does not invalidate the certificate used for the next one.
        var signingCertificateData = certificate.Export(X509ContentType.Pfx);
        using var signingCertificate = X509CertificateLoader.LoadPkcs12(
            signingCertificateData,
            password: null,
            keyStorageFlags: X509KeyStorageFlags.EphemeralKeySet);
        CryptographicOperations.ZeroMemory(signingCertificateData);

        using var request = new AuthorSignPackageRequest(
            signingCertificate,
            NuGet.Common.HashAlgorithmName.SHA256)
        {
            AllowUntrustedRoot = true,
        };
        using var options = new SigningOptions(
            new Lazy<Stream>(() => unsigned),
            new Lazy<Stream>(() => signed),
            overwrite: false,
            new X509SignatureProvider(timestampProvider: null),
            NuGet.Common.NullLogger.Instance);

        await SigningUtility.SignAsync(options, request, CancellationToken.None);
        return signed.ToArray();
    }

    private static JsonSerializerOptions JsonOptions() => new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static void WriteEntry(ZipArchive archive, string path, string content) =>
        WriteEntry(archive, path, Encoding.UTF8.GetBytes(content));

    private static void WriteEntry(ZipArchive archive, string path, byte[] content)
    {
        var entry = archive.CreateEntry(path);
        using var output = entry.Open();
        output.Write(content);
    }

    private static X509Certificate2 CreatePublisherCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            new X500DistinguishedName("CN=BitWrite Subscriber Test Publisher, O=BitWrite Tests"),
            rsa,
            CryptoHashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var usages = new OidCollection { new("1.3.6.1.5.5.7.3.3") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, critical: true));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddDays(30));
    }

    private static string Fingerprint(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.RawData));

    private sealed class GatewayNodeHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _services;
        private readonly RuntimePluginReleaseRuntime _runtime;
        private readonly string _cacheRoot;
        private readonly string _directory;
        private readonly ConfigurationSubscriber _subscriber;
        private readonly Action<string> _selectCurrentPublication;

        private GatewayNodeHarness(
            string nodeName,
            string gatewayId,
            ServiceProvider services,
            RuntimePluginReleaseRuntime runtime,
            ReleaseDispatchCache releases,
            RequestGate gate,
            ControlPlaneClientStub controlPlane,
            string configurationPath,
            string cacheRoot,
            string directory,
            ConfigurationSubscriber subscriber,
            Action<string> selectCurrentPublication)
        {
            NodeName = nodeName;
            GatewayId = gatewayId;
            _services = services;
            _runtime = runtime;
            Releases = releases;
            Gate = gate;
            ControlPlane = controlPlane;
            ConfigurationPath = configurationPath;
            _cacheRoot = cacheRoot;
            _directory = directory;
            _subscriber = subscriber;
            _selectCurrentPublication = selectCurrentPublication;
        }

        public string NodeName { get; }

        public string GatewayId { get; }

        public ReleaseDispatchCache Releases { get; }

        public RequestGate Gate { get; }

        public ControlPlaneClientStub ControlPlane { get; }

        public string ConfigurationPath { get; }

        public ActiveReleaseExecution ActiveExecution =>
            Releases.Current ?? throw new InvalidOperationException($"{GatewayId} did not activate its Release.");

        public async Task RollbackToAsync(string publicationId)
        {
            _selectCurrentPublication(publicationId);
            await _subscriber.HandleAsync(
                JsonSerializer.Serialize(new { Environment = "Production", PublicationId = publicationId }),
                CancellationToken.None);
        }

        public static async Task<GatewayNodeHarness> StartAsync(
            string nodeName,
            string gatewayId,
            byte[] packageBytes,
            string publisherFingerprint,
            string snapshotDocument,
            string publicationId,
            string snapshotId,
            string snapshotVersion = "2",
            string? historicalPublicationId = null,
            string? historicalSnapshotId = null,
            string? historicalSnapshotDocument = null,
            string? historicalSnapshotVersion = null,
            byte[]? historicalPackageBytes = null,
            string? historicalPackageDigest = null)
        {
            var directory = Directory.CreateTempSubdirectory("plugin-release-subscriber-").FullName;
            var cacheRoot = Path.Combine(Path.GetTempPath(), $"plugin-release-subscriber-cache-{Guid.NewGuid():N}");
            var environment = PublishedEnvironment.For("Production", gatewayId);

            var selectedPublicationId = publicationId;
            var database = new Mock<IDatabase>();
            database.Setup(item => item.StringGetAsync(
                    environment.RuntimeCurrentKey(),
                    It.IsAny<CommandFlags>()))
                .Returns(() => Task.FromResult((RedisValue)selectedPublicationId));
            database.Setup(item => item.KeyPersistAsync(
                    environment.RuntimeCurrentKey(),
                    It.IsAny<CommandFlags>()))
                .ReturnsAsync(true);
            database.Setup(item => item.HashGetAllAsync(
                    environment.PublicationKey(publicationId),
                    It.IsAny<CommandFlags>()))
                .ReturnsAsync(
                [
                    new HashEntry("Id", publicationId),
                    new HashEntry("Environment", environment.KeySegment),
                    new HashEntry("SnapshotId", snapshotId),
                    new HashEntry("SnapshotVersion", snapshotVersion),
                ]);
            database.Setup(item => item.StringGetAsync(
                    environment.SnapshotKey(snapshotVersion),
                    It.IsAny<CommandFlags>()))
                .ReturnsAsync((RedisValue)snapshotDocument);

            if (historicalPublicationId is not null &&
                historicalSnapshotId is not null &&
                historicalSnapshotDocument is not null &&
                historicalSnapshotVersion is not null)
            {
                database.Setup(item => item.HashGetAllAsync(
                        environment.PublicationKey(historicalPublicationId),
                        It.IsAny<CommandFlags>()))
                    .ReturnsAsync(
                    [
                        new HashEntry("Id", historicalPublicationId),
                        new HashEntry("Environment", environment.KeySegment),
                        new HashEntry("SnapshotId", historicalSnapshotId),
                        new HashEntry("SnapshotVersion", historicalSnapshotVersion),
                    ]);
                database.Setup(item => item.StringGetAsync(
                        environment.SnapshotKey(historicalSnapshotVersion),
                        It.IsAny<CommandFlags>()))
                    .ReturnsAsync((RedisValue)historicalSnapshotDocument);
            }
            database.Setup(item => item.StringGetAsync(
                    $"ocelot:gateway:registration:{environment.KeySegment}:{nodeName}",
                    It.IsAny<CommandFlags>()))
                .ReturnsAsync((RedisValue)gatewayId);
            database.Setup(item => item.ListRightPushAsync(
                    environment.ActivationResultsKey(),
                    It.IsAny<RedisValue>(),
                    It.IsAny<When>(),
                    It.IsAny<CommandFlags>()))
                .ReturnsAsync(1);

            var multiplexer = new Mock<IConnectionMultiplexer>();
            multiplexer.Setup(item => item.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
                .Returns(database.Object);
            multiplexer.Setup(item => item.GetSubscriber(It.IsAny<object>()))
                .Returns(Mock.Of<ISubscriber>());

            var session = new GatewaySessionCredentials($"session-{gatewayId}", 1001, 1);
            var sessionLease = new GatewaySessionLease();
            sessionLease.Update(session);
            var packageBytesByDigest = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase)
            {
                [Convert.ToHexString(SHA256.HashData(packageBytes)).ToLowerInvariant()] = packageBytes,
            };
            if (historicalPackageBytes is not null && historicalPackageDigest is not null)
            {
                packageBytesByDigest[historicalPackageDigest] = historicalPackageBytes;
            }

            var controlPlane = new ControlPlaneClientStub(packageBytesByDigest, publisherFingerprint);
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(new GatewayIdentity(gatewayId, "Production", "1.0.0", "20.0.0"));
            var serviceProvider = services.BuildServiceProvider();
            var releases = new ReleaseDispatchCache();
            var holder = new ActiveGatewayReleaseHolder(releases);
            var gate = new RequestGate();
            var extensions = new RuntimeExtensionRegistry();
            var writer = new OcelotConfigurationWriter(directory, environment.FileBaseName);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Gateway:NodeName"] = nodeName,
                })
                .Build();

            var subscriber = new ConfigurationSubscriber(
                multiplexer.Object,
                writer,
                environment,
                Mock.Of<ILogger<ConfigurationSubscriber>>(),
                configuration,
                new GatewayReleaseVerifier(),
                holder,
                new RequestGateOptions(gate, TimeSpan.FromSeconds(2)),
                releases,
                extensions,
                new AcknowledgingOcelotActivation(),
                new ActiveGatewayLifecycleGate(),
                serviceProvider,
                sessionLease,
                controlPlane,
                new GatewayPluginPackageLoader(cacheRoot, new GatewayPluginPackageVerifier()));

            await subscriber.HandleAsync(
                JsonSerializer.Serialize(new { Version = "2", PublicationId = publicationId }),
                CancellationToken.None);

            var active = releases.Current;
            if (active?.Runtime is null)
            {
                await serviceProvider.DisposeAsync();
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
                if (Directory.Exists(cacheRoot)) Directory.Delete(cacheRoot, recursive: true);
                throw new InvalidOperationException(
                    $"{gatewayId} failed to activate the signed package through ConfigurationSubscriber.");
            }

            return new GatewayNodeHarness(
                nodeName,
                gatewayId,
                serviceProvider,
                active.Runtime,
                releases,
                gate,
                controlPlane,
                writer.ConfigPath,
                cacheRoot,
                directory,
                subscriber,
                publicationId => selectedPublicationId = publicationId);
        }

        public async ValueTask DisposeAsync()
        {
            await _runtime.DisposeAsync();
            await _services.DisposeAsync();

            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }

            if (Directory.Exists(_cacheRoot))
            {
                Directory.Delete(_cacheRoot, recursive: true);
            }
        }
    }

    private sealed class ControlPlaneClientStub(
        IReadOnlyDictionary<string, byte[]> packageBytesByDigest,
        string publisherFingerprint)
        : IControlPlaneClient
    {
        public (string PluginId, string PackageVersion, string Digest)? LastDownload { get; private set; }

        public string? LastGatewayId { get; private set; }

        public List<(string GatewayId, string PluginId, string PackageVersion, string Digest)> Downloads { get; } = [];

        public Task<string> RegisterAsync(
            string nodeName,
            string? description,
            string gatewayId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<string?> FindGatewayByNameAsync(
            string nodeName,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<GatewaySessionCredentials> AcquireSessionAsync(
            string gatewayId,
            long registrationGeneration,
            string nonce,
            string sessionId,
            string bootstrapSecret,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<byte[]> DownloadPluginPackageAsync(
            string gatewayId,
            string pluginId,
            string packageVersion,
            string contentDigest,
            GatewaySessionCredentials session,
            CancellationToken cancellationToken)
        {
            LastGatewayId = gatewayId;
            LastDownload = (pluginId, packageVersion, contentDigest);
            Downloads.Add((gatewayId, pluginId, packageVersion, contentDigest));
            if (!packageBytesByDigest.TryGetValue(contentDigest, out var packageBytes))
            {
                throw new InvalidOperationException($"No test package is registered for digest '{contentDigest}'.");
            }

            return Task.FromResult(packageBytes);
        }

        public Task<IReadOnlyList<string>> GetTrustedPublisherFingerprintsAsync(
            string gatewayId,
            GatewaySessionCredentials session,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([publisherFingerprint]);

        public Task ReportSessionStatusAsync(
            string gatewayId,
            string status,
            GatewaySessionCredentials session,
            GatewayInventoryWire? inventory,
            CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }

    private sealed class AcknowledgingOcelotActivation : IOcelotConfigurationActivation
    {
        public Task<IReadOnlyList<string>> ValidateConfigurationAsync(
            global::Ocelot.Configuration.File.FileConfiguration candidate,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<bool> WaitForActiveConfigurationAsync(
            global::Ocelot.Configuration.File.FileConfiguration expected,
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(true);
    }

    private sealed class ActiveGatewayLifecycleGate : IGatewayLifecycleGate
    {
        public Task<GatewayLifecycleState> CheckAsync(CancellationToken cancellationToken) =>
            Task.FromResult(GatewayLifecycleState.Active);
    }


}

/// <summary>
/// A second immutable Runtime Plugin version used by the rollback integration test.
/// The assembly Manifest version matches the package and Snapshot lock exactly.
/// </summary>
public sealed class ReleaseLifecycleSamplePluginV2 : IRuntimePlugin, IRuntimeLifecycle
{
    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = "com.bitwrite.release-lifecycle-sample",
        Name = "BitWrite Release Lifecycle Sample",
        Description = "A minimal Gateway Plugin used to verify package activation through the existing Release lifecycle.",
        Version = "1.0.0-preview.2",
        Publisher = "BitWrite",
        PackageId = "BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample",
        Group = PluginGroup.Gateway,
        Provides = ["bitwrite.release-lifecycle.sample"],
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
    };

    public ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimePluginRegistrationContext context,
        CancellationToken cancellationToken)
    {
        context.Extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreErrorResponder,
            typeof(ReleaseLifecycleSampleMiddleware)));
        return ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }

    public ValueTask<RuntimeOperationResult> StartAsync(
        RuntimeLifecycleContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(RuntimeOperationResult.NoOp);

    public ValueTask<RuntimeOperationResult> StopAsync(
        RuntimeLifecycleContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(RuntimeOperationResult.NoOp);
}
