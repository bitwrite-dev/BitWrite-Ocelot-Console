using System.Text.Json;
using System.Text.Json.Nodes;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using Ocelot.Configuration.File;
using ocelot.gateway.node3.Activation;
using StackExchange.Redis;

namespace ocelot.gateway.node3.Configuration;

/// <summary>
/// Watches for a publication and loads the Snapshot it names.
/// </summary>
/// <remarks>
/// The order is the spec's, not a choice (§19, §20.3). The Gateway consumes a published
/// Snapshot rather than editable management state, and Pub/Sub is a notification
/// rather than a source of truth — the message carries a version and nothing more. So
/// the configuration is retrieved from the immutable snapshot at
/// <c>ocelot:snapshot:{environment}:{version}</c>, and the notification only says
/// which one.
/// <para>
/// The snapshot is read from this gateway's own environment, never from whatever the
/// notification names. A notification that names a different environment is refused
/// rather than followed: the control plane publishing production's snapshot to a
/// development gateway is the cross-environment leak environment isolation exists to
/// prevent, and a gateway that followed the message would serve it.
/// </para>
/// <para>
/// A notification for a snapshot that cannot be read leaves the last configuration in
/// place. A gateway that emptied its file because a read failed would stop routing,
/// which is a worse outcome than being briefly behind.
/// </para>
/// </remarks>
public sealed class ConfigurationSubscriber : BackgroundService
{
    /// <summary>Where the control plane announces a publication (§20.3).</summary>
    public const string PublishedChannel = "ocelot:snapshot:published";

    /// <summary>And a rollback, which is a publication of an earlier snapshot.</summary>
    public const string RolledBackChannel = "ocelot:snapshot:rolled-back";

    /// <summary>Where gateway activation results are reported back to the control plane.</summary>
    private const string GatewayActivationResultsKey = "ocelot:gateway:activation:results";

    private readonly ISubscriber _subscriber;
    private readonly IDatabase _database;
    private readonly OcelotConfigurationWriter _writer;
    private readonly PublishedEnvironment _environment;
    private readonly ILogger<ConfigurationSubscriber> _logger;
    private readonly string _nodeName;
    private readonly GatewayReleaseVerifier _releaseVerifier;
    private readonly ActiveGatewayReleaseHolder _releaseHolder;
    private readonly RequestGate _gate;
    private readonly TimeSpan _drainTimeout;
    private readonly ReleaseDispatchCache _releaseCache;
    private readonly RuntimeExtensionRegistry _extensions;
    private readonly IOcelotConfigurationActivation _ocelotActivation;
    private readonly IServiceProvider _services;
    private readonly TimeSpan _ocelotAckTimeout;

    public ConfigurationSubscriber(
        IConnectionMultiplexer connectionMultiplexer,
        OcelotConfigurationWriter writer,
        PublishedEnvironment environment,
        ILogger<ConfigurationSubscriber> logger,
        IConfiguration configuration,
        GatewayReleaseVerifier releaseVerifier,
        ActiveGatewayReleaseHolder releaseHolder,
        RequestGateOptions gateOptions,
        ReleaseDispatchCache releaseCache,
        RuntimeExtensionRegistry extensions,
        IOcelotConfigurationActivation ocelotActivation,
        IServiceProvider services)
    {
        _subscriber = connectionMultiplexer.GetSubscriber();
        _database = connectionMultiplexer.GetDatabase();
        _writer = writer;
        _environment = environment;
        _logger = logger;
        _nodeName = configuration["Gateway:NodeName"] ?? "unknown";
        _releaseVerifier = releaseVerifier;
        _releaseHolder = releaseHolder;
        _gate = gateOptions.Gate;
        _drainTimeout = gateOptions.DrainTimeout;
        _releaseCache = releaseCache;
        _extensions = extensions;
        _ocelotActivation = ocelotActivation;
        _services = services;
        _ocelotAckTimeout = TimeSpan.FromSeconds(
            configuration.GetValue("Gateway:Activation:OcelotAcknowledgementTimeoutSeconds", 15));
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Both channels, because a rollback is how an operator says "go back to that
        // one" and a gateway that ignored it would keep serving the version they
        // just withdrew.
        await _subscriber.SubscribeAsync(RedisChannel.Literal(PublishedChannel), async (_, message) =>
            await HandleAsync(message.ToString(), stoppingToken));

        await _subscriber.SubscribeAsync(RedisChannel.Literal(RolledBackChannel), async (_, message) =>
            await HandleAsync(message.ToString(), stoppingToken));

        _logger.LogInformation(
            "Subscribed to {Published} and {RolledBack}", PublishedChannel, RolledBackChannel);

        // A gateway starting after a publication never sees the notification, so it
        // asks what is current. §19 puts the Current Published Version directly above
        // the Snapshot in the chain, which is exactly this.
        await LoadCurrentAsync(stoppingToken);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    /// <summary>
    /// Loads the snapshot a notification named, and writes it where Ocelot reads it.
    /// </summary>
    /// <remarks>
    /// The message is a notification, so it is parsed for its version and nothing else
    /// is taken from it. Everything here is guarded: this runs on a background
    /// subscription, and an exception escaping would stop the gateway rather than
    /// leave it serving the configuration it already has.
    /// </remarks>
    public async Task HandleAsync(string message, CancellationToken cancellationToken)
    {
        try
        {
            var publication = ReadPublication(message);

            if (publication is null)
            {
                _logger.LogWarning("Ignoring a notification with no usable version: {Message}", message);
                return;
            }

            if (!_environment.Matches(publication.Environment))
            {
                _logger.LogWarning(
                    "Notification published for environment {Environment} but this gateway serves {Served}; keeping the current configuration",
                    publication.Environment, _environment.KeySegment);
                return;
            }

            await LoadAsync(publication.Version, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not act on the notification; keeping the current configuration");
        }
    }

    /// <summary>
    /// Asks the control plane which version is current, and loads that.
    /// </summary>
    /// <remarks>
    /// Only the published version — never editable state. A gateway that started late
    /// has no notification to act on, and starting with the configuration that was
    /// published is what §19 requires; starting with whatever is being edited would be
    /// serving something no operator approved.
    /// <para>
    /// The current version is stored per environment. If the stored environment does
    /// not match this gateway's environment, the gateway refuses to start (403):
    /// serving a configuration for the wrong environment is the cross-environment leak
    /// this isolation exists to prevent.
    /// </para>
    /// </remarks>
    internal async Task LoadCurrentAsync(CancellationToken cancellationToken)
    {
        try
        {
            var current = await _database.StringGetAsync(_environment.RuntimeCurrentKey());

            if (current.IsNullOrEmpty)
            {
                _logger.LogInformation(
                    "No published version recorded for environment {Environment}; starting with the configuration on disk",
                    _environment.KeySegment);
                return;
            }

            var version = ReadVersion(current.ToString());
            var env = ReadEnvironment(current.ToString());

            if (version is null)
                return;

            if (!_environment.Matches(env))
            {
                _logger.LogError(
                    "Current published version is for environment {Env} but this gateway serves {Served}; refusing to start (403)",
                    env, _environment.KeySegment);
                throw new InvalidOperationException($"Environment mismatch: current version is for '{env}', this gateway serves '{_environment.KeySegment}'");
            }

            await LoadAsync(version, cancellationToken);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not read the current published version at startup");
            throw;
        }
    }

    /// <summary>
    /// Reads the environment out of <c>ocelot:runtime:current:{env}</c>.
    /// </summary>
    private static string? ReadEnvironment(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return null;

        try
        {
            using var parsed = JsonDocument.Parse(message);
            var root = parsed.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return null;

            return ReadProperty(root, "Environment", "environment");
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task LoadAsync(string version, CancellationToken cancellationToken)
    {
        var key = _environment.SnapshotKey(version);
        var stored = await _database.StringGetAsync(key);

        if (stored.IsNullOrEmpty)
        {
            _logger.LogWarning(
                "Notification named version {Version} but {Key} holds nothing; keeping the current configuration",
                version, key);
            await ReportActivationResultAsync(version, false, $"Snapshot {version} not found in Redis", cancellationToken);
            return;
        }

        var storedDocument = stored.ToString();
        var content = ReadContent(storedDocument);

        if (content is null)
        {
            _logger.LogError(
                "Snapshot {Version} has no readable content; keeping the current configuration", version);
            await ReportActivationResultAsync(version, false, $"Snapshot {version} has no readable content", cancellationToken);
            return;
        }

        // PE-05.05: the complete artifact set is verified before any active state
        // changes. The legacy top-level content alone is not a release.
        var artifacts = ReadArtifacts(storedDocument);
        if (artifacts is null)
        {
            _logger.LogError(
                "Snapshot {Version} carries no complete artifact set; keeping the current configuration", version);
            await ReportActivationResultAsync(version, false, $"Snapshot {version} carries no complete artifact set", cancellationToken);
            return;
        }

        var verification = _releaseVerifier.Verify(artifacts);
        if (!verification.IsValid || verification.Plan is null)
        {
            _logger.LogError(
                "Snapshot {Version} failed release verification; keeping the current configuration: {Diagnostics}",
                version, string.Join("; ", verification.Diagnostics));
            await ReportActivationResultAsync(
                version,
                false,
                $"Snapshot {version} failed release verification: {string.Join("; ", verification.Diagnostics)}",
                cancellationToken);
            return;
        }

        if (!string.Equals(content, artifacts.OcelotJson, StringComparison.Ordinal))
        {
            _logger.LogError(
                "Snapshot {Version} Ocelot content does not match its artifact; keeping the current configuration", version);
            await ReportActivationResultAsync(version, false, $"Snapshot {version} artifact mismatch", cancellationToken);
            return;
        }

        // Activation starts here: admission closes before any active state changes.
        var previousExecution = _releaseCache.Current;
        var previousRelease = previousExecution?.Release ?? _releaseHolder.Current;

        // Prepare the complete candidate execution before the Gate closes:
        // release + exact plan + its Gateway/Route dispatch chains.
        var candidateRelease = ActiveGatewayRelease.Create(version, content, verification.Plan);
        var candidateExecution = new ActiveReleaseExecution(
            candidateRelease,
            new PluginDispatchChainFactory(_services, _extensions.Middleware).Create(candidateRelease));

        // The exact document the writer puts on disk is what Ocelot loads, so the
        // acknowledgement compares against that rather than the raw Snapshot.
        var expectedOcelot = ParseOcelotFileConfiguration(
            OcelotConfigurationWriter.ToOcelotConfiguration(content) ?? string.Empty);
        if (expectedOcelot is null)
        {
            _logger.LogWarning(
                "Snapshot {Version} is not a readable Ocelot configuration; keeping the current one", version);
            await ReportActivationResultAsync(
                version, false, $"Snapshot {version} is not a readable Ocelot configuration", cancellationToken);
            return;
        }

        if (!await _gate.DrainAsync(_drainTimeout, cancellationToken))
        {
            _gate.Open();
            _logger.LogWarning(
                "Snapshot {Version} activation aborted: admitted requests did not drain within {Timeout}",
                version, _drainTimeout);
            await ReportActivationResultAsync(
                version,
                false,
                $"Snapshot {version} activation aborted: admitted requests did not drain within {_drainTimeout}",
                cancellationToken);
            return;
        }

        var activated = false;
        string? failure = null;
        string? previousFile = null;

        try
        {
            // Recovery needs the exact file that was active before the candidate,
            // including the first activation where no execution exists yet.
            previousFile = await TryReadCurrentFileAsync(cancellationToken);

            if (!await _writer.WriteAsync(content, cancellationToken))
            {
                throw new InvalidOperationException("Ocelot rejected the configuration");
            }

            // A file write is not activation: wait until Ocelot's own active
            // internal configuration is the candidate.
            if (!await _ocelotActivation.WaitForActiveConfigurationAsync(
                    expectedOcelot, _ocelotAckTimeout, cancellationToken))
            {
                throw new InvalidOperationException(
                    "Ocelot did not confirm the candidate configuration within the timeout");
            }

            // One atomic publication of the release and its exact dispatch chains.
            _releaseCache.Activate(candidateExecution);

            if (_releaseCache.Current is not { } current || !current.Equals(candidateExecution))
            {
                throw new InvalidOperationException("The active release could not be confirmed");
            }

            activated = true;
        }
        catch (Exception exception)
        {
            failure = exception.Message;

            var restored = await RestoreAsync(
                previousExecution, previousRelease, previousFile, cancellationToken);
            if (!restored)
            {
                // Never admit requests into a potentially inconsistent release.
                _logger.LogCritical(
                    "CRITICAL: activation of Snapshot {Version} failed ({Failure}) and the previous release could not be restored and confirmed. The Request Gate remains closed.",
                    version, failure);
                await ReportActivationResultAsync(
                    version,
                    false,
                    $"CRITICAL: activation failed ({failure}) and restoration failed; gate remains closed",
                    cancellationToken);
                return;
            }
        }

        _gate.Open();

        if (activated)
        {
            _logger.LogInformation("Loaded published snapshot {Version}", version);
            await ReportActivationResultAsync(version, true, null, cancellationToken);
        }
        else
        {
            _logger.LogWarning(
                "Snapshot {Version} could not be activated ({Failure}); the previous release was restored",
                version, failure);
            await ReportActivationResultAsync(
                version,
                false,
                $"Snapshot {version} activation failed ({failure}); previous release restored",
                cancellationToken);
        }
    }

    /// <summary>
    /// Restores the exact previous release: the Ocelot configuration first,
    /// confirmed by Ocelot, then the previous immutable execution with its
    /// original dispatch chains.
    /// </summary>
    private async Task<bool> RestoreAsync(
        ActiveReleaseExecution? previousExecution,
        ActiveGatewayRelease? previousRelease,
        string? previousFile,
        CancellationToken cancellationToken)
    {
        var release = previousExecution?.Release ?? previousRelease;

        // Without a previous release, the only state to restore is the file that
        // was active before the candidate was written.
        var restoreContent = release?.OcelotConfiguration ?? previousFile;
        if (restoreContent is null)
        {
            // No file existed before. A candidate may already have been written,
            // so restoration cannot be confirmed; fail closed.
            return false;
        }

        var expected = ParseOcelotFileConfiguration(
            OcelotConfigurationWriter.ToOcelotConfiguration(restoreContent) ?? string.Empty);
        if (expected is null ||
            !await _writer.WriteAsync(restoreContent, cancellationToken) ||
            !await _ocelotActivation.WaitForActiveConfigurationAsync(
                expected, _ocelotAckTimeout, cancellationToken))
        {
            return false;
        }

        if (previousExecution is not null)
        {
            // The exact immutable execution, never one rebuilt from the current
            // Catalog or from a freshly generated plan.
            _releaseCache.Activate(previousExecution);
            if (!Equals(_releaseCache.Current, previousExecution))
            {
                return false;
            }
        }

        if (release is not null && !Equals(_releaseHolder.Current, release))
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Reads the exact Ocelot file that is active before activation.
    /// </summary>
    private async Task<string?> TryReadCurrentFileAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(_writer.ConfigPath, cancellationToken);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    /// Parses the stored Snapshot content as Ocelot's file configuration. Ocelot
    /// itself uses Newtonsoft, so the comparison uses the same model.
    /// </summary>
    private static FileConfiguration? ParseOcelotFileConfiguration(string content)
    {
        try
        {
            return Newtonsoft.Json.JsonConvert.DeserializeObject<FileConfiguration>(content);
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return null;
        }
    }

    private async Task ReportActivationResultAsync(string version, bool success, string? error, CancellationToken cancellationToken)
    {
        try
        {
            // Read the actual GatewayId (GUID) from Redis registration key
            var registrationKey = $"ocelot:gateway:registration:{_environment.KeySegment}:{_nodeName}";
            var storedGatewayId = await _database.StringGetAsync(registrationKey);

            if (storedGatewayId.IsNullOrEmpty)
            {
                _logger.LogWarning("No gateway registration found for {NodeName} in {Environment}, cannot report activation result", _nodeName, _environment.KeySegment);
                return;
            }

            var gatewayId = storedGatewayId.ToString();

            var result = new
            {
                GatewayId = gatewayId,
                Version = version,
                Success = success,
                Error = error,
                Timestamp = DateTimeOffset.UtcNow
            };

            var json = JsonSerializer.Serialize(result);
            await _database.ListRightPushAsync(GatewayActivationResultsKey, json);
            _logger.LogInformation("Reported activation result for gateway {GatewayId}, version {Version}, success={Success}", gatewayId, version, success);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to report activation result for version {Version}", version);
        }
    }

    /// <summary>What a publication notification names.</summary>
    private sealed record Publication(string Version, string? Environment);

    /// <summary>
    /// Reads a publication out of a notification.
    /// </summary>
    /// <remarks>
    /// Both casings, because the control plane serialises <c>Version</c> while
    /// <c>ocelot:runtime:current</c> has been seen carrying it as <c>version</c>.
    /// Refusing to guess here would mean ignoring a valid publication.
    /// <para>
    /// The environment is read so it can be <em>refused</em>, not followed. This
    /// gateway loads only its own environment's snapshot; a notification naming
    /// another one is a publication this gateway must not act on.
    /// </para>
    /// </summary>
    private static Publication? ReadPublication(string message)
    {
        if (!TryReadObject(message, out var version, out var environment))
            return null;

        return new Publication(version!, environment);
    }

    /// <summary>
    /// Reads the version out of <c>ocelot:runtime:current</c>.
    /// </summary>
    /// <remarks>
    /// The control plane writes this key as a bare version (the publication
    /// handlers call <c>StringSet</c> with the number), while earlier deployments
    /// and some tests stored a JSON object. Both are read here: a gateway that
    /// ignored the bare form would start with the file on disk after every
    /// publication instead of the version it was told is current.
    /// </remarks>
    private static string? ReadVersion(string message)
    {
        if (TryReadObject(message, out var version, out _))
            return version;

        if (string.IsNullOrWhiteSpace(message))
            return null;

        var trimmed = message.Trim();

        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
            trimmed = trimmed[1..^1].Trim();

        return int.TryParse(trimmed, out _) ? trimmed : null;
    }

    /// <summary>
    /// Parses a message as a JSON object and pulls two properties out of it.
    /// </summary>
    /// <remarks>
    /// The properties are read inside the parse rather than the element handed back:
    /// a <see cref="JsonElement"/> outlives the document it belongs to only in the
    /// sense that using it afterwards reads freed memory.
    /// </remarks>
    private static bool TryReadObject(string message, out string? version, out string? environment)
    {
        version = null;
        environment = null;

        if (string.IsNullOrWhiteSpace(message))
            return false;

        try
        {
            using var parsed = JsonDocument.Parse(message);
            var root = parsed.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return false;

            version = ReadProperty(root, "Version", "version");
            environment = ReadProperty(root, "Environment", "environment");
            return version is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? ReadProperty(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!root.TryGetProperty(name, out var value))
                continue;

            var text = value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.ToString();

            if (!string.IsNullOrWhiteSpace(text))
                return text.Trim();
        }

        return null;
    }

    /// <summary>
    /// Reads the complete artifact set out of a stored Snapshot document.
    /// </summary>
    /// <returns>The artifacts, or null when the document carries no complete set.</returns>
    private static GatewayReleaseArtifacts? ReadArtifacts(string document)
    {
        try
        {
            using var parsed = JsonDocument.Parse(document);
            var root = parsed.RootElement;

            if (!root.TryGetProperty("artifacts", out var artifacts) ||
                artifacts.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var ocelot = ReadString(artifacts, "ocelotJson");
            var extensions = ReadString(artifacts, "extensionsJson");
            var manifest = ReadString(artifacts, "manifestJson");

            if (ocelot is null || extensions is null || manifest is null)
            {
                return null;
            }

            return new GatewayReleaseArtifacts
            {
                OcelotJson = ocelot,
                ExtensionsJson = extensions,
                ManifestJson = manifest,
                AggregateHash = ReadString(artifacts, "aggregateHash"),
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>
    /// Reads a snapshot's configuration out of its stored document.
    /// </summary>
    private static string? ReadContent(string document)
    {
        try
        {
            using var parsed = JsonDocument.Parse(document);
            var root = parsed.RootElement;

            return root.TryGetProperty("content", out var content)
                ? content.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
