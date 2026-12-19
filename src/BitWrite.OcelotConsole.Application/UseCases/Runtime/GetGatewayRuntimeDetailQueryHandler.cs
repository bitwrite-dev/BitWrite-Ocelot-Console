using BitWrite.OcelotConsole.Application.Common;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using StackExchange.Redis;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using DomainRuntimeInstance = BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance.RuntimeInstance;

namespace BitWrite.OcelotConsole.Application.UseCases.Runtime;

public class GetGatewayRuntimeDetailQueryHandler
{
    private readonly IRuntimeInstanceRepository _runtimeInstanceRepository;
    private readonly IRouteRepository _routeRepository;
    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IGatewayInventoryReadService? _inventory;

    public GetGatewayRuntimeDetailQueryHandler(
        IRuntimeInstanceRepository runtimeInstanceRepository,
        IRouteRepository routeRepository,
        IConnectionMultiplexer connectionMultiplexer,
        IGatewayRepository gatewayRepository,
        IGatewayInventoryReadService? inventory = null)
    {
        _runtimeInstanceRepository = runtimeInstanceRepository;
        _routeRepository = routeRepository;
        _connectionMultiplexer = connectionMultiplexer;
        _gatewayRepository = gatewayRepository;
        _inventory = inventory;
    }

    public async Task<GatewayRuntimeDetailResponse?> HandleAsync(GetGatewayRuntimeDetailQuery query, CancellationToken cancellationToken = default)
    {
        // Get runtime instance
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

        // Get routes for this gateway
        var routes = await _routeRepository.GetAllAsync(cancellationToken);
        var gatewayRoutes = routes.Where(r => r.ServiceId != null).ToList(); // Filter by gateway if needed

        // Get runtime info from Redis
        var db = _connectionMultiplexer.GetDatabase();
        var runtimeInfoDict = await GatewayRuntimeInfoReader.ReadAsync(db, query.GatewayId.Value);

        var routesKey = $"ocelot:runtime:gateway:{query.GatewayId.Value}:routes";
        var activeRoutes = await _connectionMultiplexer.GetDatabase().SetMembersAsync(routesKey);
        var activeRoutesList = activeRoutes.Select(x => x.ToString()).ToList();

        var routeDetails = gatewayRoutes.Select(r => new RouteRuntimeDetail(
            r.Id,
            r.Key!,
            r.UpstreamPath.Value,
            r.Method.Value,
            r.IsEnabled,
            r.DownstreamTargets.Select(t => t.ToUri()).ToList()
        )).ToList();

        return new GatewayRuntimeDetailResponse(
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
            routeDetails,
            _inventory is null ? null : await _inventory.GetAsync(query.GatewayId, cancellationToken)
        );
    }
}
