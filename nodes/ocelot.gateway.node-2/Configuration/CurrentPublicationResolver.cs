using System.Text.Json;
using StackExchange.Redis;

namespace ocelot.gateway.node2.Configuration;

internal sealed record DesiredPublication(
    string PublicationId,
    string SnapshotId,
    string Environment,
    string Version);

internal sealed class CurrentPublicationResolver
{
    private readonly IDatabase _database;
    private readonly PublishedEnvironment _environment;

    public CurrentPublicationResolver(IDatabase database, PublishedEnvironment environment)
    {
        _database = database;
        _environment = environment;
    }

    public async Task<DesiredPublication?> ResolveAsync(CancellationToken cancellationToken = default)
    {
        var stored = await _database.StringGetAsync(_environment.RuntimeCurrentKey());
        if (stored.IsNullOrEmpty)
            return null;

        var raw = stored.ToString();
        await _database.KeyPersistAsync(_environment.RuntimeCurrentKey());
        var directId = ReadPublicationId(raw)
            ?? throw new InvalidOperationException(
                $"CurrentVersion '{raw}' is not a direct PublicationId. Version-only pointers are not migrated in this development line.");

        return await ReadPublicationAsync(directId);
    }

    private async Task<DesiredPublication> ReadPublicationAsync(string publicationId)
    {
        var publication = await TryReadPublicationAsync(publicationId)
            ?? throw new InvalidOperationException(
                $"CurrentVersion references Publication {publicationId}, which is not readable.");

        return publication;
    }

    private async Task<DesiredPublication?> TryReadPublicationAsync(string publicationId)
    {
        if (!Guid.TryParse(publicationId, out _))
            return null;

        var entries = await _database.HashGetAllAsync(_environment.PublicationKey(publicationId));
        if (entries.Length == 0)
            return null;

        var environment = Get(entries, "Environment");
        var snapshotId = Get(entries, "SnapshotId");
        var version = Get(entries, "SnapshotVersion");

        if (string.IsNullOrWhiteSpace(environment) ||
            string.IsNullOrWhiteSpace(snapshotId) ||
            string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        if (!string.Equals(environment, _environment.KeySegment, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Publication {publicationId} belongs to environment '{environment}' but this gateway serves '{_environment.KeySegment}'.");
        }

        return new DesiredPublication(publicationId, snapshotId, environment, version);
    }

    private static string? ReadPublicationId(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return null;

        var trimmed = message.Trim();
        if (Guid.TryParse(trimmed, out var direct))
            return direct.ToString();

        try
        {
            using var document = JsonDocument.Parse(trimmed);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var text = ReadProperty(root, "PublicationId", "publicationId");
            return Guid.TryParse(text, out var id) ? id.ToString() : null;
        }
        catch (JsonException)
        {
            return null;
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

    private static string Get(HashEntry[] entries, string name)
    {
        var entry = entries.FirstOrDefault(candidate => candidate.Name == name);
        return entry.Value.IsNullOrEmpty ? string.Empty : entry.Value.ToString();
    }
}
