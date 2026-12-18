using System.Globalization;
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
    private const string MigrateCurrentVersionScript = """
        local current = redis.call('GET', KEYS[1])
        if current == ARGV[1] then
          redis.call('SET', KEYS[1], ARGV[2])
          redis.call('PERSIST', KEYS[1])
          return 1
        end
        if current == ARGV[2] then
          redis.call('PERSIST', KEYS[1])
          return 2
        end
        return 0
        """;

    private readonly IDatabase _database;
    private readonly PublishedEnvironment _environment;

    public CurrentPublicationResolver(IDatabase database, PublishedEnvironment environment)
    {
        _database = database;
        _environment = environment;
    }

    public async Task<DesiredPublication?> ResolveAsync(CancellationToken cancellationToken = default)
    {
        var currentKey = _environment.RuntimeCurrentKey();
        var stored = await _database.StringGetAsync(currentKey);
        if (stored.IsNullOrEmpty)
            return null;

        var raw = stored.ToString().Trim();
        var directId = ReadPublicationId(raw);
        if (directId is not null)
        {
            await _database.KeyPersistAsync(currentKey);
            return await ReadPublicationAsync(directId);
        }

        return await MigrateVersionOnlyPointerAsync(raw, cancellationToken);
    }

    private async Task<DesiredPublication> MigrateVersionOnlyPointerAsync(
        string legacyVersion,
        CancellationToken cancellationToken)
    {
        if (!int.TryParse(legacyVersion, NumberStyles.None, CultureInfo.InvariantCulture, out var version) ||
            version <= 0)
        {
            throw new InvalidOperationException(
                $"CurrentVersion '{legacyVersion}' is not a direct PublicationId or a valid legacy Snapshot version.");
        }

        var snapshotDocument = await _database.StringGetAsync(_environment.SnapshotKey(legacyVersion));
        if (snapshotDocument.IsNullOrEmpty)
        {
            throw new InvalidOperationException(
                $"CurrentVersion '{legacyVersion}' cannot be migrated because its authoritative Snapshot record is missing.");
        }

        var snapshotId = ReadSnapshotId(snapshotDocument.ToString(), version);
        if (snapshotId is null)
        {
            throw new InvalidOperationException(
                $"CurrentVersion '{legacyVersion}' cannot be migrated because its Snapshot identity is missing or inconsistent.");
        }

        var uniquenessKey = $"ocelot:index:publication-snapshot:{_environment.KeySegment}:{snapshotId}";
        var claimedPublication = await _database.StringGetAsync(uniquenessKey);
        if (claimedPublication.IsNullOrEmpty || !Guid.TryParse(claimedPublication.ToString(), out var publicationGuid))
        {
            throw new InvalidOperationException(
                $"CurrentVersion '{legacyVersion}' cannot be migrated because no unique Publication association exists.");
        }

        var publicationId = publicationGuid.ToString();
        var publication = await ReadPublicationAsync(publicationId);
        var publicationStatus = await _database.HashGetAsync(
            _environment.PublicationKey(publicationId),
            "Status");
        if (!string.Equals(publicationStatus.ToString(), "Published", StringComparison.Ordinal) ||
            !string.Equals(publication.SnapshotId, snapshotId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(publication.Version, legacyVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"CurrentVersion '{legacyVersion}' cannot be migrated because the Publication association does not match the Snapshot.");
        }

        // Compare-and-set prevents a delayed migration from overwriting a newer
        // Publication selected concurrently by a publish or rollback operation.
        var migration = await _database.ScriptEvaluateAsync(
            MigrateCurrentVersionScript,
            [_environment.RuntimeCurrentKey()],
            [legacyVersion, publicationId]);

        if ((long)migration is 1 or 2)
            return publication;

        // Another writer may have completed the same migration or selected a
        // newer desired Publication. Only the exact value now stored is authoritative.
        var current = await _database.StringGetAsync(_environment.RuntimeCurrentKey());
        var concurrentPublicationId = current.IsNullOrEmpty ? null : ReadPublicationId(current.ToString());
        if (concurrentPublicationId is not null)
        {
            await _database.KeyPersistAsync(_environment.RuntimeCurrentKey());
            return await ReadPublicationAsync(concurrentPublicationId);
        }

        throw new InvalidOperationException(
            $"CurrentVersion changed while legacy Snapshot version '{legacyVersion}' was being migrated; activation is deferred until the authoritative pointer is readable.");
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

        var storedId = Get(entries, "Id");
        var environment = Get(entries, "Environment");
        var snapshotId = Get(entries, "SnapshotId");
        var version = Get(entries, "SnapshotVersion");

        if (!Guid.TryParse(storedId, out var storedGuid) ||
            !string.Equals(storedGuid.ToString(), publicationId, StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(environment) ||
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

    private static string? ReadSnapshotId(string snapshotDocument, int expectedVersion)
    {
        try
        {
            using var document = JsonDocument.Parse(snapshotDocument);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return null;

            var id = ReadProperty(root, "Id", "id", "SnapshotId", "snapshotId");
            var version = ReadProperty(root, "Version", "version");
            if (!Guid.TryParse(id, out var snapshotGuid) ||
                !int.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var storedVersion) ||
                storedVersion != expectedVersion)
            {
                return null;
            }

            return snapshotGuid.ToString();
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
