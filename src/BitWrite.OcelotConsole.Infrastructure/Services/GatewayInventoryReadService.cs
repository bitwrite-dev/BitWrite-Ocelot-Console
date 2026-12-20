using System.Globalization;
using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Services;

/// <summary>
/// Reads Gateway-reported inventory from the Node-scoped Gateway session hash.
/// </summary>
public sealed class GatewayInventoryReadService : IGatewayInventoryReadService
{
    private static readonly TimeSpan StaleAfter =
        TimeSpan.FromSeconds(GatewayObservationPolicy.InventoryStaleAfterSeconds);

    private readonly IDatabase _database;
    private readonly IEnvironmentContext _environmentContext;

    public GatewayInventoryReadService(
        IConnectionMultiplexer connectionMultiplexer,
        IEnvironmentContext environmentContext)
    {
        ArgumentNullException.ThrowIfNull(connectionMultiplexer);
        ArgumentNullException.ThrowIfNull(environmentContext);
        _database = connectionMultiplexer.GetDatabase();
        _environmentContext = environmentContext;
    }

    public async Task<GatewayInventoryReadModel?> GetAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken)
    {
        var entries = await _database.HashGetAllAsync(
            RedisKeyHelper.Gateway(gatewayId));
        if (entries.Length == 0)
        {
            return null;
        }

        var fields = entries.ToDictionary(
            entry => entry.Name.ToString(),
            entry => entry.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        if (!fields.TryGetValue("Environment", out var storedEnvironment) ||
            string.IsNullOrWhiteSpace(storedEnvironment))
        {
            throw new InvalidOperationException(
                $"Gateway {gatewayId} has no Environment association.");
        }

        if (!string.Equals(
                storedEnvironment,
                _environmentContext.Current.Value,
                StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var lastHeartbeat = ParseTimestamp(Read(fields, "LastHeartbeat"));
        var acceptedAt = ParseUnixSeconds(Read(fields, "LastInventoryAcceptedAtUnixSeconds"));
        var collectedAt = ParseTimestamp(Read(fields, "LastInventoryCollectedAtUtc"));
        var latestObservation = acceptedAt ?? collectedAt ?? lastHeartbeat;
        var isStale = latestObservation is null ||
                      DateTimeOffset.UtcNow - latestObservation.Value > StaleAfter;
        var outcome = Read(fields, "LastCollectionOutcome");

        var accepted = ParseInventory(Read(fields, "LastAcceptedInventory"));
        var complete = ParseInventory(Read(fields, "LastCompleteInventory"));
        var effective = outcome == "Partial" && complete is not null
            ? Merge(complete, accepted)
            : accepted ?? complete;

        var acceptedProjection = GatewayInventoryProjection.TryParse(
            Read(fields, "LastInventoryProjection"),
            out var storedAccepted)
            ? storedAccepted
            : null;
        var completeProjection = GatewayInventoryProjection.TryParse(
            Read(fields, "LastCompleteInventoryProjection"),
            out var storedComplete)
            ? storedComplete
            : null;
        var releaseIdentityMismatch = HasConflictingReleaseIdentity(
            acceptedProjection,
            completeProjection);
        var effectiveProjection = outcome == "Partial" &&
                                  completeProjection is not null &&
                                  !releaseIdentityMismatch
            ? Merge(completeProjection, acceptedProjection)
            : acceptedProjection ?? completeProjection;

        return new GatewayInventoryReadModel(
            gatewayId,
            Read(fields, "ActiveSessionId") ?? string.Empty,
            Read(fields, "ProtocolMode") ?? "Legacy",
            outcome,
            ParseLong(Read(fields, "LastInventorySequence")),
            Read(fields, "LastReportId"),
            collectedAt,
            acceptedAt,
            lastHeartbeat,
            isStale,
            effectiveProjection?.EnvironmentId ?? effective?.EnvironmentId,
            effectiveProjection?.PublicationId ?? effective?.PublicationId,
            effectiveProjection?.SnapshotId ?? effective?.SnapshotId,
            effectiveProjection?.SnapshotVersion ?? effective?.SnapshotVersion,
            effectiveProjection?.Plugins
                .Select(plugin => new GatewayPluginObservation(
                    BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId.From(plugin.PluginId),
                    plugin.PackagePresence,
                    plugin.Registration,
                    plugin.Initialization,
                    plugin.Compatibility,
                    plugin.Health,
                    plugin.Active,
                    plugin.ActiveRouteKeys,
                    plugin.DiagnosticCodes))
                .ToArray() ?? effective?.Plugins ?? [],
            ParseJson(Read(fields, "LastAcceptedInventory")),
            ParseJson(Read(fields, "LastCompleteInventory")),
            ParseJson(Read(fields, "LastCollectionAttempt")),
            ReadDiagnosticCodes(ParseJson(Read(fields, "LastCollectionAttempt")))
                .Concat(releaseIdentityMismatch
                    ? ["gateway.inventory.release.identity.mismatch"]
                    : [])
                .ToArray());
    }

    private static bool HasConflictingReleaseIdentity(
        GatewayInventoryProjection? accepted,
        GatewayInventoryProjection? complete)
    {
        if (accepted is null || complete is null)
        {
            return false;
        }

        return Conflicts(accepted.EnvironmentId, complete.EnvironmentId) ||
               Conflicts(accepted.PublicationId, complete.PublicationId) ||
               Conflicts(accepted.SnapshotId, complete.SnapshotId);
    }

    private static bool Conflicts(string? accepted, string? complete) =>
        !string.IsNullOrWhiteSpace(accepted) &&
        !string.IsNullOrWhiteSpace(complete) &&
        !string.Equals(accepted, complete, StringComparison.OrdinalIgnoreCase);


    private static GatewayInventoryProjection? Merge(
        GatewayInventoryProjection complete,
        GatewayInventoryProjection? accepted)
    {
        if (accepted is null)
        {
            return complete;
        }

        var plugins = complete.Plugins.ToDictionary(
            plugin => plugin.PluginId,
            StringComparer.Ordinal);
        foreach (var plugin in accepted.Plugins)
        {
            plugins[plugin.PluginId] = plugin;
        }

        return accepted with
        {
            Plugins = plugins.Values.ToArray(),
            EnvironmentId = accepted.EnvironmentId ?? complete.EnvironmentId,
            PublicationId = accepted.PublicationId ?? complete.PublicationId,
            SnapshotId = accepted.SnapshotId ?? complete.SnapshotId,
            SnapshotVersion = accepted.SnapshotVersion ?? complete.SnapshotVersion,
        };
    }

    private static ParsedInventory? Merge(ParsedInventory complete, ParsedInventory? accepted)
    {
        if (accepted is null)
        {
            return complete;
        }

        var plugins = complete.Plugins.ToDictionary(
            plugin => plugin.PluginId.Value,
            StringComparer.Ordinal);
        foreach (var plugin in accepted.Plugins)
        {
            plugins[plugin.PluginId.Value] = plugin;
        }

        return accepted with
        {
            Plugins = plugins.Values.ToArray(),
            EnvironmentId = accepted.EnvironmentId ?? complete.EnvironmentId,
            PublicationId = accepted.PublicationId ?? complete.PublicationId,
            SnapshotId = accepted.SnapshotId ?? complete.SnapshotId,
            SnapshotVersion = accepted.SnapshotVersion ?? complete.SnapshotVersion,
        };
    }

    private static ParsedInventory? ParseInventory(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var plugins = new List<GatewayPluginObservation>();
            if (root.TryGetProperty("plugins", out var pluginArray) &&
                pluginArray.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in pluginArray.EnumerateArray())
                {
                    var pluginId = ReadString(entry, "pluginId");
                    if (string.IsNullOrWhiteSpace(pluginId))
                    {
                        continue;
                    }

                    BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId identity;
                    try
                    {
                        identity = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId.From(pluginId);
                    }
                    catch (Exception)
                    {
                        continue;
                    }

                    var installation = ReadString(entry, "installation");
                    plugins.Add(new GatewayPluginObservation(
                        identity,
                        installation == "HostDeclared" ? "Installed" : "Unknown",
                        ReadString(entry, "registration") ?? "Unknown",
                        ReadString(entry, "initialization") ?? "Unknown",
                        ReadString(entry, "compatibility") ?? "Unknown",
                        ReadString(entry, "health") ?? "Unknown",
                        ReadString(entry, "active") ?? "Unknown",
                        ReadStrings(entry, "activeRouteKeys"),
                        ReadDiagnosticCodes(entry)));
                }
            }

            return new ParsedInventory(
                ReadString(root, "environmentId"),
                ReadString(root, "publicationId"),
                ReadString(root, "snapshotId"),
                ReadString(root, "snapshotVersion"),
                plugins);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Read(IReadOnlyDictionary<string, string> fields, string name) =>
        fields.TryGetValue(name, out var value) && !string.IsNullOrEmpty(value)
            ? value
            : null;

    private static string? ReadString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => value.ToString(),
        };
    }

    private static IReadOnlyList<string> ReadStrings(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var values) ||
            values.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return values.EnumerateArray()
            .Where(value => value.ValueKind == JsonValueKind.String)
            .Select(value => value.GetString()!)
            .ToArray();
    }

    private static IReadOnlyList<string> ReadDiagnosticCodes(JsonElement? attempt)
    {
        if (attempt is not { } element)
        {
            return [];
        }

        if (!element.TryGetProperty("diagnostics", out var diagnostics) &&
            !element.TryGetProperty("diagnosticCodes", out diagnostics))
        {
            return [];
        }

        if (diagnostics.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return diagnostics.EnumerateArray()
            .Select(item => item.ValueKind == JsonValueKind.String
                ? item.GetString()
                : item.ValueKind == JsonValueKind.Object
                    ? ReadString(item, "code")
                    : null)
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code!)
            .ToArray();
    }

    private static DateTimeOffset? ParseTimestamp(string? value) =>
        DateTimeOffset.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out var parsed)
            ? parsed
            : null;

    private static DateTimeOffset? ParseUnixSeconds(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
        parsed > 0
            ? DateTimeOffset.FromUnixTimeSeconds(parsed)
            : null;

    private static long? ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static JsonElement? ParseJson(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return JsonDocument.Parse(value).RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record ParsedInventory(
        string? EnvironmentId,
        string? PublicationId,
        string? SnapshotId,
        string? SnapshotVersion,
        IReadOnlyList<GatewayPluginObservation> Plugins);
}
