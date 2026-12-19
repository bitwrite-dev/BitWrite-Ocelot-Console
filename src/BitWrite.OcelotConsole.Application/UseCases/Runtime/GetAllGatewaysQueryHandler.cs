using BitWrite.OcelotConsole.Application.Common;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using StackExchange.Redis;
using DomainRuntimeInstance = BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance.RuntimeInstance;

namespace BitWrite.OcelotConsole.Application.UseCases.Runtime;

public class GetAllGatewaysQueryHandler
{
    private readonly IRuntimeInstanceRepository _runtimeInstanceRepository;
    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IGatewayInventoryReadService? _inventory;

    public GetAllGatewaysQueryHandler(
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

    public async Task<RuntimeGatewaysResponse> HandleAsync(GetAllGatewaysQuery query, CancellationToken cancellationToken = default)
    {
        var runtimeInstances = await _runtimeInstanceRepository.GetAllAsync(cancellationToken);

        // The node's status report is also its heartbeat, and it is the one signal
        // written on every beat in every deployment. The runtime heartbeat key is
        // only written by an embedded adapter, so use the newer of the two.
        var gateways = await _gatewayRepository.GetAllAsync(cancellationToken);
        var byId = gateways.ToDictionary(gateway => gateway.Id);
        var reportedSeen = gateways.ToDictionary(g => g.Id, g => g.LastHeartbeat);

        var gatewayStatuses = new List<RuntimeStatusResponse>();

        foreach (var instance in runtimeInstances)
        {
            if (!byId.ContainsKey(instance.GatewayId))
                continue;

            var db = _connectionMultiplexer.GetDatabase();
            var runtimeInfoDict = await GatewayRuntimeInfoReader.ReadAsync(
                db, instance.GatewayId.Value);

            var routesKey = $"ocelot:runtime:gateway:{instance.GatewayId.Value}:routes";
            var activeRoutes = await db.SetMembersAsync(routesKey);
            var activeRoutesList = activeRoutes.Select(x => x.ToString()).ToList();

            DateTimeOffset? lastHeartbeat = instance.LastHeartbeat;
            if (reportedSeen.TryGetValue(instance.GatewayId, out var reported) &&
                reported.HasValue && reported.Value > lastHeartbeat)
            {
                lastHeartbeat = reported;
            }

            gatewayStatuses.Add(new RuntimeStatusResponse(
                instance.GatewayId,
                instance.Name,
                GatewayStatusResolver.Resolve(instance.Status, lastHeartbeat, DateTimeOffset.UtcNow),
                instance.CurrentVersion?.Value,
                instance.TargetVersion?.Value,
                lastHeartbeat,
                instance.LastSynchronized,
                instance.LastConfigApplied,
                runtimeInfoDict,
                activeRoutesList,
                _inventory is null ? null : await _inventory.GetAsync(instance.GatewayId, cancellationToken)
            ));
        }

        return new RuntimeGatewaysResponse(gatewayStatuses);
    }
}
