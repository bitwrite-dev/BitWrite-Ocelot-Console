using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Services;

/// <summary>
/// Finds persisted references to a Plugin across all Environments in Redis.
/// </summary>
public sealed class RedisPluginReferenceInspector : IPluginReferenceInspector
{
    private readonly IConnectionMultiplexer _redis;

    public RedisPluginReferenceInspector(IConnectionMultiplexer redis)
    {
        _redis = redis;
    }

    public async Task<IReadOnlyList<PluginReferenceInfo>> InspectAsync(
        PluginId pluginId,
        CancellationToken cancellationToken = default)
    {
        var database = _redis.GetDatabase();
        var servers = _redis.GetEndPoints()
            .Select(endpoint => _redis.GetServer(endpoint))
            .Where(server => server.IsConnected)
            .ToArray();
        if (servers.Length == 0)
        {
            throw new InvalidOperationException(
                "Plugin reference inspection could not reach a Redis endpoint.");
        }

        var references = new Dictionary<string, PluginReferenceInfo>(StringComparer.Ordinal);

        foreach (var server in servers)
        {
            await foreach (var key in server.KeysAsync(pattern: "ocelot:snapshot:*:*", pageSize: 500))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = await database.StringGetAsync(key);
                if (document.IsNullOrEmpty)
                    continue;

                if (SnapshotReferencesPlugin(key.ToString(), document.ToString(), pluginId.Value))
                {
                    var parts = key.ToString().Split(':');
                    var snapshotState = SnapshotState(document.ToString());
                    Add(references, new PluginReferenceInfo(
                        "Snapshot",
                        parts.Length > 3 ? parts[3] : key.ToString(),
                        parts.Length > 2 ? parts[2] : null,
                        key.ToString(),
                        snapshotState));
                }
            }

            await foreach (var key in server.KeysAsync(pattern: "ocelot:plugin-activation:*", pageSize: 500))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var document = await database.StringGetAsync(key);
                if (document.IsNullOrEmpty)
                    continue;

                var environment = key.ToString()["ocelot:plugin-activation:".Length..];
                foreach (var location in ActivationReferences(document.ToString(), pluginId.Value))
                {
                    Add(references, new PluginReferenceInfo(
                        "ActivationProfile",
                        environment,
                        environment,
                        location));
                }
            }

            await InspectBindingsAsync(
                database,
                server,
                "ocelot:service:*:*",
                "ServiceBinding",
                pluginId.Value,
                references,
                cancellationToken);

            await InspectBindingsAsync(
                database,
                server,
                "ocelot:route:*:*",
                "RouteBinding",
                pluginId.Value,
                references,
                cancellationToken);
        }

        return references.Values.ToArray();
    }

    private static async Task InspectBindingsAsync(
        IDatabase database,
        IServer server,
        string pattern,
        string referenceType,
        string pluginId,
        Dictionary<string, PluginReferenceInfo> references,
        CancellationToken cancellationToken)
    {
        await foreach (var key in server.KeysAsync(pattern: pattern, pageSize: 500))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var bindings = await database.HashGetAsync(key, "PluginBindings");
            if (bindings.IsNullOrEmpty)
                continue;

            try
            {
                using var document = JsonDocument.Parse(bindings.ToString());
                if (document.RootElement.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var binding in document.RootElement.EnumerateArray())
                {
                    var id = ReadString(binding, "pluginId", "PluginId");
                    if (!string.Equals(id, pluginId, StringComparison.Ordinal))
                        continue;

                    var parts = key.ToString().Split(':');
                    var isDraftValue = await database.HashGetAsync(key, "IsDraft");
                    var isDraft = bool.TryParse(isDraftValue.ToString(), out var parsedDraft) && parsedDraft;
                    Add(references, new PluginReferenceInfo(
                        isDraft ? $"Draft{referenceType}" : referenceType,
                        parts.Length > 3 ? parts[3] : key.ToString(),
                        parts.Length > 2 ? parts[2] : null,
                        key.ToString(),
                        isDraft ? "Draft" : "Captured"));
                    break;
                }
            }
            catch (JsonException exception)
            {
                throw new InvalidDataException(
                    $"Gateway record '{key}' has malformed PluginBindings and cannot be proven free of references.",
                    exception);
            }
        }
    }

    private static string SnapshotState(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return ReadString(document.RootElement, "status", "Status") ?? "Unknown";
        }
        catch (JsonException)
        {
            return "Unknown";
        }
    }

    private static bool SnapshotReferencesPlugin(string key, string json, string pluginId)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (!document.RootElement.TryGetProperty("artifacts", out var artifacts))
                return false;

            var manifestJson = ReadString(artifacts, "manifestJson", "ManifestJson");
            if (string.IsNullOrWhiteSpace(manifestJson))
                return false;

            using var manifest = JsonDocument.Parse(manifestJson);
            return ManifestReferencesPlugin(manifest.RootElement, pluginId);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"Snapshot '{key}' could not be inspected for Plugin references.",
                exception);
        }
    }

    private static bool ManifestReferencesPlugin(JsonElement manifest, string pluginId)
    {
        if (!manifest.TryGetProperty("plugins", out var plugins) ||
            plugins.ValueKind != JsonValueKind.Array)
        {
            return false;
        }

        return plugins.EnumerateArray().Any(entry =>
            string.Equals(
                ReadString(entry, "pluginId", "PluginId"),
                pluginId,
                StringComparison.Ordinal));
    }

    private static IEnumerable<string> ActivationReferences(string json, string pluginId)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                "The Activation profile could not be inspected for Plugin references.",
                exception);
        }

        using (document)
        {
            var root = document.RootElement;

            foreach (var field in new[] { "globalBindings", "gatewayBindings" })
            {
                var bindings = ReadProperty(root, field);
                if (bindings is { ValueKind: JsonValueKind.Array })
                {
                    foreach (var binding in bindings.Value.EnumerateArray())
                    {
                        if (string.Equals(
                                ReadString(binding, "pluginId", "PluginId"),
                                pluginId,
                                StringComparison.Ordinal))
                        {
                            yield return field;
                        }
                    }
                }
            }

            foreach (var field in new[] { "gatewayPluginOrder", "serviceRoutePluginOrder" })
            {
                var order = ReadProperty(root, field);
                if (order is { ValueKind: JsonValueKind.Array } &&
                    order.Value.EnumerateArray().Any(value =>
                        string.Equals(value.ToString(), pluginId, StringComparison.Ordinal)))
                {
                    yield return field;
                }
            }

            var configurations = ReadProperty(root, "gatewayPluginConfigurations");
            if (configurations is { ValueKind: JsonValueKind.Object } &&
                configurations.Value.EnumerateObject().Any(property =>
                    string.Equals(property.Name, pluginId, StringComparison.Ordinal)))
            {
                yield return "gatewayPluginConfigurations";
            }
        }
    }

    private static JsonElement? ReadProperty(JsonElement root, string name)
    {
        foreach (var property in root.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }

        return null;
    }

    private static string? ReadString(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        foreach (var name in names)
        {
            if (element.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String)
            {
                return value.GetString();
            }
        }

        return null;
    }

    private static void Add(
        Dictionary<string, PluginReferenceInfo> references,
        PluginReferenceInfo reference)
    {
        references.TryAdd($"{reference.Type}:{reference.Id}:{reference.Environment}", reference);
    }
}
