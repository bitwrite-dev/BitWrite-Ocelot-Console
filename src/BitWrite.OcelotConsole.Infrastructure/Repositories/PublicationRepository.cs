using System.Globalization;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Publication;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public class RedisPublicationRepository : RedisRepositoryBase, IPublicationRepository
{
    private const string AddUniqueScript = """
        local existing = redis.call('GET', KEYS[1])
        if existing then return existing end
        redis.call('HSET', KEYS[2], unpack(ARGV, 3))
        redis.call('ZADD', KEYS[3], ARGV[2], ARGV[1])
        redis.call('SET', KEYS[1], ARGV[1])
        return false
        """;

    private const string RegisterCurrentScript = """
        local existing = redis.call('GET', KEYS[1])
        if existing then return existing end
        redis.call('HSET', KEYS[2], unpack(ARGV, 3))
        redis.call('ZADD', KEYS[3], ARGV[2], ARGV[1])
        redis.call('SET', KEYS[1], ARGV[1])
        redis.call('SET', KEYS[4], ARGV[1])
        return false
        """;

    private const string UpdateIfLockOwnedScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        redis.call('HSET', KEYS[2], unpack(ARGV, 4))
        redis.call('ZADD', KEYS[3], ARGV[3], ARGV[2])
        return 1
        """;

    private const string RecoverCurrentScript = """
        local claimed = redis.call('GET', KEYS[1])
        if claimed ~= ARGV[1] then return 0 end
        local environment = redis.call('HGET', KEYS[2], 'Environment')
        local snapshot = redis.call('HGET', KEYS[2], 'SnapshotId')
        if environment ~= ARGV[2] or snapshot ~= ARGV[3] then return -1 end
        local status = redis.call('HGET', KEYS[2], 'Status')
        if status == 'Failed' or status == 'RolledBack' then return -2 end
        if status ~= 'Published' and status ~= 'Pending' then return -3 end
        local current = redis.call('GET', KEYS[3])
        if current == ARGV[1] then return 2 end
        redis.call('SET', KEYS[3], ARGV[1])
        if status == 'Pending' then
          redis.call('HSET', KEYS[2], 'Status', 'Published', 'CompletedAt', ARGV[4])
        end
        return 1
        """;

    public RedisPublicationRepository(IConnectionMultiplexer connectionMultiplexer, IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<Publication?> GetAsync(PublicationId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Publication(id);
        var entries = await GetHashAsync(key);

        if (entries.Length == 0)
            return null;

        // Reconstitute, not Start: the target gateways were never stored, and Start
        // refuses an empty list — which it is right to do when creating one and wrong
        // to do when reading one. The caller caught that refusal in a bare catch, so
        // every publication read from storage vanished and the overview page failed
        // with "Publication must have at least one target gateway".
        //
        // The id and the started-at time come from storage too, because Start mints
        // a new id and stamps the current time: reading a record would rewrite its
        // identity and its position in the history.
        var environment = GetEntry(entries, "Environment");
        var snapshotId = GetEntry(entries, "SnapshotId");
        var storedVersion = int.Parse(GetEntry(entries, "SnapshotVersion"));
        var completedAt = GetEntry(entries, "CompletedAt");
        var targetVersion = GetEntry(entries, "TargetVersion");

        var publication = Publication.Reconstitute(
            PublicationId.From(Guid.Parse(GetEntry(entries, "Id"))),
            SnapshotVersion.From(storedVersion),
            GetEntry(entries, "InitiatedBy"),
            DateTimeOffset.Parse(GetEntry(entries, "StartedAt"), CultureInfo.InvariantCulture),
            environment: string.IsNullOrWhiteSpace(environment)
                ? throw new InvalidOperationException(
                    $"Publication {GetEntry(entries, "Id")} has no EnvironmentId; data from earlier development versions is not migrated.")
                : Domain.ValueObjects.Configuration.EnvironmentName.From(environment),
            snapshotId: string.IsNullOrWhiteSpace(snapshotId)
                ? throw new InvalidOperationException(
                    $"Publication {GetEntry(entries, "Id")} has no SnapshotId; data from earlier development versions is not migrated.")
                : SnapshotId.From(snapshotId),
            status: PublicationStatus.From(GetEntry(entries, "Status")),
            completedAt: string.IsNullOrWhiteSpace(completedAt)
                ? null
                : DateTimeOffset.Parse(completedAt, CultureInfo.InvariantCulture),
            failureReason: GetEntry(entries, "FailureReason"),
            rolledBackToVersion: string.IsNullOrWhiteSpace(targetVersion)
                ? null
                : SnapshotVersion.From(int.Parse(targetVersion))
        );

        // Restore gateway states
        var gatewayStates = new Dictionary<Domain.ValueObjects.Identity.GatewayId, GatewayDeploymentState>();
        foreach (var entry in entries)
        {
            var fieldName = entry.Name.ToString();
            if (fieldName.StartsWith("gateway:"))
            {
                var gatewayIdStr = fieldName["gateway:".Length..];
                if (Guid.TryParse(gatewayIdStr, out var gatewayGuid))
                {
                    var gsJson = GetEntry(entries, fieldName);
                    try
                    {
                        using var doc = System.Text.Json.JsonDocument.Parse(gsJson);
                        var root = doc.RootElement;
                        var gs = new GatewayDeploymentState
                        {
                            GatewayId = Domain.ValueObjects.Identity.GatewayId.From(gatewayGuid),
                            Status = root.TryGetProperty("Status", out var statusEl) ? statusEl.GetString() ?? "Pending" : "Pending",
                            ReceivedAt = root.TryGetProperty("ReceivedAt", out var ra) && ra.ValueKind != System.Text.Json.JsonValueKind.Null ? ra.GetDateTimeOffset() : null,
                            ValidatedAt = root.TryGetProperty("ValidatedAt", out var va) && va.ValueKind != System.Text.Json.JsonValueKind.Null ? va.GetDateTimeOffset() : null,
                            AppliedAt = root.TryGetProperty("AppliedAt", out var aa) && aa.ValueKind != System.Text.Json.JsonValueKind.Null ? aa.GetDateTimeOffset() : null,
                            HealthyAt = root.TryGetProperty("HealthyAt", out var ha) && ha.ValueKind != System.Text.Json.JsonValueKind.Null ? ha.GetDateTimeOffset() : null,
                            FailedAt = root.TryGetProperty("FailedAt", out var fa) && fa.ValueKind != System.Text.Json.JsonValueKind.Null ? fa.GetDateTimeOffset() : null,
                            IsValid = root.TryGetProperty("IsValid", out var iv) && iv.ValueKind != System.Text.Json.JsonValueKind.Null ? iv.GetBoolean() : null,
                            FailureReason = root.TryGetProperty("FailureReason", out var fr) && fr.ValueKind != System.Text.Json.JsonValueKind.Null ? fr.GetString() : null
                        };
                        gatewayStates[Domain.ValueObjects.Identity.GatewayId.From(gatewayGuid)] = gs;
                    }
                    catch { }
                }
            }
        }
        // Use reflection to set gateway states
        var field = typeof(Publication).GetField("_gatewayStates", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        if (field != null)
        {
            var dict = field.GetValue(publication) as System.Collections.IDictionary;
            if (dict != null)
            {
                foreach (var kv in gatewayStates)
                    dict[kv.Key] = kv.Value;
            }
        }

        return publication;
    }

    public async Task<Publication?> GetLatestAsync(CancellationToken cancellationToken = default)
    {
        var latestId = await Database.SortedSetRangeByScoreAsync(
            RedisKeyHelper.IndexPublications(Environment),
            double.NegativeInfinity,
            double.PositiveInfinity,
            Exclude.None,
            Order.Descending,
            0,
            1);

        if (latestId.Length == 0)
            return null;

        var id = PublicationId.From(Guid.Parse(latestId[0].ToString()));
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>
    /// Whether any publication has ever been addressed to this gateway.
    /// </summary>
    /// <remarks>
    /// Every publication is read, because "ever" is what matters: a gateway that
    /// was targeted once has history pointing at it even if a later publication
    /// left it out. A read that throws is treated as "no history" would be the
    /// dangerous direction, so a failure stops the answer rather than defaulting.
    /// </remarks>
    public async Task<bool> HasGatewayBeenPublishedToAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken = default)
    {
        var publications = await GetAllAsync(cancellationToken);
        return publications.Any(publication => publication.GatewayStates.ContainsKey(gatewayId));
    }

    public async Task<List<Publication>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var publicationIds = await Database.SortedSetRangeByScoreAsync(
            RedisKeyHelper.IndexPublications(Environment),
            double.NegativeInfinity,
            double.PositiveInfinity,
            Exclude.None,
            Order.Descending);

        var publications = new List<Publication>();

        foreach (var id in publicationIds)
        {
            try
            {
                var publicationId = PublicationId.From(Guid.Parse(id.ToString()));
                var publication = await GetAsync(publicationId, cancellationToken);
                if (publication != null)
                    publications.Add(publication);
            }
            catch (Exception ex)
            {
                // A publication that cannot be restored must not disappear silently:
                // the list would report fewer than the index holds and nothing would
                // say why. Surfaced as a fault, so the read fails loudly.
                throw new InvalidOperationException(
                    $"Publication {id} could not be restored", ex);
            }
        }

        return publications;
    }

    public async Task AddAsync(Publication publication, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Publication(publication.Id);
        var entries = new HashEntry[]
        {
            new("Id", publication.Id.Value.ToString()),
            new("Environment", publication.Environment.Value),
            new("SnapshotId", publication.SnapshotId.Value.ToString()),
            new("SnapshotVersion", publication.SnapshotVersion.Value.ToString()),
            new("Status", publication.Status.Value),
            new("InitiatedBy", publication.InitiatedBy),
            new("StartedAt", publication.StartedAt.ToString("O")),
            new("CompletedAt", publication.CompletedAt?.ToString("O") ?? ""),
            new("FailureReason", publication.FailureReason ?? ""),
            new("TargetVersion", publication.RolledBackToVersion?.Value.ToString() ?? ""),
        };

        await SetHashAsync(key, entries);
        await Database.SortedSetAddAsync(
            RedisKeyHelper.IndexPublications(Environment),
            publication.Id.Value.ToString(),
            ToUnixTimestamp(publication.StartedAt));

        // Store gateway states
        foreach (var kvp in publication.GatewayStates)
        {
            await Database.HashSetAsync(key, $"gateway:{kvp.Key.Value}", System.Text.Json.JsonSerializer.Serialize(kvp.Value));
        }
    }

    public async Task<PublicationId?> TryAddAsync(
        Publication publication,
        CancellationToken cancellationToken = default)
    {
        if (publication.Environment != Environment)
        {
            throw new InvalidOperationException(
                $"Publication belongs to environment '{publication.Environment}' but the operation is for '{Environment}'.");
        }

        var arguments = RegistrationArguments(publication);
        var result = await Database.ScriptEvaluateAsync(
            AddUniqueScript,
            [
                RedisKeyHelper.PublicationSnapshotUniqueness(Environment, publication.SnapshotId),
                RedisKeyHelper.Publication(publication.Id),
                RedisKeyHelper.IndexPublications(Environment),
            ],
            arguments.ToArray());

        return result.IsNull ? null : PublicationId.From(result.ToString());
    }

    public async Task<PublicationRegistrationResult> RegisterCurrentAsync(
        Publication publication,
        CancellationToken cancellationToken = default)
    {
        if (publication.Environment != Environment)
        {
            throw new InvalidOperationException(
                $"Publication belongs to environment '{publication.Environment}' but the operation is for '{Environment}'.");
        }

        if (publication.Status != PublicationStatus.Published)
        {
            throw new InvalidOperationException(
                "Only a successfully published Publication can become CurrentVersion.");
        }

        var arguments = RegistrationArguments(publication);
        var result = await Database.ScriptEvaluateAsync(
            RegisterCurrentScript,
            [
                RedisKeyHelper.PublicationSnapshotUniqueness(Environment, publication.SnapshotId),
                RedisKeyHelper.Publication(publication.Id),
                RedisKeyHelper.IndexPublications(Environment),
                RedisKeyHelper.RuntimeCurrent(Environment),
            ],
            arguments.ToArray());

        return result.IsNull
            ? new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Registered,
                publication.Id)
            : new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                PublicationId.From(result.ToString()),
                "The Environment and Snapshot already have a Publication.");
    }

    public async Task<PublicationRegistrationResult> RecoverCurrentAsync(
        PublicationId publicationId,
        EnvironmentName environment,
        SnapshotId snapshotId,
        CancellationToken cancellationToken = default)
    {
        if (environment != Environment)
        {
            return new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                publicationId,
                $"Recovery was requested for environment '{environment}' from '{Environment}'.");
        }

        var result = await Database.ScriptEvaluateAsync(
            RecoverCurrentScript,
            [
                RedisKeyHelper.PublicationSnapshotUniqueness(environment, snapshotId),
                RedisKeyHelper.Publication(publicationId),
                RedisKeyHelper.RuntimeCurrent(environment),
            ],
            [
                publicationId.Value.ToString(),
                environment.Value,
                snapshotId.Value.ToString(),
                DateTimeOffset.UtcNow.ToString("O"),
            ]);

        return (long)result switch
        {
            1 => new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Recovered,
                publicationId),
            2 => new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                publicationId,
                "The Publication is already CurrentVersion."),
            0 => new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                publicationId,
                "The uniqueness claim is no longer owned by this Publication."),
            -1 => new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                publicationId,
                "The uniqueness claim does not match the Publication's Environment and Snapshot."),
            -2 => new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                publicationId,
                "The Publication is in a terminal non-published state."),
            _ => new PublicationRegistrationResult(
                PublicationRegistrationOutcome.Conflict,
                publicationId,
                "The Publication status cannot be recovered automatically."),
        };
    }

    public async Task<bool> UpdateIfLockOwnedAsync(
        Publication publication,
        string lockKey,
        string lockId,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<RedisValue> { lockId };
        arguments.AddRange(RegistrationArguments(publication));

        var result = await Database.ScriptEvaluateAsync(
            UpdateIfLockOwnedScript,
            [
                lockKey,
                RedisKeyHelper.Publication(publication.Id),
                RedisKeyHelper.IndexPublications(Environment),
            ],
            arguments.ToArray());

        return (long)result == 1;
    }

    private static List<RedisValue> RegistrationArguments(Publication publication)
    {
        var arguments = new List<RedisValue>
        {
            publication.Id.Value.ToString(),
            ToUnixTimestamp(publication.StartedAt),
            "Id", publication.Id.Value.ToString(),
            "Environment", publication.Environment.Value,
            "SnapshotId", publication.SnapshotId.Value.ToString(),
            "SnapshotVersion", publication.SnapshotVersion.Value.ToString(),
            "Status", publication.Status.Value,
            "InitiatedBy", publication.InitiatedBy,
            "StartedAt", publication.StartedAt.ToString("O"),
            "CompletedAt", publication.CompletedAt?.ToString("O") ?? "",
            "FailureReason", publication.FailureReason ?? "",
            "TargetVersion", publication.RolledBackToVersion?.Value.ToString() ?? "",
        };

        foreach (var gatewayState in publication.GatewayStates)
        {
            arguments.Add($"gateway:{gatewayState.Key.Value}");
            arguments.Add(System.Text.Json.JsonSerializer.Serialize(gatewayState.Value));
        }

        return arguments;
    }

    public async Task UpdateAsync(Publication publication, CancellationToken cancellationToken = default)
    {
        await AddAsync(publication, cancellationToken);
    }

    private static double ToUnixTimestamp(DateTimeOffset dateTime)
    {
        return dateTime.ToUnixTimeSeconds();
    }
}
