using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using PluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public record PluginResponse(
    PluginId Id,
    string Name,
    string Version,
    string? Description,
    PluginRegistrationGroup Group,
    string ManifestVersion,
    string? Publisher,
    string? PackageId,
    string? PackageDigest,
    DateTimeOffset RegisteredAt,
    DateTimeOffset UpdatedAt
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
    PluginGroup Group,
    string? ConfigurationSchemaJson,
    string? DefaultConfiguration
);
