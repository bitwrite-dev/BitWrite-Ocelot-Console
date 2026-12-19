using System.Text.Json;

namespace BitWrite.OcelotConsole.SDK.Models.Responses;

/// <summary>
/// Gateway-reported inventory with separately retained CP snapshots.
/// </summary>
public record GatewayInventoryResponse(
    string GatewayNodeId,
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
    List<GatewayPluginObservationResponse> Plugins,
    JsonElement? LastAcceptedInventory,
    JsonElement? LastCompleteInventory,
    JsonElement? LastCollectionAttempt,
    List<string> DiagnosticCodes
);

/// <summary>
/// Runtime status with the Stage 5 inventory summary.
/// </summary>
public record RuntimeStatusResponse(
    string GatewayId,
    string Name,
    string Status,
    int? CurrentVersion,
    int? TargetVersion,
    DateTimeOffset? LastHeartbeat,
    DateTimeOffset? LastSynchronized,
    DateTimeOffset? LastConfigApplied,
    Dictionary<string, string> RuntimeInfo,
    List<string> ActiveRoutes,
    List<GatewayInventoryResponse> Inventories
);

public record RuntimeGatewaysResponse(List<RuntimeStatusResponse> Gateways);

public record GatewayPluginObservationResponse(
    string PluginId,
    string PackagePresence,
    string Registration,
    string Initialization,
    string Compatibility,
    string Health,
    string Active,
    List<string> ActiveRouteKeys,
    List<string> DiagnosticCodes);
