using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public class RedisSnapshotRepository : RedisRepositoryBase, ISnapshotRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private const string AddFencedScript = """
        local function keyType(key)
          local result = redis.call('TYPE', key)
          return result['ok']
        end
        local function validCounter(value)
          if not value then return true end
          if string.match(value, '^%d+$') == nil then return false end
          if string.len(value) > 1 and string.sub(value, 1, 1) == '0' then return false end
          if string.len(value) > 19 then return false end
          if string.len(value) == 19 and value >= '9223372036854775807' then return false end
          return true
        end
        if keyType(KEYS[1]) ~= 'none' and keyType(KEYS[1]) ~= 'string' then return -7 end
        if keyType(KEYS[2]) ~= 'none' and keyType(KEYS[2]) ~= 'zset' then return -7 end
        if keyType(KEYS[3]) ~= 'none' and keyType(KEYS[3]) ~= 'string' then return -7 end
        local rawRevision = redis.call('GET', KEYS[3])
        if not validCounter(rawRevision) then return -6 end
        local currentRevision = 0
        if rawRevision then currentRevision = tonumber(rawRevision) end
        if currentRevision ~= tonumber(ARGV[2]) then return -8 end
        local count = tonumber(ARGV[1])
        for i = 1, count do
          local lockKey = KEYS[3 + i * 2 - 1]
          local registrationKey = KEYS[3 + i * 2]
          local token = ARGV[3 + (i - 1) * 3]
          local incarnation = ARGV[4 + (i - 1) * 3]
          local registrationRevision = ARGV[5 + (i - 1) * 3]
          if keyType(lockKey) ~= 'none' and keyType(lockKey) ~= 'string' then return -7 end
          if keyType(registrationKey) ~= 'hash' then return -7 end
          if redis.call('GET', lockKey) ~= token then return -3 end
          local currentIncarnation = redis.call('HGET', registrationKey, 'RegistrationIncarnation')
          local currentRegistrationRevision = redis.call('HGET', registrationKey, 'RegistrationRevision')
          if not currentIncarnation or currentIncarnation ~= incarnation then return -4 end
          if not currentRegistrationRevision or currentRegistrationRevision ~= registrationRevision then return -5 end
        end
        local payload = 2 + count * 3
        redis.call('SET', KEYS[1], ARGV[payload + 1])
        redis.call('ZADD', KEYS[2], ARGV[payload + 2], ARGV[payload + 3])
        redis.call('INCR', KEYS[3])
        return 1
        """;

    private const string UpdateMetadataScript = """
        local function keyType(key)
          local result = redis.call('TYPE', key)
          return result['ok']
        end
        if keyType(KEYS[1]) ~= 'string' then return -7 end
        local raw = redis.call('GET', KEYS[1])
        if not raw then return 0 end
        local ok, document = pcall(cjson.decode, raw)
        if not ok then return -2 end
        if document.id ~= ARGV[1] then return 0 end
        local metadataRevision = tonumber(document.metadataRevision or 1)
        if metadataRevision ~= tonumber(ARGV[2]) then return 0 end
        if document.status ~= ARGV[3] then return 0 end
        local aggregateHash = ''
        if document.artifacts and document.artifacts.aggregateHash then
          aggregateHash = document.artifacts.aggregateHash
        end
        if aggregateHash ~= ARGV[4] then return 0 end
        redis.call('SET', KEYS[1], ARGV[5])
        return 1
        """;

    public RedisSnapshotRepository(IConnectionMultiplexer connectionMultiplexer, IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<Snapshot?> GetAsync(SnapshotVersion version, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Snapshot(version, Environment);
        var json = await StringGetAsync(key);

        if (string.IsNullOrWhiteSpace(json))
            return null;

        var document = JsonSerializer.Deserialize<SnapshotDocument>(json, JsonOptions);
        if (document == null)
            return null;

        return Snapshot.Reconstitute(
            document.Content,
            ConfigurationHash.FromString(document.Hash),
            SnapshotVersion.From(document.Version),
            SnapshotStatus.From(document.Status),
            document.CreatedBy,
            document.CreatedAt,
            document.PublishedAt,
            document.ArchivedAt,
            document.ValidationResults
                .Select(result => new ValidationResult
                {
                    Rule = result.Rule,
                    IsValid = result.IsValid,
                    Message = result.Message,
                })
                .ToList(),
            document.Artifacts is null
                ? null
                : ReadArtifacts(document.Artifacts),
            string.IsNullOrWhiteSpace(document.Id)
                ? throw new InvalidOperationException(
                    $"Snapshot {document.Version} in environment {Environment.Value} has no SnapshotId; data from earlier development versions is not migrated.")
                : SnapshotId.From(document.Id),
            document.MetadataRevision == 0 ? 1 : document.MetadataRevision);
    }

    public async Task<Snapshot?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        var versions = await SortedSetRangeByScoreAsync(RedisKeyHelper.IndexSnapshots(Environment), double.NegativeInfinity, double.PositiveInfinity);

        if (versions.Length > 0)
        {
            var maxVersion = versions.Max(v => int.Parse(v.ToString()));
            return await GetAsync(SnapshotVersion.From(maxVersion), cancellationToken);
        }

        return null;
    }

    public async Task<List<Snapshot>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var versions = await SortedSetRangeByScoreAsync(RedisKeyHelper.IndexSnapshots(Environment), take: 100);
        var snapshots = new List<Snapshot>();

        foreach (var v in versions)
        {
            if (int.TryParse(v.ToString(), out var versionInt))
            {
                var snapshot = await GetAsync(SnapshotVersion.From(versionInt), cancellationToken);
                if (snapshot != null)
                    snapshots.Add(snapshot);
            }
        }

        return snapshots;
    }

    public async Task AddAsync(Snapshot snapshot, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Snapshot(snapshot.Version, Environment);
        var document = ToDocument(snapshot);

        await StringSetAsync(key, JsonSerializer.Serialize(document, JsonOptions));
        await SortedSetAddAsync(RedisKeyHelper.IndexSnapshots(Environment), snapshot.Version.Value.ToString(), snapshot.Version.Value);
    }

    public async Task AddFencedAsync(
        Snapshot snapshot,
        FencedPluginWrite fence,
        CancellationToken cancellationToken = default)
    {
        if (fence.PluginIds.Count != fence.LockTokens.Count ||
            fence.PluginIds.Count != fence.Incarnations.Count ||
            fence.PluginIds.Count != fence.RegistrationRevisions.Count)
        {
            throw new DomainException(
                "Snapshot Plugin fencing data is inconsistent.",
                "PLUGIN_INVALID_PRECONDITION");
        }

        var keys = new List<RedisKey>
        {
            RedisKeyHelper.Snapshot(snapshot.Version, Environment),
            RedisKeyHelper.IndexSnapshots(Environment),
            ConfigurationRevisionKey,
        };
        foreach (var pluginId in fence.PluginIds)
        {
            keys.Add(RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId.Value}"));
            keys.Add(RedisKeyHelper.Plugin(pluginId));
        }

        var arguments = new List<RedisValue>
        {
            fence.PluginIds.Count,
            fence.ExpectedConfigurationRevision,
        };
        for (var index = 0; index < fence.PluginIds.Count; index++)
        {
            arguments.Add(fence.LockTokens[index]);
            arguments.Add(fence.Incarnations[index]);
            arguments.Add(fence.RegistrationRevisions[index]);
        }

        arguments.Add(JsonSerializer.Serialize(ToDocument(snapshot), JsonOptions));
        arguments.Add(snapshot.Version.Value);
        arguments.Add(snapshot.Version.Value.ToString());

        var result = await Database.ScriptEvaluateAsync(
            AddFencedScript,
            keys.ToArray(),
            arguments.ToArray());

        switch ((long)result)
        {
            case 1:
                return;
            case -3:
                throw new DomainException(
                    "The Plugin fencing token is no longer current.",
                    "PLUGIN_FENCED_OUT");
            case -4:
                throw new DomainException(
                    "The Plugin registration incarnation is no longer current.",
                    "PLUGIN_INCARNATION_CONFLICT");
            case -5:
                throw new DomainException(
                    "The Plugin registration revision is no longer current.",
                    "PLUGIN_REVISION_CONFLICT");
            case -6:
                throw new DomainException(
                    "The Environment configuration revision is not a valid incrementable Redis integer.",
                    "PLUGIN_REGISTRATION_COUNTER_INVALID");
            case -7:
                throw new DomainException(
                    "Snapshot storage contains an invalid key type.",
                    "SNAPSHOT_INVALID_STATE");
            case -8:
                throw new DomainException(
                    "The Environment configuration revision is no longer current.",
                    "PLUGIN_REVISION_CONFLICT");
            default:
                throw new DomainException(
                    "The Snapshot could not be persisted.",
                    "SNAPSHOT_PERSISTENCE_FAILED");
        }
    }

    public async Task<long> GetConfigurationRevisionAsync(CancellationToken cancellationToken = default)
    {
        var revision = await base.GetConfigurationRevisionAsync();
        return revision.Value;
    }

    public async Task<bool> UpdateMetadataAsync(
        Snapshot snapshot,
        long expectedMetadataRevision,
        string expectedStatus,
        string? expectedArtifactAggregateHash,
        CancellationToken cancellationToken = default)
    {
        var result = await Database.ScriptEvaluateAsync(
            UpdateMetadataScript,
            [RedisKeyHelper.Snapshot(snapshot.Version, Environment)],
            [
                snapshot.Id.Value.ToString(),
                expectedMetadataRevision,
                expectedStatus,
                expectedArtifactAggregateHash ?? string.Empty,
                JsonSerializer.Serialize(ToDocument(snapshot), JsonOptions),
            ]);

        return (long)result switch
        {
            1 => true,
            0 => false,
            -2 => throw new DomainException(
                "The stored Snapshot document is not readable.",
                "SNAPSHOT_INVALID_STATE"),
            -7 => throw new DomainException(
                "Snapshot storage contains an invalid key type.",
                "SNAPSHOT_INVALID_STATE"),
            _ => throw new DomainException(
                "The Snapshot metadata could not be updated.",
                "SNAPSHOT_PERSISTENCE_FAILED"),
        };
    }

    public async Task UpdateAsync(Snapshot snapshot, CancellationToken cancellationToken = default)
    {
        await AddAsync(snapshot, cancellationToken);
    }

    private static SnapshotDocument ToDocument(Snapshot snapshot) =>
        new()
        {
            Id = snapshot.Id.Value.ToString(),
            Version = snapshot.Version.Value,
            Hash = snapshot.Hash.Value,
            Content = snapshot.Content,
            Status = snapshot.Status.Value,
            CreatedBy = snapshot.CreatedBy,
            CreatedAt = snapshot.CreatedAt,
            PublishedAt = snapshot.PublishedAt,
            ArchivedAt = snapshot.ArchivedAt,
            MetadataRevision = snapshot.MetadataRevision,
            Artifacts = snapshot.Artifacts is null
                ? null
                : new SnapshotArtifactsDocument
                {
                    FormatVersion = snapshot.Artifacts.FormatVersion,
                    OcelotJson = snapshot.Artifacts.OcelotJson.Content,
                    ExtensionsJson = snapshot.Artifacts.ExtensionsJson.Content,
                    ManifestJson = snapshot.Artifacts.ManifestJson.Content,
                    AggregateHash = snapshot.Artifacts.AggregateHash.Value,
                },
            ValidationResults = snapshot.ValidationResults
                .Select(result => new SnapshotValidationResultDocument
                {
                    Rule = result.Rule,
                    IsValid = result.IsValid,
                    Message = result.Message,
                })
                .ToList(),
        };

    private sealed class SnapshotDocument
    {
        public string Id { get; set; } = string.Empty;
        public int Version { get; set; }
        public string Hash { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string CreatedBy { get; set; } = string.Empty;
        public DateTimeOffset CreatedAt { get; set; }
        public DateTimeOffset? PublishedAt { get; set; }
        public DateTimeOffset? ArchivedAt { get; set; }
        public long MetadataRevision { get; set; } = 1;
        /// <summary>
        /// The rules run when the snapshot was sealed. Absent on documents written
        /// before this field existed, which deserializes as an empty list.
        /// </summary>
        public SnapshotArtifactsDocument? Artifacts { get; set; }

        public List<SnapshotValidationResultDocument> ValidationResults { get; set; } = new();
    }

    private sealed class SnapshotArtifactsDocument
    {
        public int FormatVersion { get; set; }
        public string OcelotJson { get; set; } = string.Empty;
        public string ExtensionsJson { get; set; } = string.Empty;
        public string ManifestJson { get; set; } = string.Empty;
        public string? AggregateHash { get; set; }
    }

    /// <summary>
    /// Rebuilds and verifies a stored artifact set.
    /// </summary>
    /// <remarks>
    /// The artifact hashes are recomputed from content; the persisted aggregate
    /// hash is the independent value that detects tampering with any artifact.
    /// </remarks>
    private static SnapshotArtifactSet ReadArtifacts(SnapshotArtifactsDocument document)
    {
        var artifacts = SnapshotArtifactSet.Create(
            document.FormatVersion,
            document.OcelotJson,
            document.ExtensionsJson,
            document.ManifestJson);

        if (!string.IsNullOrWhiteSpace(document.AggregateHash) &&
            !artifacts.VerifyAggregateHash(
                BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.ConfigurationHash
                    .FromString(document.AggregateHash)))
        {
            throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "Snapshot artifact integrity verification failed: the stored aggregate hash " +
                "does not match the stored artifacts.",
                "SNAPSHOT_ARTIFACT_INTEGRITY_FAILED");
        }

        return artifacts;
    }

    private sealed class SnapshotValidationResultDocument
    {
        public string Rule { get; set; } = string.Empty;
        public bool IsValid { get; set; }
        public string? Message { get; set; }
    }
}
