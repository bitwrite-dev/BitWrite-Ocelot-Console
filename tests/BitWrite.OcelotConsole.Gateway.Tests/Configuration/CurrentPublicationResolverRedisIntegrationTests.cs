using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ocelot.gateway.node1.Activation;
using ocelot.gateway.node1.Configuration;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Tests.Configuration;

/// <summary>
/// Exercises the legacy CurrentVersion migration against Redis itself, including
/// the compare-and-set boundary and removal of the old TTL.
/// </summary>
public sealed class CurrentPublicationResolverRedisIntegrationTests
{
    [Fact]
    public async Task StartupMigratesVersionOnlyCurrentVersionToItsExactPublication()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        using var redis = await ConnectionMultiplexer.ConnectAsync(options);
        var database = redis.GetDatabase();

        var environmentName = $"pe0508-{Guid.NewGuid():N}";
        var environment = PublishedEnvironment.For(environmentName);
        var snapshotId = Guid.NewGuid().ToString();
        var publicationId = Guid.NewGuid().ToString();
        var currentKey = environment.RuntimeCurrentKey();
        var snapshotKey = environment.SnapshotKey("7");
        var publicationKey = environment.PublicationKey(publicationId);
        var uniquenessKey = $"ocelot:index:publication-snapshot:{environment.KeySegment}:{snapshotId}";
        var resultKey = environment.ActivationResultsKey();
        var directory = Directory.CreateTempSubdirectory("pe0508-migration-").FullName;

        try
        {
            const string ocelotJson = """{"globalConfiguration":{"baseUrl":"http://v2:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";
            const string extensionsJson = """{"kind":"bitwrite.extensions","plan":{"contractVersion":1,"gatewayDeploymentId":"gw","gatewayPlugins":[],"serviceRoutePlans":{}}}""";
            var manifestJson = Manifest(ocelotJson, extensionsJson);

            var snapshotDocument = JsonSerializer.Serialize(new
            {
                id = snapshotId,
                version = 7,
                hash = Digest(ocelotJson),
                content = ocelotJson,
                status = "Ready",
                createdBy = "integration-test",
                createdAt = DateTimeOffset.UnixEpoch,
                artifacts = new
                {
                    formatVersion = 1,
                    ocelotJson,
                    extensionsJson,
                    manifestJson,
                    aggregateHash = new string('a', 64),
                },
            });

            await database.StringSetAsync(currentKey, "7", TimeSpan.FromMinutes(5));
            await database.StringSetAsync(snapshotKey, snapshotDocument);
            await database.StringSetAsync(uniquenessKey, publicationId);
            await database.HashSetAsync(publicationKey,
            [
                new HashEntry("Id", publicationId),
                new HashEntry("Environment", environment.KeySegment),
                new HashEntry("SnapshotId", snapshotId),
                new HashEntry("SnapshotVersion", "7"),
                new HashEntry("Status", "Published"),
            ]);

            var cache = new ReleaseDispatchCache();
            var subscriber = new ConfigurationSubscriber(
                redis,
                new OcelotConfigurationWriter(directory, environment.FileBaseName),
                environment,
                NullLogger<ConfigurationSubscriber>.Instance,
                new ConfigurationBuilder()
                    .AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["Gateway:NodeName"] = "migration-test-node",
                    })
                    .Build(),
                new GatewayReleaseVerifier(),
                new ActiveGatewayReleaseHolder(cache),
                new RequestGateOptions(new RequestGate(), RequestGate.DefaultDrainTimeout),
                cache,
                new RuntimeExtensionRegistry(),
                new CallbackActivation(),
                new BitWrite.OcelotConsole.Gateway.Tests.AlwaysActiveLifecycleGate(),
                new ServiceCollection().BuildServiceProvider());

            await subscriber.LoadCurrentAsync(CancellationToken.None);

            (await database.StringGetAsync(currentKey)).ToString().Should().Be(publicationId);
            (await database.KeyTimeToLiveAsync(currentKey)).Should().BeNull();
            cache.Current.Should().NotBeNull();
            cache.Current!.Release.SnapshotVersion.Should().Be("7");
            File.ReadAllText(Path.Combine(directory, environment.ConfigurationFile))
                .Should().Contain("http://v2:5000");
        }
        finally
        {
            await database.KeyDeleteAsync(
            [
                currentKey,
                snapshotKey,
                publicationKey,
                uniquenessKey,
                resultKey,
            ]);
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string Digest(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    private static string Manifest(string ocelotJson, string extensionsJson)
    {
        var ocelotDigest = Digest(ocelotJson);
        var extensionsDigest = Digest(extensionsJson);
        return $$"""
            {"kind":"bitwrite.manifest","schemaVersion":"1.0","formatVersion":1,"planContractVersion":1,
             "gatewayDeploymentId":"gw","sourceRevision":"1",
             "artifacts":[
               {"fileName":"ocelot.json","sha256":"{{ocelotDigest}}","byteLength":{{Encoding.UTF8.GetByteCount(ocelotJson)}}},
               {"fileName":"bitwrite.extensions.json","sha256":"{{extensionsDigest}}","byteLength":{{Encoding.UTF8.GetByteCount(extensionsJson)}}}],
             "plugins":[]}
            """;
    }

    private sealed class CallbackActivation : IOcelotConfigurationActivation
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
}
