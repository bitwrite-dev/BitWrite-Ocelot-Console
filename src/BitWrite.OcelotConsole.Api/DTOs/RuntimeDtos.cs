using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace BitWrite.OcelotConsole.Api.DTOs;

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

public record RuntimeGatewaysResponse(
    List<RuntimeStatusResponse> Gateways
);

/// <summary>How one gateway fared applying configurations.</summary>
public record GatewayDeliveryMetrics(
    string GatewayId,
    int Attempts,
    int Successful,
    int Failed,
    double? SuccessRate,
    DateTimeOffset LastAttemptAt,
    List<string> RecentErrors);

/// <summary>One distinct delivery failure, and how often it happened.</summary>
public record DeliveryErrorFrequency(
    string Message,
    int Occurrences,
    DateTimeOffset LastSeenAt);

/// <summary>How configuration delivery to gateways has been going.</summary>
public record DeliveryMetricsResponse(
    DateTimeOffset From,
    DateTimeOffset To,
    int ConsideredAttempts,
    int TotalAttempts,
    int Successful,
    int Failed,
    double? SuccessRate,
    List<int> SnapshotVersions,
    List<GatewayDeliveryMetrics> Gateways,
    List<DeliveryErrorFrequency> Errors);

public record ReconcileRequest(
    [Required] string GatewayId,
    [Required] int TargetVersion,
    [Required] string InitiatedBy
);

public record ReconcileResponse(
    string GatewayId,
    int TargetVersion,
    bool Success,
    string? ErrorMessage,
    DateTimeOffset ReconciledAt
);

/// <summary>
/// Gateway-reported inventory with the separately retained CP snapshots.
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
