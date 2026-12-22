using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public sealed record GetPluginObservationsQuery(string PluginId);

public sealed record GetGatewayPluginObservationsQuery(GatewayId GatewayId);

public sealed record PluginObservationResponse(
    string GatewayId,
    string EnvironmentId,
    string? SessionId,
    string? ReportId,
    long? Sequence,
    DateTimeOffset? CollectedAtUtc,
    DateTimeOffset? AcceptedAtUtc,
    string ObservationState,
    string Freshness,
    bool IsStale,
    string PackagePresence,
    string RuntimeRegistration,
    string Initialization,
    string Compatibility,
    string Health,
    string Active,
    string? ActivePublicationId,
    string? ActiveSnapshotId,
    IReadOnlyList<string> ActiveRouteKeys,
    IReadOnlyList<string> DiagnosticCodes);

public sealed record PluginObservationsResponse(
    string PluginId,
    IReadOnlyList<PluginObservationResponse> Observations);

public sealed record GatewayPluginObservationsResponse(
    string GatewayId,
    string EnvironmentId,
    IReadOnlyList<PluginObservationResponse> Plugins);

public sealed class GetPluginObservationsQueryHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IGatewayRepository _gateways;
    private readonly IGatewayInventoryReadService _inventory;

    public GetPluginObservationsQueryHandler(
        IPluginRepository plugins,
        IGatewayRepository gateways,
        IGatewayInventoryReadService inventory)
    {
        _plugins = plugins;
        _gateways = gateways;
        _inventory = inventory;
    }

    public async Task<PluginObservationsResponse> HandleAsync(
        GetPluginObservationsQuery query,
        CancellationToken cancellationToken = default)
    {
        var pluginId = PluginId.From(query.PluginId);
        if (await _plugins.GetAsync(pluginId, cancellationToken) is null)
        {
            throw new DomainException(
                $"Plugin '{query.PluginId}' is not registered.",
                "PLUGIN_NOT_REGISTERED");
        }

        var observations = new List<PluginObservationResponse>();
        foreach (var gateway in await _gateways.GetAllAsync(cancellationToken))
        {
            var inventory = await _inventory.GetAsync(gateway.Id, cancellationToken);
            observations.Add(PluginObservationMapper.Map(gateway, inventory, pluginId));
        }

        return new PluginObservationsResponse(
            pluginId.Value,
            observations.OrderBy(row => row.GatewayId, StringComparer.Ordinal).ToArray());
    }
}

public sealed class GetGatewayPluginObservationsQueryHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IGatewayRepository _gateways;
    private readonly IGatewayInventoryReadService _inventory;

    public GetGatewayPluginObservationsQueryHandler(
        IPluginRepository plugins,
        IGatewayRepository gateways,
        IGatewayInventoryReadService inventory)
    {
        _plugins = plugins;
        _gateways = gateways;
        _inventory = inventory;
    }

    public async Task<GatewayPluginObservationsResponse> HandleAsync(
        GetGatewayPluginObservationsQuery query,
        CancellationToken cancellationToken = default)
    {
        var gateway = await _gateways.GetAsync(query.GatewayId, cancellationToken)
            ?? throw new DomainException(
                $"Gateway {query.GatewayId} was not found in this Environment.",
                "GATEWAY_NOT_FOUND");

        var inventory = await _inventory.GetAsync(gateway.Id, cancellationToken);
        var plugins = await _plugins.GetAllAsync(cancellationToken);

        return new GatewayPluginObservationsResponse(
            gateway.Id.Value.ToString(),
            gateway.Environment.Value,
            plugins
                .OrderBy(plugin => plugin.Id.Value, StringComparer.Ordinal)
                .Select(plugin => PluginObservationMapper.Map(gateway, inventory, plugin.Id))
                .ToArray());
    }
}

internal static class PluginObservationMapper
{
    public static PluginObservationResponse Map(
        DomainGateway gateway,
        GatewayInventoryReadModel? inventory,
        PluginId pluginId)
    {
        var plugin = inventory?.Plugins.FirstOrDefault(observation =>
            string.Equals(observation.PluginId.Value, pluginId.Value, StringComparison.Ordinal));

        if (plugin is null)
        {
            return Unknown(gateway, inventory);
        }

        return new PluginObservationResponse(
            gateway.Id.Value.ToString(),
            gateway.Environment.Value,
            inventory!.SessionId,
            inventory.ReportId,
            inventory.Sequence,
            inventory.CollectedAtUtc,
            inventory.AcceptedAtUtc,
            "Reported",
            inventory.IsStale ? "Stale" : "Fresh",
            inventory.IsStale,
            plugin.PackagePresence,
            plugin.Registration,
            plugin.Initialization,
            plugin.Compatibility,
            plugin.Health,
            plugin.Active,
            inventory.PublicationId,
            inventory.SnapshotId,
            plugin.ActiveRouteKeys,
            plugin.DiagnosticCodes);
    }

    private static PluginObservationResponse Unknown(
        DomainGateway gateway,
        GatewayInventoryReadModel? inventory) =>
        new(
            gateway.Id.Value.ToString(),
            gateway.Environment.Value,
            inventory?.SessionId,
            inventory?.ReportId,
            inventory?.Sequence,
            inventory?.CollectedAtUtc,
            inventory?.AcceptedAtUtc,
            "NotReported",
            inventory is null ? "NeverReported" : inventory.IsStale ? "Stale" : "Fresh",
            inventory?.IsStale ?? false,
            "Unknown",
            "Unknown",
            "Unknown",
            "Unknown",
            "Unknown",
            "Unknown",
            null,
            null,
            [],
            []);
}
