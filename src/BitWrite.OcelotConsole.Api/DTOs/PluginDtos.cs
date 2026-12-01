using System.ComponentModel.DataAnnotations;

namespace BitWrite.OcelotConsole.Api.DTOs;

public record InstallPluginRequest(
    [Required][MaxLength(100)] string Id,
    [Required][MaxLength(200)] string Name,
    [Required][MaxLength(50)] string Version,
    [MaxLength(1000)] string? Description,
    string Scope = "Global",
    IReadOnlyList<string>? CapabilityKeys = null,
    string? Configuration = null
);

public record UpdatePluginConfigurationRequest(
    /// <summary>
    /// Opaque JSON configuration. Null or blank clears it, which makes the
    /// plugin fall back to its defaults.
    /// </summary>
    [MaxLength(4000)] string? Configuration = null
);

public record UpdatePluginRequest(
    [MaxLength(200)] string? Name,
    [MaxLength(50)] string? Version,
    [MaxLength(1000)] string? Description
);

public record PluginResponse(
    string Id,
    string Name,
    string Version,
    string? Description,
    string Scope,
    bool IsEnabled,
    DateTimeOffset InstalledAt,
    DateTimeOffset? LastUpdated,
    DateTimeOffset? LastEnabled,
    DateTimeOffset? LastDisabled,
    IReadOnlyList<string> Capabilities,
    string? Configuration
);

public record PluginListResponse(
    List<PluginResponse> Plugins,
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
    string Scope,
    IReadOnlyList<string> Capabilities,
    string? ConfigurationSchemaJson,
    string? DefaultConfiguration
);

public record AvailablePluginListResponse(
    List<AvailablePluginResponse> Plugins
);
