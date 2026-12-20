using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ocelot.gateway.node1.Configuration;
using Ocelot.Configuration.Repository;
using Ocelot.DependencyInjection;
using Ocelot.Middleware;
using StackExchange.Redis;
using Xunit;
using Xunit.Abstractions;
using ConfigBuilder = Microsoft.Extensions.Configuration.ConfigurationBuilder;
using DomainConfigBuilder = BitWrite.OcelotConsole.Domain.Services.ConfigurationBuilder;
using DomainGlobalConfiguration = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Gateway.Tests;

/// <summary>
/// The gateway, hosted for real, taking a published Snapshot and serving with it.
/// </summary>
/// <remarks>
/// The unit tests cover what the subscriber parses. This covers the claim that cannot
/// be asserted any other way: that a notification on the channel the control plane
/// actually publishes to results in traffic being routed, in a gateway that reads a
/// file.
/// <para>
/// The snapshot content is produced by the real domain configuration builder and
/// canonicalizer, in the same shape CreateSnapshot stores. Nothing here writes the
/// gateway's configuration file directly: the publication path has to hand the
/// snapshot to the subscriber, which writes the file Ocelot polls.
/// </para>
/// </remarks>
public class PublishedConfigurationRoutingTests : IAsyncLifetime
{
    private const string PublishedChannel = "ocelot:snapshot:published";
    private const string MissingVersion = "9999";
    private const string SnapshotVersion = "9001";
    private string ActivationResultsKey => _environment.ActivationResultsKey();
    private const string PublicationId = "0a2732a8-dceb-4da3-878a-f3e8290a06ca";
    private const string SnapshotId = "1a2732a8-dceb-4da3-878a-f3e8290a06ca";
    private const string MissingPublicationId = "2a2732a8-dceb-4da3-878a-f3e8290a06ca";
    private const string MissingSnapshotId = "3a2732a8-dceb-4da3-878a-f3e8290a06ca";
    private static int _offset = -1;

    /// <summary>
    /// A port from a range nothing else in the suite uses, stepped per instance.
    /// </summary>
    /// <remarks>
    /// The class runs several tests and xunit may run them in parallel, so each
    /// instance takes the next pair. Asking the OS for a free port does not work
    /// here: two probes can be handed the same one, and two listeners cannot share
    /// it — which fails the whole run rather than the test that collided.
    /// </remarks>
    private static (int Gateway, int Downstream) NextPorts()
    {
        var step = Interlocked.Increment(ref _offset);
        return (15400 + (step * 2), 15401 + (step * 2));
    }

    private readonly ITestOutputHelper _output;
    // In the output directory on purpose: Ocelot's disk repository builds its path
    // from AppContext.BaseDirectory, so a content root elsewhere would have the
    // gateway reading a different file than the one the subscriber writes.
    private readonly string _contentRoot = AppContext.BaseDirectory;
    private readonly IDatabase _database;
    private readonly IConnectionMultiplexer _multiplexer;
    private readonly PublishedEnvironment _environment;
    private readonly string _nodeName;
    private readonly string _gatewayId;
    private int GatewayPort { get; }

    private int DownstreamPort { get; }

    private IHost? _gateway;
    private readonly HttpListener _downstream = new();

    public PublishedConfigurationRoutingTests(ITestOutputHelper output)
    {
        _output = output;
        (GatewayPort, DownstreamPort) = NextPorts();

        // Every instance gets its own environment name, and with it its own
        // configuration file and Redis keys. Sharing the production name would let
        // a file left behind by an earlier run make a broken publication path look
        // like a working one.
        _environment = PublishedEnvironment.For($"Pe0302{GatewayPort}");
        _nodeName = $"pe0302-gateway-{GatewayPort}";
        _gatewayId = $"gateway-{GatewayPort}";

        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        _multiplexer = ConnectionMultiplexer.Connect(options);

        // With AbortOnConnectFail = false, Connect() returns before the connection
        // is ready. Sending the publication before then can be lost with no error,
        // which is what made this test fail intermittently in the first place.
        for (var attempt = 0; attempt < 200 && !_multiplexer.IsConnected; attempt++)
            Task.Delay(50).GetAwaiter().GetResult();

        if (!_multiplexer.IsConnected)
        {
            throw new InvalidOperationException(
                "Redis is not reachable at localhost:6379; the publication tests need a real Redis.");
        }

        _database = _multiplexer.GetDatabase();

        _downstream.Prefixes.Add($"http://127.0.0.1:{DownstreamPort}/");
    }

    private string ConfigPath => Path.Combine(_contentRoot, _environment.ConfigurationFile);

    private string SnapshotKey => _environment.SnapshotKey(SnapshotVersion);

    private string CurrentKey => _environment.RuntimeCurrentKey();

    private string RegistrationKey =>
        $"ocelot:gateway:registration:{_environment.KeySegment}:{_nodeName}";

    public async Task InitializeAsync()
    {
        _downstream.Start();
        _ = AnswerAsync();

        await _database.KeyDeleteAsync(SnapshotKey);
        await _database.KeyDeleteAsync(CurrentKey);
        await _database.KeyDeleteAsync($"ocelot:publication:{PublicationId}");
        await _database.KeyDeleteAsync($"ocelot:publication:{MissingPublicationId}");
        await _database.KeyDeleteAsync(_environment.PublicationIndexKey());

        // The subscriber reports activation results against the gateway id it finds
        // in this key. Seeding it lets the missing-snapshot test observe that the
        // notification was processed rather than merely not crashing the gateway.
        await _database.StringSetAsync(RegistrationKey, _gatewayId);

        await File.WriteAllTextAsync(
            ConfigPath,
            """{"Routes":[],"GlobalConfiguration":{"BaseUrl":"http://localhost:5000","RequestIdKey":"X-Request-Id"}}""");

        _gateway = await StartGatewayAsync();
    }

    public async Task DisposeAsync()
    {
        if (_gateway is not null)
        {
            await _gateway.StopAsync(TimeSpan.FromSeconds(3));
            _gateway.Dispose();
        }

        try { _downstream.Stop(); } catch (Exception) { /* already stopped */ }

        await _database.KeyDeleteAsync(SnapshotKey);
        await _database.KeyDeleteAsync(CurrentKey);
        await _database.KeyDeleteAsync(RegistrationKey);
        await _database.KeyDeleteAsync($"ocelot:publication:{PublicationId}");
        await _database.KeyDeleteAsync($"ocelot:publication:{MissingPublicationId}");
        await _database.KeyDeleteAsync(_environment.PublicationIndexKey());

        try { File.Delete(ConfigPath); } catch (IOException) { /* best effort */ }

        _multiplexer.Dispose();
    }

    private async Task AnswerAsync()
    {
        while (_downstream.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await _downstream.GetContextAsync();
            }
            catch (Exception)
            {
                return;
            }

            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { servedBy = "downstream" });
            context.Response.ContentType = "application/json";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes);
            context.Response.Close();
        }
    }

    /// <summary>
    /// A snapshot as the control plane builds one: domain routes through the real
    /// configuration builder and canonicalizer, stored as the snapshot's content.
    /// </summary>
    private string SnapshotDocument()
    {
        var route = new RouteConfiguration
        {
            Id = RouteId.New(),
            FriendlyKey = "published",
            Method = DomainHttpMethod.Get,
            UpstreamPath = UpstreamPath.From("/api/published"),
            DownstreamTemplate = DownstreamPathTemplate.From("/api/published"),
            DownstreamTargets = new[]
            {
                DownstreamTarget.Create(
                    "http", "127.0.0.1", DownstreamPort, "/api/published"),
            },
        };

        var globalConfiguration = new DomainGlobalConfiguration
        {
            BaseUrl = "http://localhost:5000",
            RequestIdKey = "X-Request-Id",
        };

        var canonicalizer = new ConfigurationCanonicalizer();
        var ocelotConfiguration = new DomainConfigBuilder(canonicalizer)
            .BuildConfiguration(
                new[] { route },
                globalConfiguration,
                OcelotVersion.V20_0);

        var content = canonicalizer.CanonicalizeJson(ocelotConfiguration);
        var hash = Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(content))).ToLowerInvariant();

        // The complete PE-05.01 artifact set for the same revision: the
        // subscriber verifies it before activating anything.
        var extensions =
            """{"kind":"bitwrite.extensions","plan":{"contractVersion":1,"gatewayDeploymentId":"gw","gatewayPlugins":[],"serviceRoutePlans":{}}}""";
        string Digest(string value) => Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
        var manifest =
            $$"""
            {"kind":"bitwrite.manifest","schemaVersion":"1.0","formatVersion":1,"planContractVersion":1,
             "gatewayDeploymentId":"gw","sourceRevision":"1",
             "artifacts":[
               {"fileName":"ocelot.json","sha256":"{{Digest(content)}}","byteLength":{{Encoding.UTF8.GetByteCount(content)}}},
               {"fileName":"bitwrite.extensions.json","sha256":"{{Digest(extensions)}}","byteLength":{{Encoding.UTF8.GetByteCount(extensions)}}}],
             "plugins":[]}
            """;

        return JsonSerializer.Serialize(new
        {
            version = int.Parse(SnapshotVersion),
            hash,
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

    private async Task<IHost> StartGatewayAsync()
    {
        var gateway = Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(web =>
            {
                web.UseUrls($"http://127.0.0.1:{GatewayPort}");

                // The file the subscriber writes is the file Ocelot's disk
                // repository reads. The environment name therefore has to be the
                // one the writer is given, not whatever the test process happens to
                // be started with.
                web.UseEnvironment(_environment.FileBaseName);

                web.ConfigureAppConfiguration((context, config) =>
                {
                    config.AddJsonFile(ConfigPath, optional: false, reloadOnChange: false);
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:redis"] = "localhost:6379",
                        ["Gateway:NodeName"] = _nodeName,
                    });
                });

                web.ConfigureServices((context, services) =>
                {
                    services.AddSingleton(_environment);

                    // BitWrite's integration package registers Ocelot services and
                    // validates prerequisites (version, unsupported properties).
                    services.AddBitWriteGateway(context.Configuration);

                    services.AddSingleton<IConnectionMultiplexer>(_ =>
                        ConnectionMultiplexer.Connect("localhost:6379"));

                    // Signals the file changed, so Ocelot reloads it.
                    services.AddSingleton<ConfigurationReloader>();
                    services.AddSingleton<ILogger<ConfigurationReloader>>(
                        NullLogger<ConfigurationReloader>.Instance);

                    // Resolved from the provider rather than built here, because the
                    // change token source Ocelot registers has to exist first.
                    services.AddSingleton<OcelotConfigurationWriter>(provider =>
                        new OcelotConfigurationWriter(
                            _contentRoot,
                            _environment.FileBaseName,
                            provider.GetRequiredService<ConfigurationReloader>()));

                    services.AddSingleton<ILogger<ConfigurationSubscriber>>(
                        NullLogger<ConfigurationSubscriber>.Instance);
                    services.AddSingleton<BitWrite.OcelotConsole.Gateway.Abstractions.GatewayReleaseVerifier>();
                    services.AddSingleton<BitWrite.OcelotConsole.Gateway.Ocelot.ActiveGatewayReleaseHolder>();
                    services.AddSingleton<BitWrite.OcelotConsole.Gateway.Ocelot.ReleaseDispatchCache>();
                    services.AddSingleton<
                        BitWrite.OcelotConsole.Gateway.Ocelot.IOcelotConfigurationActivation,
                        BitWrite.OcelotConsole.Gateway.Ocelot.OcelotConfigurationActivation>();
                    services.AddSingleton(new ocelot.gateway.node1.Activation.RequestGateOptions(
                        new ocelot.gateway.node1.Activation.RequestGate(),
                        ocelot.gateway.node1.Activation.RequestGate.DefaultDrainTimeout));
                    services.AddSingleton<IGatewayLifecycleGate>(new AlwaysActiveLifecycleGate());
                    services.AddHostedService<ConfigurationSubscriber>();
                    services.AddHostedService<FileConfigurationPoller>();
                    services.AddHealthChecks();
                });

                web.Configure(app =>
                {
                    app.UseHealthChecks("/health");
                    app.UseRouting();
                    app.UseEndpoints(endpoints =>
                        endpoints.MapGet("/", () => Results.Ok(new { status = "ok" })));
                    app.UseOcelot();
                });
            })
            .ConfigureServices(services => services.AddLogging())
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Debug))
            .Build();

        await gateway.StartAsync();
        return gateway;
    }

    /// <summary>Publishes the way the control plane does: snapshot stored, then announced.</summary>
    private async Task PublishAsync()
    {
        var stored = await _database.StringSetAsync(SnapshotKey, SnapshotDocument());
        if (!stored)
        {
            throw new InvalidOperationException(
                $"Redis SET failed for key '{SnapshotKey}'; Redis connection may not be established.");
        }

        await StorePublicationAsync(PublicationId, SnapshotId, SnapshotVersion);
        await _database.StringSetAsync(CurrentKey, PublicationId);

        var announcement = JsonSerializer.Serialize(new
        {
            Version = SnapshotVersion,
            Environment = _environment.FileBaseName,
            SnapshotId,
            PublicationId,
        });

        // Pub/Sub keeps nothing for a late arrival, so the announcement is repeated
        // until the subscriber has actually written the snapshot. A message alone
        // is not success: the file Ocelot reads has to change.
        for (var attempt = 0; attempt < 50; attempt++)
        {
            await _multiplexer
                .GetSubscriber()
                .PublishAsync(RedisChannel.Literal(PublishedChannel), announcement);

            if (File.Exists(ConfigPath)
                && (await File.ReadAllTextAsync(ConfigPath)).Contains("/api/published"))
            {
                return;
            }

            await Task.Delay(100);
        }

        throw new InvalidOperationException(
            "The subscriber did not apply the published snapshot; the Redis publication path is broken.");
    }

    /// <summary>
    /// Announces a version with no snapshot, and waits until the subscriber has
    /// reported the failed activation, so the follow-up assertion is about that
    /// notification rather than about timing.
    /// </summary>
    private async Task PublishMissingAsync()
    {
        await StorePublicationAsync(MissingPublicationId, MissingSnapshotId, MissingVersion);
        await _database.StringSetAsync(CurrentKey, MissingPublicationId);

        var announcement = JsonSerializer.Serialize(new
        {
            Version = MissingVersion,
            Environment = _environment.FileBaseName,
            SnapshotId = MissingSnapshotId,
            PublicationId = MissingPublicationId,
        });

        for (var attempt = 0; attempt < 50; attempt++)
        {
            await _multiplexer
                .GetSubscriber()
                .PublishAsync(RedisChannel.Literal(PublishedChannel), announcement);

            if (await ReportedMissingSnapshotAsync())
                return;

            await Task.Delay(100);
        }

        throw new InvalidOperationException(
            "The subscriber did not report the missing snapshot; the publication path is broken.");
    }

    private async Task<bool> ReportedMissingSnapshotAsync()
    {
        var results = await _database.ListRangeAsync(ActivationResultsKey);

        foreach (var result in results)
        {
            if (result.IsNullOrEmpty)
                continue;

            using var parsed = JsonDocument.Parse(result.ToString());
            var root = parsed.RootElement;

            if (!root.TryGetProperty("GatewayId", out var gatewayId)
                || gatewayId.GetString() != _gatewayId)
            {
                continue;
            }

            if (root.TryGetProperty("Version", out var version)
                && version.GetString() == MissingVersion
                && root.TryGetProperty("Success", out var success)
                && success.ValueKind == JsonValueKind.False)
            {
                return true;
            }
        }

        return false;
    }

    private async Task StorePublicationAsync(string publicationId, string snapshotId, string version)
    {
        await _database.HashSetAsync(
            $"ocelot:publication:{publicationId}",
            [
                new HashEntry("Id", publicationId),
                new HashEntry("Environment", _environment.KeySegment),
                new HashEntry("SnapshotId", snapshotId),
                new HashEntry("SnapshotVersion", version),
                new HashEntry("Status", "Published"),
            ]);
        await _database.SortedSetAddAsync(
            _environment.PublicationIndexKey(),
            publicationId,
            DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }

    private async Task<HttpResponseMessage> EventuallyAsync(string path)
    {
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{GatewayPort}") };
        HttpResponseMessage? last = null;

        for (var attempt = 0; attempt < 60; attempt++)
        {
            last?.Dispose();
            last = await client.GetAsync(path);

            if ((int)last.StatusCode != 404)
                return last;

            await Task.Delay(250);
        }

        return last!;
    }

    [Fact]
    public async Task RoutesWithTheSnapshotAPublicationAnnounced()
    {
        // Before anything is published there is nothing to route, and saying so is
        // correct: the gateway has not been told what to serve.
        (await EventuallyAsync("/api/published")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Act: Publish a snapshot generated by the production configuration path.
        await PublishAsync();

        // The whole chain: announcement, snapshot retrieval, file written, Ocelot
        // reloading it, request forwarded. Nothing here is stubbed.
        using var response = await EventuallyAsync("/api/published");
        var body = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK,
            "the published snapshot named this route and the downstream answered");
        body.Should().Contain("downstream");
    }

    [Fact]
    public async Task WritesTheFileOcelotReads()
    {
        // The mechanism, stated plainly: the notification ends in a file, and that is
        // what Ocelot loads. An operator can read it to see what a gateway is running.
        await PublishAsync();

        var written = JsonDocument.Parse(await File.ReadAllTextAsync(ConfigPath)).RootElement;

        // Canonical in, Ocelot's shape out: the canonical form's casing would bind
        // nothing, and its `globalConfiguration` section has to reach Ocelot as
        // `GlobalConfiguration`.
        written.GetProperty("Routes").GetArrayLength().Should().Be(1);
        written.GetProperty("Routes")[0].GetProperty("UpstreamPathTemplate").GetString()
            .Should().Be("/api/published");
        written.GetProperty("GlobalConfiguration").GetProperty("RequestIdKey").GetString()
            .Should().Be("X-Request-Id");
        written.GetProperty("GlobalConfiguration").GetProperty("BaseUrl").GetString()
            .Should().Be("http://localhost:5000");
    }

    [Fact]
    public async Task KeepsServingWhenTheAnnouncedSnapshotIsMissing()
    {
        // A version nobody can read must not empty a gateway that is routing.
        await PublishAsync();
        (await EventuallyAsync("/api/published")).StatusCode.Should().Be(HttpStatusCode.OK);

        await PublishMissingAsync();

        using var response = await EventuallyAsync("/api/published");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}

internal sealed class AlwaysActiveLifecycleGate : IGatewayLifecycleGate
{
    public Task<GatewayLifecycleState> CheckAsync(CancellationToken cancellationToken) =>
        Task.FromResult(GatewayLifecycleState.Active);
}
