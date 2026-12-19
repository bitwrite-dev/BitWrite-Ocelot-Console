using System.ComponentModel.DataAnnotations;

namespace BitWrite.OcelotConsole.Api.DTOs;

public record InstallPluginRequest(
    [Required][MaxLength(100)] string Id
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
    string Group,
    string ManifestVersion,
    string? Publisher,
    string? PackageId,
    string? PackageDigest,
    DateTimeOffset RegisteredAt,
    DateTimeOffset UpdatedAt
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
    string Group,
    string? ConfigurationSchemaJson,
    string? DefaultConfiguration
);

public record AvailablePluginListResponse(
    List<AvailablePluginResponse> Plugins
);
