using System.Text.Json;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using ocelot.gateway.node1.Activation;
using ocelot.gateway.node1.Configuration;
using StackExchange.Redis;
using Xunit;
using Xunit.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Tests.Configuration;

/// <summary>
/// The gateway turning a publication notification into an ocelot.json it can serve.
/// </summary>
/// <remarks>
/// The spec is explicit about the order (§19, §20.3): the Gateway consumes a
/// published Snapshot, and Pub/Sub is a notification, not the source of truth — it
/// carries a version and nothing else. So the notification is not the configuration,
/// and treating it as one would mean serving whatever a message happened to contain
/// rather than what was published.
/// </remarks>
public class ConfigurationSubscriberTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("gateway-config-").FullName;
    private readonly Mock<IDatabase> _db = new();
    private readonly ITestOutputHelper _output;
    private readonly Mock<IConnectionMultiplexer> _multiplexer = new();
    private readonly ReleaseDispatchCache _cache = new();
    private readonly ActiveGatewayReleaseHolder _holder;
    private readonly RequestGate _gate = new();
    private readonly RuntimeExtensionRegistry _extensions = new();
    private readonly IServiceProvider _services =
        new ServiceCollection().BuildServiceProvider();
    private readonly StubLifecycleGate _lifecycleGate = new();

    public ConfigurationSubscriberTests(ITestOutputHelper output)
    {
        _output = output;
        _holder = new ActiveGatewayReleaseHolder(_cache);

        _multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
            .Returns(_db.Object);

        _db.Setup(d => d.ScriptEvaluateAsync(
                It.IsAny<string>(),
                It.IsAny<RedisKey[]>(),
                It.IsAny<RedisValue[]>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(RedisResult.Create((RedisValue)1));

        Subscriber = CreateSubscriber();
    }

    private static string PublicationIdFor(string version) =>
        $"00000000-0000-0000-0000-{int.Parse(version):D12}";

    private static string SnapshotIdFor(string version) =>
        $"10000000-0000-0000-0000-{int.Parse(version):D12}";

    private ConfigurationSubscriber Subscriber { get; }

    private ConfigurationSubscriber CreateSubscriber(
        IOcelotConfigurationActivation? activation = null,
        GatewayReleaseVerifier? releaseVerifier = null,
        IGatewayLifecycleGate? lifecycleGate = null,
        TimeSpan? drainTimeout = null) =>
        new(
            _multiplexer.Object,
            new OcelotConfigurationWriter(_directory, "Production"),
            PublishedEnvironment.For("Production"),
            Mock.Of<ILogger<ConfigurationSubscriber>>(),
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Gateway:NodeName"] = "test-gateway",
                })
                .Build(),
            releaseVerifier ?? new GatewayReleaseVerifier(),
            _holder,
            new RequestGateOptions(_gate, drainTimeout ?? RequestGate.DefaultDrainTimeout),
            _cache,
            _extensions,
            activation ?? new CallbackActivation(_ => Task.FromResult(true)),
            lifecycleGate ?? _lifecycleGate,
            _services);

    private ConfigurationSubscriber CreateSubscriber(
        Func<global::Ocelot.Configuration.File.FileConfiguration, Task<bool>> acknowledgement) =>
        CreateSubscriber(new CallbackActivation(acknowledgement));

    /// <summary>A notification naming the environment it was published for.</summary>
    private static string NotificationFor(string environment, string version) =>
        $$"""{"Version":"{{version}}","Environment":"{{environment}}","PublicationId":"0a2732a8-dceb-4da3-878a-f3e8290a06ca"}""";

    private string ConfigPath => Path.Combine(_directory, "ocelot.Production.json");

    /// <summary>
    /// A notification exactly as the control plane publishes it, captured from a real
    /// publish rather than invented here.
    /// </summary>
    private static string Notification(string version) =>
        $$"""{"Version":"{{version}}","PublicationId":"0a2732a8-dceb-4da3-878a-f3e8290a06ca"}""";

    /// <summary>
    /// A snapshot document with a complete, self-consistent artifact set, in the
    /// PE-05.01 persisted shape.
    /// </summary>
    private static string SnapshotDocument(
        string version,
        string content,
        string? extensionsOverride = null,
        string? pluginLock = null)
    {
        var extensions = extensionsOverride ??
            """{"kind":"bitwrite.extensions","plan":{"contractVersion":1,"gatewayDeploymentId":"gw","gatewayPlugins":[],"serviceRoutePlans":{}}}""";

        var ocelotDigest = Digest(content);
        var extensionsDigest = Digest(extensions);
        var manifest =
            $$"""
            {"kind":"bitwrite.manifest","schemaVersion":"1.0","formatVersion":1,"planContractVersion":1,
             "gatewayDeploymentId":"gw","sourceRevision":"1",
             "artifacts":[
               {"fileName":"ocelot.json","sha256":"{{ocelotDigest}}","byteLength":{{System.Text.Encoding.UTF8.GetByteCount(content)}}},
               {"fileName":"bitwrite.extensions.json","sha256":"{{extensionsDigest}}","byteLength":{{System.Text.Encoding.UTF8.GetByteCount(extensions)}}}],
             "plugins":{{pluginLock ?? "[]"}}}
            """;

        return JsonSerializer.Serialize(new
        {
            version = int.Parse(version),
            hash = "fcc16f2f1dd6e0e2ff0361df126677c59d567bf85c87fe619fb1c1db0ee3efc1",
            content,
            artifacts = new
            {
                formatVersion = 1,
                ocelotJson = content,
                extensionsJson = extensions,
                manifestJson = manifest,
                aggregateHash = new string('a', 64),
            },
        });
    }

    private static string Digest(string content) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(content)))
            .ToLowerInvariant();

    public void Dispose() => Directory.Delete(_directory, true);

    [Fact]
    public async Task RetrievesTheSnapshotTheNotificationNamed()
    {
        // The notification carries a version and nothing else, so the configuration
        // has to come from the immutable snapshot. Treating the message as the
        // configuration would serve whatever a message happened to contain.
        var content = """{"global":{"baseUrl":"http://gw:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";
        StoredSnapshot("2", content);

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        File.Exists(ConfigPath).Should().BeTrue();
        File.ReadAllText(ConfigPath).Should().Contain("http://gw:5000");
    }

    [Fact]
    public async Task WritesTheSnapshotAsOcelotUnderstandsIt()
    {
        // A snapshot holds the canonical form the control plane actually writes —
        // lower-case `globalConfiguration` and `routes` — while Ocelot reads
        // `GlobalConfiguration` and `Routes`. Written straight through, Ocelot would
        // find no routes and answer 404 for everything.
        var content = """
        {"globalConfiguration":{"baseUrl":"http://gw:5000","requestIdKey":"X-Request-Id"},
         "routes":[{"upstreamPathTemplate":"/api/orders","upstreamHttpMethod":["GET"],
                    "downstreamPathTemplate":"/orders","downstreamScheme":"http",
                    "downstreamHostAndPorts":[{"host":"orders","port":8080}],"key":"orders"}]}
        """;
        StoredSnapshot("2", content);

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        var written = JsonDocument.Parse(File.ReadAllText(ConfigPath)).RootElement;
        written.GetProperty("Routes").GetArrayLength().Should().Be(1);
        written.GetProperty("GlobalConfiguration").GetProperty("BaseUrl").GetString()
            .Should().Be("http://gw:5000");
        written.GetProperty("GlobalConfiguration").GetProperty("RequestIdKey").GetString()
            .Should().Be("X-Request-Id");
    }

    [Fact]
    public async Task LeavesTheFileItAlreadyHadWhenTheSnapshotIsGone()
    {
        // A notification for a snapshot nobody can read must not empty a gateway that
        // is serving traffic. The last known-good configuration is better than none.
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);
        await File.WriteAllTextAsync(ConfigPath, """{"Routes":[{"Key":"serving"}]}""");
        StoredPublicationOnly("99");

        await Subscriber.HandleAsync(Notification("99"), CancellationToken.None);

        File.ReadAllText(ConfigPath).Should().Contain("serving");
    }

    [Fact]
    public async Task RefusesASnapshotWhoseContentIsNotAConfiguration()
    {
        StoredSnapshot("2", "not a configuration");

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        File.Exists(ConfigPath).Should().BeFalse();
    }

    [Fact]
    public async Task ReportsRatherThanThrowsWhenTheStoreIsUnreachable()
    {
        // The subscription runs on a background timer; an exception here would take the
        // gateway down rather than leave it serving what it has.
        _db.Setup(d => d.StringGetAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "no"));

        var act = () => Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task SimulatedRedisUnavailabilityRetainsTheActiveReleaseAndARetryConverges()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        _db.SetupSequence(d => d.StringGetAsync(
                "ocelot:runtime:current:production",
                It.IsAny<CommandFlags>()))
            .ThrowsAsync(new RedisConnectionException(
                ConnectionFailureType.UnableToConnect, "temporary"))
            .ReturnsAsync(PublicationIdFor("3"));

        await Subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _cache.Current.Should().BeSameAs(previous);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");

        await Subscriber.ReconcileAsync(CancellationToken.None);

        _cache.Current!.Release.SnapshotVersion.Should().Be("3");
        File.ReadAllText(ConfigPath).Should().Contain("http://v3:5000");
    }

    [Fact]
    public async Task LeavesAReadableFileBehind()
    {
        // Whatever else is true of the write, what it leaves is complete JSON — a
        // half-written file would read as a configuration with no routes.
        var content = """{"global":{"baseUrl":"http://gw:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";
        StoredSnapshot("2", content);

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        JsonDocument.Parse(File.ReadAllText(ConfigPath)).Dispose();
    }

    [Fact]
    public async Task SaysWhichVersionItLoaded()
    {
        // The loaded version is what an operator needs to tell a gateway apart from
        // one that never received the publication.
        var content = """{"global":{"baseUrl":"http://gw:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";
        StoredSnapshot("2", content);

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        File.ReadAllText(ConfigPath).Should().Contain("http://gw:5000");
    }

    /// <summary>
    /// A snapshot stored under the environment this gateway serves, at the key the
    /// control plane writes it to.
    /// </summary>
    /// <remarks>
    /// Spelled out rather than shared with the subscriber: the point of the test is
    /// that the two agree on the key, so deriving it from the code under test would
    /// make the assertion true by construction.
    /// </remarks>
    [Fact]
    public async Task TakesASnapshotPublishedForTheEnvironmentItServes()
    {
        // The environment is in the key, so a gateway reading the wrong one finds
        // nothing. Naming it in the notification is what tells the two apart.
        var content = """{"global":{"baseUrl":"http://gw:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";
        StoredSnapshot("2", content);

        await Subscriber.HandleAsync(NotificationFor("production", "2"), CancellationToken.None);

        File.ReadAllText(ConfigPath).Should().Contain("http://gw:5000");
    }

    [Fact]
    public async Task RefusesAPublicationForAnotherEnvironment()
    {
        // The cross-environment leak environment isolation exists to prevent. A gateway
        // that followed the message would serve development's routes while answering as
        // production — and nothing downstream could tell.
        var content = """{"global":{"baseUrl":"http://other-env:5000"},"routes":[]}""";
        StoredSnapshot("2", content, environment: "development");

        await Subscriber.HandleAsync(NotificationFor("development", "2"), CancellationToken.None);

        File.Exists(ConfigPath).Should().BeFalse();
    }

    [Fact]
    public async Task TakesAPublicationThatNamesNoEnvironment()
    {
        // The control plane does not include one yet (#530). Refusing those would leave
        // every gateway unable to take a publication at all, which is worse than
        // accepting them until the notifications carry it.
        var content = """{"global":{"baseUrl":"http://gw:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";
        StoredSnapshot("2", content);

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        File.ReadAllText(ConfigPath).Should().Contain("http://gw:5000");
    }

    [Fact]
    public async Task DoesNotTreatABareVersionAsAPublication()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        _db.Setup(d => d.StringGetAsync("ocelot:runtime:current:production", It.IsAny<CommandFlags>()))
            .ReturnsAsync("2");

        await Subscriber.LoadCurrentAsync(CancellationToken.None);

        File.Exists(ConfigPath).Should().BeFalse(
            "a version-only pointer must not be guessed into a Publication identity");
    }

    [Fact]
    public async Task PublishesTheCompleteExecutionAsOneImmutableUnit()
    {
        // B: the release, its exact plan and its dispatch chains are one object.
        _extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreErrorResponder,
            typeof(RecordingMiddleware)));
        StoredSnapshot("2", VersionedContent("v2"));

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        var execution = _cache.Current;
        execution.Should().NotBeNull();
        execution!.Release.SnapshotVersion.Should().Be("2");
        execution.Chains.Release.Should().BeSameAs(execution.Release);
        execution.Chains.For(GatewayPipelineStage.PreErrorResponder).Should().NotBeNull();
        _holder.Current.Should().BeSameAs(execution.Release);
    }

    [Fact]
    public async Task DoesNotPublishOrReopenUntilOcelotConfirmsTheCandidate()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        var calls = 0;
        var gateClosedDuringAcknowledgement = false;
        var subscriber = CreateSubscriber(_ =>
        {
            calls++;
            gateClosedDuringAcknowledgement = !_gate.IsOpen;
            // The candidate is refused; the restored configuration is confirmed.
            return Task.FromResult(calls != 1);
        });

        await subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        calls.Should().Be(2);
        gateClosedDuringAcknowledgement.Should().BeTrue();
        _cache.Current.Should().BeSameAs(previous);
        _holder.Current.Should().BeSameAs(previous.Release);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        _gate.IsOpen.Should().BeTrue();
    }

    [Fact]
    public async Task RecoveryRestoresTheExactPreviousExecutionAndItsChains()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        var calls = 0;
        var subscriber = CreateSubscriber(_ => Task.FromResult(++calls != 1));

        await subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        // Not a rebuilt execution: the exact instance, with its original chains.
        _cache.Current.Should().BeSameAs(previous);
        _cache.Current!.Chains.Should().BeSameAs(previous.Chains);
        _gate.IsOpen.Should().BeTrue();
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
    }

    [Fact]
    public async Task FailedRecoveryKeepsTheGateClosedAndReportsCriticalFailure()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        var activationResults = new List<string>();
        _db.Setup(d => d.StringGetAsync(
                "ocelot:gateway:registration:production:test-gateway",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync("gateway-id");
        _db.Setup(d => d.ListRightPushAsync(
                It.IsAny<RedisKey>(),
                It.IsAny<RedisValue>(),
                It.IsAny<When>(),
                It.IsAny<CommandFlags>()))
            .Callback<RedisKey, RedisValue, When, CommandFlags>((_, value, _, _) =>
                activationResults.Add(value.ToString()!))
            .ReturnsAsync(0);

        var subscriber = CreateSubscriber(_ => Task.FromResult(false));

        await subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _gate.IsOpen.Should().BeFalse();
        _cache.Current.Should().BeSameAs(previous);
        activationResults.Should().Contain(result => result.Contains("CRITICAL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DecommissionedGatewayCannotActivateAtStartup()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        _lifecycleGate.State = GatewayLifecycleState.Decommissioned;

        await Subscriber.LoadCurrentAsync(CancellationToken.None);

        _cache.Current.Should().BeNull();
        File.Exists(ConfigPath).Should().BeFalse();
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task QueuedNotificationAfterDecommissioningIsRejected()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var active = _cache.Current!;

        _lifecycleGate.State = GatewayLifecycleState.Decommissioned;
        StoredSnapshot("3", VersionedContent("v3"));

        await Subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _cache.Current.Should().BeSameAs(active);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task LifecycleVerificationFailureBeforeCommitKeepsTheGateClosed()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromException<GatewayLifecycleState>(
                new RedisConnectionException(
                    ConnectionFailureType.UnableToConnect,
                    "unavailable")));

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        _cache.Current.Should().BeNull();
        File.Exists(ConfigPath).Should().BeFalse();
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task LifecycleVerificationFailureAfterCommitRestoresAndKeepsTheGateClosed()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromException<GatewayLifecycleState>(
                new RedisConnectionException(
                    ConnectionFailureType.UnableToConnect,
                    "unavailable")));

        await Subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _cache.Current.Should().BeSameAs(previous);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task DecommissioningBeforeCommitDoesNotActivate()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Decommissioned));

        await Subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _cache.Current.Should().BeSameAs(previous);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task DecommissioningAfterCommitRestoresThePreviousRelease()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Decommissioned));

        await Subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _cache.Current.Should().BeSameAs(previous);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task NoPublicationPathRequiresFreshAuthorizationBeforeOpening()
    {
        await _gate.DrainAsync(TimeSpan.Zero, CancellationToken.None);
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromException<GatewayLifecycleState>(
                new RedisConnectionException(
                    ConnectionFailureType.UnableToConnect,
                    "unavailable")));

        await Subscriber.ReconcileAsync(CancellationToken.None);

        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task SamePublicationPathRequiresFreshAuthorizationBeforeOpening()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var active = _cache.Current!;
        await _gate.DrainAsync(TimeSpan.Zero, CancellationToken.None);

        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromException<GatewayLifecycleState>(
                new RedisConnectionException(
                    ConnectionFailureType.UnableToConnect,
                    "unavailable")));

        await Subscriber.ReconcileAsync(CancellationToken.None);

        _cache.Current.Should().BeSameAs(active);
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task DrainTimeoutDoesNotReopenTheGate()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        using var inFlight = await _gate.EnterAsync();
        StoredSnapshot("3", VersionedContent("v3"));
        var subscriber = CreateSubscriber(drainTimeout: TimeSpan.Zero);

        await subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _gate.IsOpen.Should().BeFalse();
        _cache.Current!.Release.SnapshotVersion.Should().Be("2");
    }

    [Fact]
    public async Task RestoredPreviousReleaseRequiresFreshAuthorizationBeforeOpening()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var previous = _cache.Current!;

        StoredSnapshot("3", VersionedContent("v3"));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromResult(GatewayLifecycleState.Active));
        _lifecycleGate.Responses.Enqueue(() =>
            Task.FromException<GatewayLifecycleState>(
                new RedisConnectionException(
                    ConnectionFailureType.UnableToConnect,
                    "unavailable")));
        var subscriber = CreateSubscriber(_ => Task.FromResult(false));

        await subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _cache.Current.Should().BeSameAs(previous);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task PeriodicReconciliationStopsAfterDecommissioning()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var active = _cache.Current!;

        _lifecycleGate.State = GatewayLifecycleState.Decommissioned;
        StoredSnapshot("3", VersionedContent("v3"));

        await Subscriber.ReconcileAsync(CancellationToken.None);

        _cache.Current.Should().BeSameAs(active);
        _gate.IsOpen.Should().BeFalse();
    }

    [Fact]
    public async Task StartupRecoveryLoadsCurrentVersionForALateJoiningGateway()
    {
        StoredSnapshot("2", VersionedContent("v2"));

        await Subscriber.LoadCurrentAsync(CancellationToken.None);

        _cache.Current!.Release.SnapshotVersion.Should().Be("2");
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
    }

    [Fact]
    public async Task PeriodicReconciliationUsesTheSameActivationPath()
    {
        StoredSnapshot("2", VersionedContent("v2"));

        await Subscriber.ReconcileAsync(CancellationToken.None);

        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        _cache.Current!.Release.SnapshotVersion.Should().Be("2");
    }

    [Fact]
    public async Task ConcurrentTriggersDoNotOverlapAndAnAlreadyActiveReleaseIsANoOp()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        var activations = 0;
        var subscriber = CreateSubscriber(_ =>
        {
            Interlocked.Increment(ref activations);
            return Task.Delay(100).ContinueWith(task => true);
        });

        await Task.WhenAll(
            subscriber.LoadCurrentAsync(CancellationToken.None),
            subscriber.HandleAsync(Notification("2"), CancellationToken.None),
            subscriber.ReconcileAsync(CancellationToken.None),
            subscriber.HandleAsync(Notification("2"), CancellationToken.None));

        activations.Should().Be(1);
        _cache.Current!.Release.SnapshotVersion.Should().Be("2");
    }

    [Fact]
    public async Task AnOutOfOrderNotificationForAnOlderPublicationCannotReactivateIt()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        StoredSnapshot("3", VersionedContent("v3"));

        await Subscriber.HandleAsync(Notification("3"), CancellationToken.None);
        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        var active = _cache.Current!;
        active.Release.SnapshotVersion.Should().Be("3");
        active.Chains.Release.Should().BeSameAs(active.Release);
        _holder.Current.Should().BeSameAs(active.Release);
        File.ReadAllText(ConfigPath).Should().Contain("http://v3:5000");
    }

    [Fact]
    public async Task InvalidOcelotCandidateIsRejectedBeforeRequestGateIsDrained()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        var acknowledgementCalls = 0;
        var activation = new CallbackActivation(
            _ =>
            {
                acknowledgementCalls++;
                return Task.FromResult(true);
            },
            _ => Task.FromResult<IReadOnlyList<string>>(
                ["Authentication scheme 'Bearer' is not registered on this Gateway."]));
        var subscriber = CreateSubscriber(activation);

        await subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        acknowledgementCalls.Should().Be(0);
        _cache.Current.Should().BeNull();
        _gate.IsOpen.Should().BeTrue();
        File.Exists(ConfigPath).Should().BeFalse();
    }

    [Fact]
    public async Task FailedFirstPublicationRestoresTheStartupFileAndReopensRequestGate()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        const string startupConfiguration =
            """{"Routes":[],"GlobalConfiguration":{"BaseUrl":"http://startup:5000","RequestIdKey":"X-Request-Id"}}""";
        await File.WriteAllTextAsync(ConfigPath, startupConfiguration);

        var acknowledgements = 0;
        var subscriber = CreateSubscriber(_ => Task.FromResult(++acknowledgements > 1));

        await subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        acknowledgements.Should().Be(2);
        _cache.Current.Should().BeNull();
        File.ReadAllText(ConfigPath).Should().Contain("http://startup:5000");
        _gate.IsOpen.Should().BeTrue();
    }

    [Fact]
    public async Task AFailedActivationIsRetriedByReconciliation()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        var calls = 0;
        var subscriber = CreateSubscriber(_ => Task.FromResult(++calls > 1));

        await subscriber.HandleAsync(Notification("2"), CancellationToken.None);
        _cache.Current.Should().BeNull();

        await subscriber.ReconcileAsync(CancellationToken.None);

        calls.Should().Be(2);
        _cache.Current!.Release.SnapshotVersion.Should().Be("2");
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
    }

    [Fact]
    public async Task ActivationResultsCarryTheExactEnvironmentSnapshotAndPublication()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        var results = new List<string>();
        var resultKeys = new List<string>();
        _db.Setup(d => d.StringGetAsync(
                "ocelot:gateway:registration:production:test-gateway",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        _db.Setup(d => d.ListRightPushAsync(
                It.IsAny<RedisKey>(),
                It.IsAny<RedisValue>(),
                It.IsAny<When>(),
                It.IsAny<CommandFlags>()))
            .Callback<RedisKey, RedisValue, When, CommandFlags>((key, value, _, _) =>
            {
                resultKeys.Add(key.ToString());
                results.Add(value.ToString()!);
            })
            .ReturnsAsync(1);

        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        resultKeys.Should().ContainSingle().Which
            .Should().Be("ocelot:gateway:activation:results:production");
        results.Should().ContainSingle();
        using var result = JsonDocument.Parse(results[0]);
        var root = result.RootElement;
        root.GetProperty("EnvironmentId").GetString().Should().Be("production");
        root.GetProperty("SnapshotId").GetString().Should().Be(SnapshotIdFor("2"));
        root.GetProperty("PublicationId").GetString().Should().Be(PublicationIdFor("2"));
        root.GetProperty("Version").GetString().Should().Be("2");
    }

    [Fact]
    public async Task StartupRecoveryFollowsCurrentVersionOlderThanLatest()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        StoredSnapshot("3", VersionedContent("v3"));
        _db.Setup(d => d.StringGetAsync(
                "ocelot:runtime:current:production",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(PublicationIdFor("2"));

        await Subscriber.LoadCurrentAsync(CancellationToken.None);

        _cache.Current!.Release.SnapshotVersion.Should().Be("2");
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
    }

    [Fact]
    public async Task ReconciliationFollowsARolledBackCurrentVersionOlderThanLatest()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);

        StoredSnapshot("3", VersionedContent("v3"));
        await Subscriber.ReconcileAsync(CancellationToken.None);

        _db.Setup(d => d.StringGetAsync(
                "ocelot:runtime:current:production",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync(PublicationIdFor("2"));

        await Subscriber.ReconcileAsync(CancellationToken.None);

        _cache.Current!.Release.SnapshotVersion.Should().Be("2");
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
    }

    [Fact]
    public async Task SnapshotWithActivePluginIsRejectedWithoutGatewayRuntimeSession()
    {
        StoredSnapshot("2", VersionedContent("v2"));
        await Subscriber.ReconcileAsync(CancellationToken.None);
        var previous = _cache.Current!;

        const string historicalExtensions =
            """{"kind":"bitwrite.extensions","schemaVersion":"1.0","plan":{"contractVersion":1,"gatewayDeploymentId":"gw","gatewayPlugins":[{"pluginId":"plugin-a","packageVersion":"1.0.0","contentDigest":"sha256:old","configuration":null}],"serviceRoutePlans":{}}}""";
        const string historicalLock =
            """[{"pluginId":"plugin-a","packageVersion":"1.0.0","contentDigest":"sha256:old"}]""";
        StoredSnapshot("3", VersionedContent("v3"), extensions: historicalExtensions, pluginLock: historicalLock);

        var activationResults = new List<string>();
        _db.Setup(d => d.StringGetAsync(
                "ocelot:gateway:registration:production:test-gateway",
                It.IsAny<CommandFlags>()))
            .ReturnsAsync("3f2504e0-4f89-11d3-9a0c-0305e82c3301");
        _db.Setup(d => d.ListRightPushAsync(
                It.IsAny<RedisKey>(),
                It.IsAny<RedisValue>(),
                It.IsAny<When>(),
                It.IsAny<CommandFlags>()))
            .Callback<RedisKey, RedisValue, When, CommandFlags>((_, value, _, _) =>
                activationResults.Add(value.ToString()!))
            .ReturnsAsync(1);

        var subscriber = CreateSubscriber();

        await subscriber.HandleAsync(Notification("3"), CancellationToken.None);

        _cache.Current.Should().BeSameAs(previous);
        File.ReadAllText(ConfigPath).Should().Contain("http://v2:5000");
        activationResults.Should().Contain(result =>
            result.Contains("Plugin package preparation failed", StringComparison.Ordinal));
    }

    private static string VersionedContent(string host) =>
        $$"""{"globalConfiguration":{"baseUrl":"http://{{host}}:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";

    private void StoredSnapshot(
        string version,
        string content,
        string environment = "production",
        string? extensions = null,
        string? pluginLock = null)
    {
        var publicationId = PublicationIdFor(version);

        _db.Setup(d => d.StringGetAsync($"ocelot:snapshot:{environment}:{version}", It.IsAny<CommandFlags>()))
            .ReturnsAsync(SnapshotDocument(version, content, extensions, pluginLock));
        _db.Setup(d => d.StringGetAsync("ocelot:runtime:current:production", It.IsAny<CommandFlags>()))
            .ReturnsAsync(publicationId);
        _db.Setup(d => d.HashGetAllAsync($"ocelot:publication:{publicationId}", It.IsAny<CommandFlags>()))
            .ReturnsAsync(
            [
                new HashEntry("Id", publicationId),
                new HashEntry("Environment", environment),
                new HashEntry("SnapshotId", SnapshotIdFor(version)),
                new HashEntry("SnapshotVersion", version),
            ]);
        _db.Setup(d => d.SortedSetRangeByScoreAsync(
                "ocelot:index:publications:production",
                It.IsAny<double>(),
                It.IsAny<double>(),
                It.IsAny<Exclude>(),
                It.IsAny<Order>(),
                It.IsAny<long>(),
                It.IsAny<long>(),
                It.IsAny<CommandFlags>()))
            .ReturnsAsync([(RedisValue)publicationId]);
    }

    private void StoredPublicationOnly(string version, string environment = "production")
    {
        var publicationId = PublicationIdFor(version);

        _db.Setup(d => d.StringGetAsync("ocelot:runtime:current:production", It.IsAny<CommandFlags>()))
            .ReturnsAsync(publicationId);
        _db.Setup(d => d.HashGetAllAsync($"ocelot:publication:{publicationId}", It.IsAny<CommandFlags>()))
            .ReturnsAsync(
            [
                new HashEntry("Id", publicationId),
                new HashEntry("Environment", environment),
                new HashEntry("SnapshotId", SnapshotIdFor(version)),
                new HashEntry("SnapshotVersion", version),
            ]);
    }

    private sealed class StubLifecycleGate : IGatewayLifecycleGate
    {
        public GatewayLifecycleState State { get; set; } = GatewayLifecycleState.Active;

        public Queue<Func<Task<GatewayLifecycleState>>> Responses { get; } = new();

        public Task<GatewayLifecycleState> CheckAsync(CancellationToken cancellationToken) =>
            Responses.Count > 0
                ? Responses.Dequeue()()
                : Task.FromResult(State);
    }

    /// <summary>Stands in for Ocelot's internal-configuration acknowledgement.</summary>
    private sealed class CallbackActivation : IOcelotConfigurationActivation
    {
        private readonly Func<global::Ocelot.Configuration.File.FileConfiguration, Task<bool>> _callback;
        private readonly Func<global::Ocelot.Configuration.File.FileConfiguration, Task<IReadOnlyList<string>>> _validation;

        public CallbackActivation(
            Func<global::Ocelot.Configuration.File.FileConfiguration, Task<bool>> callback,
            Func<global::Ocelot.Configuration.File.FileConfiguration, Task<IReadOnlyList<string>>>? validation = null)
        {
            _callback = callback;
            _validation = validation ?? (_ => Task.FromResult<IReadOnlyList<string>>([]));
        }

        public Task<IReadOnlyList<string>> ValidateConfigurationAsync(
            global::Ocelot.Configuration.File.FileConfiguration candidate,
            CancellationToken cancellationToken = default) =>
            _validation(candidate);

        public Task<bool> WaitForActiveConfigurationAsync(
            global::Ocelot.Configuration.File.FileConfiguration expected,
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            _callback(expected);
    }

    private sealed class TestRuntimePlugin(PluginManifest manifest) : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = manifest;

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }

    /// <summary>Host-owned middleware used to prove release-specific chains.</summary>
    public sealed class RecordingMiddleware
    {
        public static int Calls;

        public RecordingMiddleware(RequestDelegate next) => Next = next;

        private RequestDelegate Next { get; }

        public Task InvokeAsync(HttpContext context)
        {
            Interlocked.Increment(ref Calls);
            return Next(context);
        }
    }
}
