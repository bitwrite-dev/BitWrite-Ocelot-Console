using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public record PluginResponse(
    PluginId Id,
    string Name,
    string Version,
    string? Description,
    PluginScope Scope,
    bool IsEnabled,
    DateTimeOffset InstalledAt,
    DateTimeOffset? LastUpdated,
    DateTimeOffset? LastEnabled,
    DateTimeOffset? LastDisabled,
    string? Configuration
);

public record PluginListResponse(
    IReadOnlyList<PluginResponse> Plugins,
    int TotalCount,
    int Page,
    int PageSize
);

/// <summary>
/// A plugin implementation discovered on this host, before it is installed.
/// </summary>
public record AvailablePluginResponse(
    string Id,
    string Name,
    string Version,
    string? Description,
    string? Icon,
    PluginScope Scope,
    string? ConfigurationSchemaJson,
    string? DefaultConfiguration
);
