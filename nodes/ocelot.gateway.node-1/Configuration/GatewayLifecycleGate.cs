using StackExchange.Redis;

namespace ocelot.gateway.node1.Configuration;

public enum GatewayLifecycleState
{
    Active,
    Missing,
    Decommissioned,
    EnvironmentMismatch,
}

public interface IGatewayLifecycleGate
{
    Task<GatewayLifecycleState> CheckAsync(CancellationToken cancellationToken);
}

internal sealed class GatewayLifecycleGate : IGatewayLifecycleGate
{
    private readonly IDatabase _database;
    private readonly string _gatewayId;
    private readonly string _environment;

    public GatewayLifecycleGate(
        IDatabase database,
        string gatewayId,
        string environment)
    {
        _database = database;
        _gatewayId = gatewayId;
        _environment = environment;
    }

    public async Task<GatewayLifecycleState> CheckAsync(CancellationToken cancellationToken)
    {
        var entries = await _database.HashGetAllAsync($"ocelot:gateway:{_gatewayId}");
        if (entries.Length == 0)
            return GatewayLifecycleState.Missing;

        var fields = entries.ToDictionary(
            entry => entry.Name.ToString(),
            entry => entry.Value.ToString(),
            StringComparer.OrdinalIgnoreCase);

        if (!fields.TryGetValue("Environment", out var environment) ||
            string.IsNullOrWhiteSpace(environment))
        {
            return GatewayLifecycleState.Missing;
        }

        if (!string.Equals(environment, _environment, StringComparison.OrdinalIgnoreCase))
            return GatewayLifecycleState.EnvironmentMismatch;

        if (fields.TryGetValue("IsDecommissioned", out var decommissioned) &&
            bool.TryParse(decommissioned, out var retired) &&
            retired)
        {
            return GatewayLifecycleState.Decommissioned;
        }

        return GatewayLifecycleState.Active;
    }
}
