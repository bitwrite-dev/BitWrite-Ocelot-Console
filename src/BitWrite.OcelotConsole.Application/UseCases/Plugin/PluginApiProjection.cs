using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Temporary read projection for the pre-PE-06.02 Plugin API.
/// </summary>
/// <remarks>
/// The registration aggregate has no Plugin-wide Enabled, Scope, or
/// Configuration state. These fields are retained only so the existing API
/// contract keeps its shape until PE-06.02 redesigns the lifecycle endpoints.
/// </remarks>
internal static class PluginApiProjection
{
    public static PluginResponse FromRegistration(DomainPlugin plugin) =>
        new(
            plugin.Id,
            plugin.Metadata.Name,
            plugin.Metadata.Version,
            plugin.Metadata.Description,
            ScopeFor(plugin.Metadata.Group),
            IsEnabled: false,
            plugin.RegisteredAt,
            plugin.UpdatedAt,
            LastEnabled: null,
            LastDisabled: null,
            Configuration: null);

    public static PluginScope ScopeFor(PluginRegistrationGroup group) =>
        group == PluginRegistrationGroup.Gateway
            ? PluginScope.Global
            : PluginScope.Route;
}
