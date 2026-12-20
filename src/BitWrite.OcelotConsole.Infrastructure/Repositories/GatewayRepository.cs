using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;
// The Domain aggregate type shares its name with the Gateway SDK namespace.
using GatewayAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public class RedisGatewayRepository : RedisRepositoryBase, IGatewayRepository
{
    private const string AddGatewayScript = """
        local existing = redis.call('GET', KEYS[1])
        if existing and existing ~= ARGV[1] then return 0 end
        if redis.call('EXISTS', KEYS[2]) == 1 then
          local storedEnvironment = redis.call('HGET', KEYS[2], 'Environment')
          if not storedEnvironment then return -3 end
          if storedEnvironment ~= ARGV[2] then return -2 end
        end
        local incomingRetired = 'false'
        for index = 3, #ARGV, 2 do
          if ARGV[index] == 'IsDecommissioned' then incomingRetired = ARGV[index + 1] end
        end
        local storedRetired = redis.call('HGET', KEYS[2], 'IsDecommissioned')
        if storedRetired == 'true' and incomingRetired ~= 'true' then return -1 end
        redis.call('HSET', KEYS[2], unpack(ARGV, 3))
        redis.call('SADD', KEYS[3], ARGV[1])
        redis.call('SET', KEYS[1], ARGV[1])
        return 1
        """;

    public RedisGatewayRepository(IConnectionMultiplexer connectionMultiplexer, IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    /// <summary>
    /// A missing or unparseable timestamp falls back to the epoch rather than
    /// failing the read, since a gateway is still usable without one.
    /// </summary>
    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.TryParse(value, out var parsed)
            ? parsed
            : DateTimeOffset.UnixEpoch;

    private static DateTimeOffset? ParseNullableTimestamp(string value)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        return DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;
    }

    public async Task<GatewayAggregate?> GetAsync(GatewayId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Gateway(id);
        var entries = await GetHashAsync(key);

        if (entries.Length == 0)
            return null;

        // Reconstitute, not Register: Register mints a new id, which made this
        // read return a gateway under a different key than the one it was loaded
        // from. A subsequent write then created a second row and the next read
        // of the original key reported the gateway as missing.
        var statusEntry = GetEntry(entries, "Status");

        var environmentEntry = GetEntry(entries, "Environment");
        if (string.IsNullOrWhiteSpace(environmentEntry))
        {
            throw new InvalidOperationException(
                $"Gateway {id} has no Environment association and cannot be read.");
        }

        var environment = EnvironmentName.From(environmentEntry);
        if (environment != Environment)
        {
            return null;
        }

        return GatewayAggregate.Reconstitute(
            id,
            GetEntry(entries, "Name"),
            GetEntry(entries, "Description") is { Length: > 0 } storedDescription
                ? storedDescription
                : null,
            // A row written before the status existed, or one holding a value
            // this build no longer knows, reads as Disconnected rather than
            // failing the whole gateway.
            RuntimeStatus.TryParse(statusEntry, out var status) ? status : RuntimeStatus.Disconnected,
            environment,
            ParseTimestamp(GetEntry(entries, "CreatedAt")),
            ParseTimestamp(GetEntry(entries, "UpdatedAt")),
            ParseNullableTimestamp(GetEntry(entries, "LastHeartbeat")),
            string.Equals(GetEntry(entries, "IsDecommissioned"), "true", StringComparison.OrdinalIgnoreCase),
            ParseNullableTimestamp(GetEntry(entries, "DecommissionedAt")));
    }

    public async Task<List<GatewayAggregate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var gatewayIds = await SetMembersAsync(RedisKeyHelper.IndexGateways(Environment));
        var gateways = new List<GatewayAggregate>();

        foreach (var id in gatewayIds)
        {
            try
            {
                var gatewayId = GatewayId.From(id.ToString());
                var gateway = await GetAsync(gatewayId, cancellationToken);
                if (gateway != null)
                    gateways.Add(gateway);
            }
            catch
            {
                // Skip invalid IDs
            }
        }

        return gateways;
    }

    public async Task<GatewayAggregate?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        var gateways = await GetAllAsync(cancellationToken);
        return gateways.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    public async Task AddAsync(GatewayAggregate gateway, CancellationToken cancellationToken = default)
    {
        if (gateway.Environment != Environment)
        {
            throw new InvalidOperationException(
                $"Gateway {gateway.Id} belongs to environment '{gateway.Environment}' but the operation is for '{Environment}'.");
        }

        var key = RedisKeyHelper.Gateway(gateway.Id);
        var entries = new HashEntry[]
        {
            new("Id", gateway.Id.Value.ToString()),
            new("Name", gateway.Name),
            new("Description", gateway.Description ?? ""),
            new("Status", gateway.Status.Value),
            new("Environment", gateway.Environment.Value),
            new("CreatedAt", gateway.CreatedAt.ToString("O")),
            new("UpdatedAt", gateway.UpdatedAt.ToString("O")),
            gateway.LastHeartbeat.HasValue
                ? new("LastHeartbeat", gateway.LastHeartbeat.Value.ToString("O"))
                : new("LastHeartbeat", string.Empty),
            new("IsDecommissioned", gateway.IsDecommissioned.ToString().ToLowerInvariant()),
            new("DecommissionedAt", gateway.DecommissionedAt?.ToString("O") ?? string.Empty),
        };

        var arguments = new List<RedisValue>
        {
            gateway.Id.Value.ToString(),
            gateway.Environment.Value,
        };
        arguments.AddRange(entries.SelectMany(entry => new[] { entry.Name, entry.Value }));

        var added = await Database.ScriptEvaluateAsync(
            AddGatewayScript,
            [
                RedisKeyHelper.GatewayName(gateway.Environment, gateway.Name),
                key,
                RedisKeyHelper.IndexGateways(gateway.Environment),
            ],
            arguments.ToArray());

        switch ((long)added)
        {
            case 1:
                break;
            case 0:
                throw new InvalidOperationException(
                    $"Gateway name '{gateway.Name}' is already registered in environment '{gateway.Environment}'.");
            case -1:
                throw new InvalidOperationException(
                    $"Gateway {gateway.Id} has been decommissioned and cannot be reactivated by an update.");
            case -3:
                throw new InvalidOperationException(
                    $"Gateway {gateway.Id} has no Environment association and cannot be repaired by an ordinary update.");
            default:
                throw new InvalidOperationException(
                    $"Gateway {gateway.Id} belongs to another Environment.");
        }
    }

    public async Task UpdateAsync(GatewayAggregate gateway, CancellationToken cancellationToken = default)
    {
        await AddAsync(gateway, cancellationToken);
    }


}
