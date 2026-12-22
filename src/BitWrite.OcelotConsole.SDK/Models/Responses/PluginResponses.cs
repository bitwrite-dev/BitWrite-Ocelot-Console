using System.Text.Json;

namespace BitWrite.OcelotConsole.SDK.Models.Responses;

public record PluginCatalogEntryResponse(
    string? PluginId,
    JsonElement? Manifest,
    string DiscoveryState,
    bool? Registered,
    List<JsonElement> Diagnostics);

public record PluginCatalogResponse(
    List<PluginCatalogEntryResponse> Plugins,
    int TotalCount,
    int Page,
    int PageSize);

public record PluginRegistrationResponse(
    string PluginId,
    long RegistrationIncarnation,
    long RegistrationRevision,
    JsonElement Manifest,
    DateTimeOffset RegisteredAt,
    DateTimeOffset UpdatedAt,
    string CatalogAvailability,
    bool Deprecated);

public record PluginRegistrationListResponse(
    List<PluginRegistrationResponse> Plugins,
    int TotalCount,
    int Page,
    int PageSize);

public record PluginActivationEntryResponse(string PluginId, string Activation);

public record GatewayPluginConfigurationResponse(string PluginId, string Configuration);

public record PluginSettingsResponse(
    long Revision,
    List<PluginActivationEntryResponse> GlobalActivation,
    List<PluginActivationEntryResponse> GatewayActivation,
    List<GatewayPluginConfigurationResponse> GatewayConfiguration,
    List<string> GatewayPluginOrder,
    List<string> ServiceRoutePluginOrder,
    bool IsDraft,
    DateTimeOffset UpdatedAt);

public record PluginBindingResponse(
    string PluginId,
    bool Required,
    string? Configuration,
    string Activation);

public record PluginObservationResponse(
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
    List<string> ActiveRouteKeys,
    List<string> DiagnosticCodes);

public record PluginObservationsResponse(
    string PluginId,
    List<PluginObservationResponse> Observations);

public record GatewayPluginObservationsResponse(
    string GatewayId,
    string EnvironmentId,
    List<PluginObservationResponse> Plugins);
