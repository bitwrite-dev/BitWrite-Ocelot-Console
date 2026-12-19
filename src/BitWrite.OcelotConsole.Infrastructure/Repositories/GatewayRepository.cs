using System.Text.Json;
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

        // A row written before the environment existed has no field for it, so it
        // reads as development. That is the honest answer: the gateway was created
        // before environments were a thing, and development is what it served.
        var environmentEntry = GetEntry(entries, "Environment");
        var environment = !string.IsNullOrEmpty(environmentEntry)
            ? EnvironmentName.From(environmentEntry)
            : EnvironmentName.From("development");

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
            ParsePluginConfigurations(GetEntry(entries, "PluginConfigurations")));
    }

    private static IReadOnlyDictionary<PluginId, string> ParsePluginConfigurations(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<PluginId, string>();

        var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
            ?? new Dictionary<string, string>();

        return stored
            .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
            .ToDictionary(pair => PluginId.From(pair.Key), pair => pair.Value);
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
            new(
                "PluginConfigurations",
                JsonSerializer.Serialize(gateway.PluginConfigurations.ToDictionary(
                    pair => pair.Key.Value,
                    pair => pair.Value))),
        };

        await SetHashAsync(key, entries);
        await SetAddAsync(
            RedisKeyHelper.IndexGateways(gateway.Environment),
            gateway.Id.Value.ToString());
    }

    public async Task UpdateAsync(GatewayAggregate gateway, CancellationToken cancellationToken = default)
    {
        await AddAsync(gateway, cancellationToken);
    }

    public async Task DeleteAsync(GatewayId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Gateway(id);
        await DeleteAsync(key);
        await SetRemoveAsync(RedisKeyHelper.IndexGateways(Environment), id.Value.ToString());
    }
}
