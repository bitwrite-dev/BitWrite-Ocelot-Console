using BitWrite.OcelotConsole.Application.Common;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using StackExchange.Redis;
using DomainRuntimeInstance = BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance.RuntimeInstance;

namespace BitWrite.OcelotConsole.Application.UseCases.Runtime;

public class GetRuntimeStatusQueryHandler
{
    private readonly IRuntimeInstanceRepository _runtimeInstanceRepository;
    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IGatewayInventoryReadService? _inventory;

    public GetRuntimeStatusQueryHandler(
        IRuntimeInstanceRepository runtimeInstanceRepository,
        IConnectionMultiplexer connectionMultiplexer,
        IGatewayRepository gatewayRepository,
        IGatewayInventoryReadService? inventory = null)
    {
        _runtimeInstanceRepository = runtimeInstanceRepository;
        _connectionMultiplexer = connectionMultiplexer;
        _gatewayRepository = gatewayRepository;
        _inventory = inventory;
    }

    public async Task<RuntimeStatusResponse?> HandleAsync(GetRuntimeStatusQuery query, CancellationToken cancellationToken = default)
    {
        // Get runtime instance from repository
        var runtimeInstance = await _runtimeInstanceRepository.GetAsync(query.GatewayId, cancellationToken);
        if (runtimeInstance == null)
            return null;

        // The node writes its status report on every beat; an embedded runtime
        // adapter writes the runtime heartbeat key instead. Use whichever is newer.
        var gateway = await _gatewayRepository.GetAsync(query.GatewayId, cancellationToken);
        if (gateway is null)
            return null;

        DateTimeOffset? lastHeartbeat = runtimeInstance.LastHeartbeat;
        if (gateway?.LastHeartbeat is { } reported && reported > lastHeartbeat)
            lastHeartbeat = reported;

        // Get additional runtime info from Redis
        var db = _connectionMultiplexer.GetDatabase();
        var runtimeInfoDict = await GatewayRuntimeInfoReader.ReadAsync(
            db, query.GatewayId.Value);

        // Get active routes from Redis
        var routesKey = $"ocelot:runtime:gateway:{query.GatewayId.Value}:routes";
        var activeRoutes = await db.SetMembersAsync(routesKey);
        var activeRoutesList = activeRoutes.Select(x => x.ToString()).ToList();

        return new RuntimeStatusResponse(
            runtimeInstance.GatewayId,
            runtimeInstance.Name,
            GatewayStatusResolver.Resolve(runtimeInstance.Status, lastHeartbeat, DateTimeOffset.UtcNow),
            runtimeInstance.CurrentVersion?.Value,
            runtimeInstance.TargetVersion?.Value,
            lastHeartbeat,
            runtimeInstance.LastSynchronized,
            runtimeInstance.LastConfigApplied,
            runtimeInfoDict,
            activeRoutesList,
            _inventory is null ? null : await _inventory.GetAsync(query.GatewayId, cancellationToken)
        );
    }
}
