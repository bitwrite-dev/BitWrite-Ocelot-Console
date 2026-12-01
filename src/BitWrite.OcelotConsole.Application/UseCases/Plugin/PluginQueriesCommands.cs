using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public record InstallPluginCommand(
    string Id,
    string Name,
    string Version,
    string? Description = null,
    string Scope = "Global",
    IReadOnlyList<string>? CapabilityKeys = null,
    string? Configuration = null,
    string InitiatedBy = "",
    string CorrelationId = ""
);

public record GetPluginQuery(
    PluginId Id
);

public record UninstallPluginCommand(
    PluginId Id,
    string InitiatedBy = "",
    string CorrelationId = ""
);

public record EnablePluginCommand(
    PluginId Id,
    string InitiatedBy = "",
    string CorrelationId = ""
);

public record DisablePluginCommand(
    PluginId Id,
    string InitiatedBy = "",
    string CorrelationId = ""
);

public record UpgradePluginCommand(
    PluginId Id,
    string NewVersion,
    string InitiatedBy = "",
    string CorrelationId = ""
);

public record UpdatePluginConfigurationCommand(
    PluginId Id,
    string? Configuration,
    string InitiatedBy = "",
    string CorrelationId = ""
);

public record PluginListQuery(
    int Page = 1,
    int PageSize = 20
);

/// <summary>
/// Lists the plugin implementations discovered on this host, whether or not
/// they are installed.
/// </summary>
public record ListAvailablePluginsQuery();
