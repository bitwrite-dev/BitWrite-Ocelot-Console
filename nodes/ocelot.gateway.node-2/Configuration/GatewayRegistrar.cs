using System.Net;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using Microsoft.Extensions.Configuration;
using StackExchange.Redis;

namespace ocelot.gateway.node2.Configuration;

/// <summary>
/// Registers this node with the control plane, and keeps the registration alive.
/// </summary>
/// <remarks>
/// Why this exists at all: a publication names the gateways it is delivered to, and
/// the control plane refuses one that names none. A node nobody registered cannot be
/// published to, however many containers are running — the fleet would have no
/// members and publishing would be permanently refused.
///
/// The assigned id is remembered in Redis, keyed by the node's name, because the
/// register endpoint mints a gateway per call. A node that re-registered on every
/// restart would leave a graveyard of dead gateways behind it and the dashboard
/// would list containers that no longer exist. The name is the identity, and the
/// id is what it points at. If the gateway is deleted from the dashboard, the
/// heartbeat's 404 forgets the id and the node registers again under its name.
///
/// Everything here is best-effort and none of it gates startup. A node whose control
/// plane is unreachable still serves the configuration it already has — the same
/// refuse-and-keep rule the configuration subscriber follows — and the next tick
/// tries again. A registration problem is a logging problem, not a routing one.
/// </remarks>
public sealed class GatewayRegistrar : BackgroundService
{
    private readonly IControlPlaneClient _controlPlane;
    private readonly IDatabase _database;
    private readonly PublishedEnvironment _environment;
    private readonly IConfiguration _configuration;
    private readonly ILogger<GatewayRegistrar> _logger;
    private readonly string? _bootstrapSecret;
    private readonly string _gatewayId;
    private readonly string _nonce = Guid.NewGuid().ToString("N");
    private readonly IRuntimePluginInventoryCollector? _inventoryCollector;
    private GatewaySessionCredentials? _session;
    private readonly GatewaySessionLease _sessionLease;
    private long _inventorySequence;

    public GatewayRegistrar(
        IControlPlaneClient controlPlane,
        IConnectionMultiplexer redis,
        PublishedEnvironment environment,
        IConfiguration configuration,
        ILogger<GatewayRegistrar> logger,
        IRuntimePluginInventoryCollector? inventoryCollector = null,
        GatewaySessionLease? sessionLease = null)
    {
        _controlPlane = controlPlane;
        _database = redis.GetDatabase();
        _environment = environment;
        _configuration = configuration;
        _logger = logger;
        _bootstrapSecret = configuration["Gateway:BootstrapSecret"];
        var configuredGatewayId = configuration["Gateway:GatewayId"];
        if (!Guid.TryParse(configuredGatewayId, out var gatewayGuid) || gatewayGuid == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Gateway:GatewayId must be the non-empty logical Gateway identity.");
        }

        _gatewayId = gatewayGuid.ToString();
        _inventoryCollector = inventoryCollector;
        _sessionLease = sessionLease ?? new GatewaySessionLease();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var controlPlaneUrl = _configuration[$"{PublishedEnvironment.SectionName}:ControlPlaneUrl"];

        if (string.IsNullOrWhiteSpace(controlPlaneUrl))
        {
            // Not an error: a node pointed at a Redis it shares with the control
            // plane still takes publications, it simply cannot be addressed by
            // name. Saying so beats failing to start over a setting the operator
            // may not need.
            _logger.LogWarning(
                "No control plane URL is configured, so this node will not register and cannot be published to. Set {Section}:ControlPlaneUrl.",
                PublishedEnvironment.SectionName);
            return;
        }

        var interval = TimeSpan.FromSeconds(HeartbeatSeconds());

        _logger.LogInformation(
            "Node {Node} serving environment {Environment} will register with {ControlPlane}",
            NodeName(), _environment.KeySegment, controlPlaneUrl);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await BeatAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                // The gateway was deleted from the dashboard: the remembered id now
                // points at nothing, so it is forgotten and the next beat registers
                // again under the same name.
                _logger.LogWarning(
                    ex,
                    "The control plane no longer knows this gateway; registering again under {Node}",
                    NodeName());
                _session = null;
                _sessionLease.Clear();
                await ForgetRegistrationAsync(NodeName());
            }
            catch (HttpRequestException ex)
            {
                // Any other HTTP error (e.g. 500 from a deleted gateway) also means
                // the remembered id is stale: clear it and retry next beat.
                _logger.LogWarning(
                    ex,
                    "The control plane rejected status report for this gateway; clearing registration and retrying under {Node}",
                    NodeName());
                _session = null;
                _sessionLease.Clear();
                await ForgetRegistrationAsync(NodeName());
            }
            catch (InvalidOperationException)
            {
                // Configuration errors (missing BootstrapSecret, mismatched GatewayId)
                // are fatal: a node that cannot prove its identity must not serve.
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(
                    ex,
                    "Could not register or report to the control plane; the node keeps serving and will retry");
            }

            try
            {
                await Task.Delay(interval, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>
    /// One registration-if-needed plus one heartbeat.
    /// </summary>
    /// <remarks>
    /// The loop is the timing and this is the work, separated so a test can beat
    /// twice without waiting for the interval — the property worth asserting is
    /// that the second beat does not register again, which is a property of the
    /// work and not of the delay.
    /// </remarks>
    internal async Task BeatAsync(CancellationToken cancellationToken)
    {
        var nodeName = NodeName();

        var gatewayId = await EnsureRegisteredAsync(nodeName, cancellationToken);

        if (string.IsNullOrWhiteSpace(_bootstrapSecret))
        {
            throw new InvalidOperationException(
                "Gateway:BootstrapSecret is required. A Gateway Node cannot serve or activate without a fenced session.");
        }

        if (_session is null)
        {
            _session = await _controlPlane.AcquireSessionAsync(
                gatewayId,
                1,
                _nonce,
                Guid.NewGuid().ToString("N"),
                _bootstrapSecret,
                cancellationToken);
            _sessionLease.Update(_session);
        }

        var inventory = await CollectInventoryAsync(cancellationToken);

        try
        {
            await _controlPlane.ReportSessionStatusAsync(
                gatewayId,
                "Active",
                _session,
                inventory,
                cancellationToken);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Conflict)
        {
            _session = null;
            _sessionLease.Clear();
            throw;
        }
    }


    private async Task<GatewayInventoryWire?> CollectInventoryAsync(CancellationToken cancellationToken)
    {
        if (_inventoryCollector is null)
        {
            return null;
        }

        var sequence = Interlocked.Increment(ref _inventorySequence);
        var collectedAt = DateTimeOffset.UtcNow;

        try
        {
            var snapshot = await _inventoryCollector.CollectAsync(cancellationToken);
            var json = JsonSerializer.Serialize(
                snapshot,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    Converters = { new JsonStringEnumConverter() },
                });

            return new GatewayInventoryWire(
                sequence,
                snapshot.CollectedAtUtc == default ? collectedAt : snapshot.CollectedAtUtc,
                snapshot.Outcome.ToString(),
                json);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            var failed = new
            {
                collectedAtUtc = collectedAt,
                outcome = "Failed",
                plugins = Array.Empty<object>(),
                diagnostics = new[]
                {
                    new
                    {
                        code = "plugin.inventory.collection.failed",
                        severity = "Error",
                        stage = "Runtime",
                        message = $"Inventory collection failed: {exception.GetType().Name}.",
                    },
                },
            };

            return new GatewayInventoryWire(
                sequence,
                collectedAt,
                "Failed",
                JsonSerializer.Serialize(failed, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }
    }

    /// <summary>
    /// The node's gateway id, registering it if this is the first time.
    /// </summary>
    private async Task<string> EnsureRegisteredAsync(string nodeName, CancellationToken cancellationToken)
    {
        // The control plane is the source of truth: ask it whether a gateway with
        // this name already exists. A node that restarts after Redis was flushed
        // loses its remembered id, but the gateway record itself may still be there.
        var existingId = await _controlPlane.FindGatewayByNameAsync(nodeName, cancellationToken);
        if (!string.IsNullOrWhiteSpace(existingId))
        {
            if (!string.Equals(existingId, _gatewayId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Gateway name '{nodeName}' is registered as {existingId}, not the configured logical Gateway {_gatewayId}.");
            }

            await _database.StringSetAsync(RegistrationKey(nodeName), existingId);

            _logger.LogDebug(
                "Reusing existing gateway registration {Node} ({GatewayId}) in environment {Environment}",
                nodeName, existingId, _environment.KeySegment);
            return existingId;
        }

        // No existing gateway under this name, register a new one.
        var gatewayId = await _controlPlane.RegisterAsync(
            nodeName,
            $"Registered by the node itself, serving {_environment.KeySegment}",
            _gatewayId,
            cancellationToken);

        // Double-check: another gateway might have been registered with the same
        // name between our FindGatewayByNameAsync call and this RegisterAsync call.
        // If so, use the existing one instead of our new one.
        var verifyId = await _controlPlane.FindGatewayByNameAsync(nodeName, cancellationToken);
        if (!string.IsNullOrWhiteSpace(verifyId) && verifyId != gatewayId)
        {
            await _database.StringSetAsync(RegistrationKey(nodeName), verifyId);

            _logger.LogWarning(
                "Another gateway with name {NodeName} was registered concurrently ({ExistingId}). Using existing ID instead of new one ({NewId}).",
                nodeName, verifyId, gatewayId);

            return verifyId;
        }

        await _database.StringSetAsync(RegistrationKey(nodeName), gatewayId);

        _logger.LogInformation(
            "Registered with the control plane as {Node} ({GatewayId}) in environment {Environment}",
            nodeName, gatewayId, _environment.KeySegment);

        return gatewayId;
    }

    /// <summary>
    /// Drops the remembered id, so the next beat registers again.
    /// </summary>
    internal Task ForgetRegistrationAsync(string nodeName) =>
        _database.KeyDeleteAsync(RegistrationKey(nodeName));

    /// <summary>
    /// Where the node's assigned id is remembered.
    /// </summary>
    /// <remarks>
    /// Scoped by environment like everything else the node keys on: the same node
    /// name serving two environments is two gateways, and one shared id would
    /// register the node in one environment while it heartbeats from another.
    /// </remarks>
    private string RegistrationKey(string nodeName) =>
        $"ocelot:gateway:registration:{_environment.KeySegment}:{nodeName}";

    /// <summary>
    /// What this node is called, which is also the name it registers under.
    /// </summary>
    /// <remarks>
    /// The configured name if there is one, and the assembly name otherwise — a node
    /// is built from this project and the folder it was built from is the node's
    /// name, so three nodes are three folders and each registers as itself with no
    /// settings at all. The environment variable spelling is for a container started
    /// with one line, the same reason the environment setting has one.
    /// </remarks>
    internal string NodeName()
    {
        var configured = _configuration[$"{PublishedEnvironment.SectionName}:NodeName"]
            ?? _configuration["GATEWAY_NODENAME"];

        return string.IsNullOrWhiteSpace(configured)
            ? Assembly.GetExecutingAssembly().GetName().Name ?? "ocelot.gateway.node"
            : configured.Trim();
    }

    private int HeartbeatSeconds()
    {
        var configured = _configuration[$"{PublishedEnvironment.SectionName}:HeartbeatSeconds"];

        return int.TryParse(configured, out var seconds) && seconds > 0
            ? seconds
            : GatewayObservationPolicy.DefaultHeartbeatSeconds;
    }
}
