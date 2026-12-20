using BitWrite.OcelotConsole.Gateway.Abstractions;
using StackExchange.Redis;

namespace ocelot.gateway.node3.Configuration;

public enum GatewayLifecycleState
{
    Active,
    Missing,
    Decommissioned,
    EnvironmentMismatch,
    SessionLost,
    UnsupportedProtocol,
    MalformedRecord,
    Unavailable,
}

public interface IGatewayLifecycleGate
{
    Task<GatewayLifecycleState> CheckAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Authorizes activation against Gateway lifecycle and, when the Gateway uses
/// the session-aware protocol, the current process session and fencing token.
/// </summary>
/// <remarks>
/// The check renews the session lease atomically after validating it. That keeps
/// the caller's session non-supersedable for the renewed lease window while it
/// commits the local activation.
/// </remarks>
internal sealed class GatewayLifecycleGate : IGatewayLifecycleGate
{
    private const string CheckScript = """
        local now = tonumber(redis.call('TIME')[1])
        local environment = redis.call('HGET', KEYS[1], 'Environment')
        if not environment then return 'MALFORMED' end
        if environment ~= ARGV[1] then return 'ENVIRONMENT_MISMATCH' end
        local retired = redis.call('HGET', KEYS[1], 'IsDecommissioned')
        if retired == 'true' then return 'DECOMMISSIONED' end
        if retired ~= 'false' then return 'MALFORMED' end
        local mode = redis.call('HGET', KEYS[1], 'ProtocolMode')
        if not mode then return 'UNSUPPORTED_PROTOCOL' end
        if mode ~= 'SessionAware' then return 'UNSUPPORTED_PROTOCOL' end
        if ARGV[2] == '' or ARGV[3] == '' then return 'SESSION_LOST' end
        local active = redis.call('HGET', KEYS[1], 'ActiveSessionId')
        local token = redis.call('HGET', KEYS[1], 'SessionToken')
        local lease = redis.call('HGET', KEYS[1], 'LeaseExpiresAtUnixSeconds')
        if not active or not token or not lease then return 'MALFORMED' end
        if tonumber(token) == nil or tonumber(lease) == nil then return 'MALFORMED' end
        if ARGV[2] ~= active or ARGV[3] ~= token then return 'SESSION_LOST' end
        if tonumber(lease) <= now then return 'SESSION_LOST' end
        local expires = now + tonumber(ARGV[4])
        redis.call('HSET', KEYS[1], 'LeaseExpiresAtUnixSeconds', expires)
        return 'ACTIVE'
        """;

    private readonly IDatabase _database;
    private readonly string _gatewayId;
    private readonly string _environment;
    private readonly GatewaySessionLease _sessionLease;

    public GatewayLifecycleGate(
        IDatabase database,
        string gatewayId,
        string environment,
        GatewaySessionLease sessionLease)
    {
        _database = database;
        _gatewayId = gatewayId;
        _environment = environment;
        _sessionLease = sessionLease;
    }

    public async Task<GatewayLifecycleState> CheckAsync(CancellationToken cancellationToken)
    {
        var session = _sessionLease.Current;
        var result = await _database.ScriptEvaluateAsync(
            CheckScript,
            [$"ocelot:gateway:{_gatewayId}"],
            [
                _environment,
                session?.SessionId ?? string.Empty,
                session?.SessionToken.ToString() ?? string.Empty,
                GatewayObservationPolicy.SessionLeaseSeconds.ToString(),
            ]);

        return result.ToString() switch
        {
            "ACTIVE" => GatewayLifecycleState.Active,
            "MISSING" => GatewayLifecycleState.Missing,
            "DECOMMISSIONED" => GatewayLifecycleState.Decommissioned,
            "ENVIRONMENT_MISMATCH" => GatewayLifecycleState.EnvironmentMismatch,
            "SESSION_LOST" => GatewayLifecycleState.SessionLost,
            "UNSUPPORTED_PROTOCOL" => GatewayLifecycleState.UnsupportedProtocol,
            "MALFORMED" => GatewayLifecycleState.MalformedRecord,
            _ => GatewayLifecycleState.Unavailable,
        };
    }
}
