using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public class RedisRuntimeInstanceRepository : RedisRepositoryBase, IRuntimeInstanceRepository
{
    private const string RuntimeInstancesIndexKey = "ocelot:index:runtimeinstances";

    private const string UpdateIfLockOwnedScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        redis.call('SET', KEYS[2], ARGV[2])
        redis.call('ZADD', KEYS[3], ARGV[3], ARGV[4])
        return 1
        """;

    public RedisRuntimeInstanceRepository(IConnectionMultiplexer connectionMultiplexer, IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<RuntimeInstance?> GetAsync(GatewayId gatewayId, CancellationToken cancellationToken = default)
    {
        var json = await StringGetAsync(RedisKeyHelper.RuntimeInstance(gatewayId));

        if (string.IsNullOrWhiteSpace(json))
            return null;

        // The instance record is a JSON string, not a hash. Reading it as a hash
        // found nothing — or threw WRONGTYPE — so no gateway was ever observed.
        var instance = Deserialize<InstanceDocument>(json);

        if (instance is null)
            return null;

        // What the runtime last reported lives on its own key, because it is the
        // runtime's to write and it carries no status: when it shared the instance
        // key, each beat replaced a recorded status with nothing and a gateway that
        // had just applied a configuration read back as disconnected. Records
        // written before the split have no heartbeat key, so the instance's own
        // timestamp stands in for them.
        var heartbeatJson = await StringGetAsync(RedisKeyHelper.RuntimeGatewayHeartbeat(gatewayId));
        var heartbeat = string.IsNullOrWhiteSpace(heartbeatJson)
            ? null
            : Deserialize<HeartbeatDocument>(heartbeatJson);

        // The runtime serialises with default (PascalCase) naming, while
        // RedisSerializer reads camelCase. Matching case-insensitively is what lets
        // the documents bind; anything stricter reads nothing at all.
        return RuntimeInstance.Reconstitute(
            gatewayId,
            instance.Name ?? gatewayId.Value.ToString(),
            RuntimeStatus.TryParse(instance.Status, out var status)
                ? status
                : RuntimeStatus.Disconnected,
            ParseTimestamp(heartbeat?.Timestamp ?? instance.Timestamp),
            ParseVersion(heartbeat?.Version ?? instance.Version),
            ParseNullableTimestamp(instance.LastSynchronized),
            ParseNullableTimestamp(instance.LastConfigApplied));
    }

    private static T? Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(
            json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

    private static DateTimeOffset ParseTimestamp(string? value) =>
        DateTimeOffset.TryParse(value, out var parsed) ? parsed : DateTimeOffset.UnixEpoch;

    private static DateTimeOffset? ParseNullableTimestamp(string? value) =>
        DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;

    private static SnapshotVersion? ParseVersion(string? value) =>
        int.TryParse(value, out var number) ? SnapshotVersion.From(number) : null;

    /// <summary>What the control plane recorded. Carries the status.</summary>
    private sealed record InstanceDocument(
        string? GatewayId,
        string? Name,
        string? Version,
        string? TargetVersion,
        string? Status,
        string? Timestamp,
        string? LastSynchronized,
        string? LastConfigApplied);

    /// <summary>What the runtime last reported. Carries no status — it cannot know one.</summary>
    private sealed record HeartbeatDocument(
        string? GatewayId,
        string? Version,
        string? Timestamp);

    public async Task<RuntimeInstance?> GetByGatewayIdAsync(GatewayId gatewayId, CancellationToken cancellationToken = default)
    {
        return await GetAsync(gatewayId, cancellationToken);
    }

    public async Task<List<RuntimeInstance>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var gatewayIds = await Database.SortedSetRangeByScoreAsync(
            RuntimeInstancesIndexKey,
            double.NegativeInfinity,
            double.PositiveInfinity,
            Exclude.None,
            Order.Descending);

        var instances = new List<RuntimeInstance>();

        foreach (var id in gatewayIds)
        {
            try
            {
                var gatewayId = GatewayId.From(Guid.Parse(id.ToString()));
                var instance = await GetAsync(gatewayId, cancellationToken);
                if (instance != null)
                    instances.Add(instance);
            }
            catch
            {
                // Skip invalid IDs
            }
        }

        return instances;
    }

    public async Task AddAsync(RuntimeInstance instance, CancellationToken cancellationToken = default)
    {
        // The instance record, on the key the control plane owns. The runtime writes
        // its heartbeat to a different key, so nothing here is overwritten by the
        // next beat.
        var key = RedisKeyHelper.RuntimeInstance(instance.GatewayId);
        await StringSetAsync(key, RedisSerializer.Serialize(ToDocument(instance)));
        await Database.SortedSetAddAsync(
            RuntimeInstancesIndexKey,
            instance.GatewayId.Value.ToString(),
            ToUnixTimestamp(instance.LastHeartbeat));
    }

    public async Task UpdateAsync(RuntimeInstance instance, CancellationToken cancellationToken = default)
    {
        await AddAsync(instance, cancellationToken);
    }

    public async Task<bool> UpdateIfLockOwnedAsync(
        RuntimeInstance instance,
        string lockKey,
        string lockId,
        CancellationToken cancellationToken = default)
    {
        var result = await Database.ScriptEvaluateAsync(
            UpdateIfLockOwnedScript,
            [
                lockKey,
                RedisKeyHelper.RuntimeInstance(instance.GatewayId),
                RuntimeInstancesIndexKey,
            ],
            [
                lockId,
                RedisSerializer.Serialize(ToDocument(instance)),
                ToUnixTimestamp(instance.LastHeartbeat),
                instance.GatewayId.Value.ToString(),
            ]);

        return (long)result == 1;
    }

    private static InstanceDocument ToDocument(RuntimeInstance instance) =>
        new(
            instance.GatewayId.Value.ToString(),
            instance.Name,
            instance.CurrentVersion?.Value.ToString(),
            instance.TargetVersion?.Value.ToString(),
            instance.Status.Value,
            instance.LastHeartbeat.ToString("O"),
            instance.LastSynchronized?.ToString("O"),
            instance.LastConfigApplied?.ToString("O"));

    public async Task DeleteAsync(GatewayId gatewayId, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.RuntimeInstance(gatewayId);
        await DeleteAsync(key);
        await Database.SortedSetRemoveAsync(RuntimeInstancesIndexKey, gatewayId.Value.ToString());
    }

    private static double ToUnixTimestamp(DateTimeOffset dateTime)
    {
        return dateTime.ToUnixTimeSeconds();
    }
}

public interface IRuntimeInstanceRepository
{
    Task<RuntimeInstance?> GetAsync(GatewayId gatewayId, CancellationToken cancellationToken = default);
    Task<RuntimeInstance?> GetByGatewayIdAsync(GatewayId gatewayId, CancellationToken cancellationToken = default);
    Task<List<RuntimeInstance>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(RuntimeInstance instance, CancellationToken cancellationToken = default);
    Task UpdateAsync(RuntimeInstance instance, CancellationToken cancellationToken = default);
    Task<bool> UpdateIfLockOwnedAsync(
        RuntimeInstance instance,
        string lockKey,
        string lockId,
        CancellationToken cancellationToken = default);
    Task DeleteAsync(GatewayId gatewayId, CancellationToken cancellationToken = default);
}
