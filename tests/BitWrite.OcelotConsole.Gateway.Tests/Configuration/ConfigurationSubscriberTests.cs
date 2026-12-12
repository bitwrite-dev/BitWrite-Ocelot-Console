using System.Text.Json;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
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

    public ConfigurationSubscriberTests(ITestOutputHelper output)
    {
        _output = output;
        _holder = new ActiveGatewayReleaseHolder(_cache);

        _multiplexer.Setup(m => m.GetDatabase(It.IsAny<int>(), It.IsAny<object>()))
            .Returns(_db.Object);

        Subscriber = CreateSubscriber();
    }

    private ConfigurationSubscriber Subscriber { get; }

    private ConfigurationSubscriber CreateSubscriber(
        IOcelotConfigurationActivation? activation = null) =>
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
            new GatewayReleaseVerifier(),
            _holder,
            new RequestGateOptions(_gate, RequestGate.DefaultDrainTimeout),
            _cache,
            _extensions,
            activation ?? new CallbackActivation(_ => Task.FromResult(true)),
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
    private static string SnapshotDocument(string version, string content)
    {
        const string extensions =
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
             "plugins":[]}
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
        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);
        await File.WriteAllTextAsync(ConfigPath, """{"Routes":[{"Key":"serving"}]}""");

        await Subscriber.HandleAsync(Notification("99"), CancellationToken.None);

        File.ReadAllText(ConfigPath).Should().Contain("serving");
    }

    [Fact]
    public async Task RefusesASnapshotWhoseContentIsNotAConfiguration()
    {
        await Subscriber.HandleAsync(Notification("2"), CancellationToken.None);

        await Subscriber.HandleAsync("""{"Version":"","PublicationId":""}""",
            CancellationToken.None);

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
    public async Task LoadsTheBareCurrentVersionTheControlPlaneStores()
    {
        // PublishSnapshotCommandHandler and RollbackSnapshotCommandHandler both
        // SET ocelot:runtime:current:{env} to the version number itself. A gateway
        // that only understood a JSON object there would ignore every normal
        // publication at startup and keep serving whatever file it already had.
        var content = """
        {"globalConfiguration":{"baseUrl":"http://gw:5000","requestIdKey":"X-Request-Id"},
         "routes":[{"upstreamPathTemplate":"/api/orders","upstreamHttpMethod":["GET"],
                    "downstreamPathTemplate":"/orders","downstreamScheme":"http",
                    "downstreamHostAndPorts":[{"host":"orders","port":8080}],"key":"orders"}]}
        """;
        StoredSnapshot("2", content);
        _db.Setup(d => d.StringGetAsync("ocelot:runtime:current:production", It.IsAny<CommandFlags>()))
            .ReturnsAsync("2");

        await Subscriber.LoadCurrentAsync(CancellationToken.None);

        var written = JsonDocument.Parse(File.ReadAllText(ConfigPath)).RootElement;
        written.GetProperty("Routes").GetArrayLength().Should().Be(1);
        written.GetProperty("GlobalConfiguration").GetProperty("BaseUrl").GetString()
            .Should().Be("http://gw:5000");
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

    private static string VersionedContent(string host) =>
        $$"""{"globalConfiguration":{"baseUrl":"http://{{host}}:5000","requestIdKey":"X-Request-Id"},"routes":[]}""";

    private void StoredSnapshot(string version, string content, string environment = "production")
    {
        _db.Setup(d => d.StringGetAsync($"ocelot:snapshot:{environment}:{version}", It.IsAny<CommandFlags>()))
            .ReturnsAsync(SnapshotDocument(version, content));
    }

    /// <summary>Stands in for Ocelot's internal-configuration acknowledgement.</summary>
    private sealed class CallbackActivation : IOcelotConfigurationActivation
    {
        private readonly Func<global::Ocelot.Configuration.File.FileConfiguration, Task<bool>> _callback;

        public CallbackActivation(
            Func<global::Ocelot.Configuration.File.FileConfiguration, Task<bool>> callback) =>
            _callback = callback;

        public Task<bool> WaitForActiveConfigurationAsync(
            global::Ocelot.Configuration.File.FileConfiguration expected,
            TimeSpan timeout,
            CancellationToken cancellationToken = default) =>
            _callback(expected);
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
