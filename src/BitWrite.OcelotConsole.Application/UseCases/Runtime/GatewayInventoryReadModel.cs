using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.UseCases.Runtime;

/// <summary>
/// Gateway-reported inventory as observed by the Control Plane.
/// </summary>
/// <param name="GatewayId">The Gateway identity.</param>
/// <param name="ProtocolMode">Legacy or SessionAware.</param>
/// <param name="CollectionOutcome">Complete, Partial, Failed, Invalid, or null when never reported.</param>
/// <param name="Sequence">The last accepted inventory sequence, when present.</param>
/// <param name="ReportId">The accepted ReportId, when present.</param>
/// <param name="CollectedAtUtc">The Gateway collection timestamp, when present.</param>
/// <param name="AcceptedAtUtc">The server acceptance timestamp, when present.</param>
/// <param name="LastHeartbeat">The Gateway heartbeat used for freshness.</param>
/// <param name="IsStale">Whether the report is older than the heartbeat freshness window.</param>
/// <param name="LastAcceptedInventory">The last accepted inventory document, when present.</param>
/// <param name="LastCompleteInventory">The last complete inventory document, when present.</param>
/// <param name="LastCollectionAttempt">The last collection attempt, when present.</param>
/// <param name="DiagnosticCodes">Diagnostic codes from the last attempt.</param>
public sealed record GatewayPluginObservation(
    PluginId PluginId,
    string PackagePresence,
    string Registration,
    string Initialization,
    string Compatibility,
    string Health,
    string Active,
    IReadOnlyList<string> ActiveRouteKeys,
    IReadOnlyList<string> DiagnosticCodes);

public sealed record GatewayInventoryReadModel(
    GatewayId GatewayId,
    GatewayNodeId GatewayNodeId,
    string SessionId,
    string ProtocolMode,
    string? CollectionOutcome,
    long? Sequence,
    string? ReportId,
    DateTimeOffset? CollectedAtUtc,
    DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset? LastHeartbeat,
    bool IsStale,
    string? EnvironmentId,
    string? PublicationId,
    string? SnapshotId,
    string? SnapshotVersion,
    IReadOnlyList<GatewayPluginObservation> Plugins,
    JsonElement? LastAcceptedInventory,
    JsonElement? LastCompleteInventory,
    JsonElement? LastCollectionAttempt,
    IReadOnlyList<string> DiagnosticCodes);

/// <summary>
/// Reads Gateway-reported inventory from CP-owned persistence.
/// </summary>
public interface IGatewayInventoryReadService
{
    /// <summary>Lists provisioned Nodes under one logical Gateway.</summary>
    Task<IReadOnlyList<GatewayNodeId>> GetNodeIdsAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Gets the latest inventory observation for one Gateway Node.
    /// </summary>
    Task<GatewayInventoryReadModel?> GetAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken);
}

public static class GatewayInventoryReadExtensions
{
    public static async Task<IReadOnlyList<GatewayInventoryReadModel>> ReadAllAsync(
        this IGatewayInventoryReadService service,
        GatewayId gatewayId,
        CancellationToken cancellationToken)
    {
        var nodeIds = await service.GetNodeIdsAsync(gatewayId, cancellationToken);
        var inventories = new List<GatewayInventoryReadModel>(nodeIds.Count);

        foreach (var nodeId in nodeIds)
        {
            var inventory = await service.GetAsync(gatewayId, nodeId, cancellationToken);
            if (inventory is not null)
            {
                inventories.Add(inventory);
            }
        }

        return inventories;
    }
}
