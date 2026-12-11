using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Where an effective Plugin configuration value came from.
/// </summary>
public enum PluginConfigurationSource
{
    /// <summary>No configuration exists.</summary>
    None = 0,

    /// <summary>The Plugin's schema default.</summary>
    SchemaDefault = 1,

    /// <summary>Gateway settings (Gateway Plugins only).</summary>
    GatewaySettings = 2,

    /// <summary>The Service-level binding.</summary>
    Service = 3,

    /// <summary>The Route-level binding.</summary>
    Route = 4,
}

/// <summary>
/// The effective configuration of one Plugin for one scope.
/// </summary>
public sealed record EffectivePluginConfiguration(
    PluginConfigurationSource Source,
    string? Json,
    ConfigurationRequirement Requirement,
    IReadOnlyList<string> Diagnostics)
{
    /// <summary>Whether an explicit or default configuration document exists.</summary>
    public bool HasConfiguration => Json is not null;
}

/// <summary>
/// Resolves the effective Plugin configuration independently of activation.
/// </summary>
/// <remarks>
/// <para>
/// Gateway Plugins resolve from Gateway settings only, then the schema default.
/// ServiceRoute Plugins resolve Route → Service, then the schema default; a
/// present Route configuration fully replaces the Service configuration and the
/// legacy Plugin-wide configuration is not a ServiceRoute fallback.
/// </para>
/// <para>
/// Absence is <see langword="null"/> or whitespace. A present empty object
/// (<c>{}</c>) is a real configuration and stops the search.
/// </para>
/// <para>
/// This method only selects a source. It does not merge fields, validate the
/// document against the schema, or consult activation state.
/// </para>
/// </remarks>
public static class PluginConfigurationResolver
{
    /// <summary>No schema is available for the requested scope.</summary>
    public const string SchemaUnavailable = "plugin.configuration.schema.unavailable";

    /// <summary>The schema does not declare a supported configuration requirement.</summary>
    public const string InvalidRequirement = "plugin.configuration.requirement.invalid";

    public static EffectivePluginConfiguration Resolve(
        PluginGroup group,
        DomainPluginId pluginId,
        ConfigurationSchema? schema,
        string? gatewayConfiguration = null,
        IReadOnlyList<PluginBinding>? serviceBindings = null,
        IReadOnlyList<PluginBinding>? routeBindings = null)
    {
        ArgumentNullException.ThrowIfNull(pluginId);

        var diagnostics = new List<string>();

        if (schema is null)
        {
            diagnostics.Add(SchemaUnavailable);
            return new EffectivePluginConfiguration(
                PluginConfigurationSource.None,
                null,
                ConfigurationRequirement.Unspecified,
                diagnostics);
        }

        if (schema.ConfigurationRequirement == ConfigurationRequirement.Unspecified)
        {
            diagnostics.Add(InvalidRequirement);
        }

        var (source, json) = group == PluginGroup.Gateway
            ? ResolveGateway(gatewayConfiguration)
            : ResolveServiceRoute(pluginId, serviceBindings, routeBindings);

        if (json is null && !string.IsNullOrWhiteSpace(schema.DefaultConfiguration))
        {
            source = PluginConfigurationSource.SchemaDefault;
            json = schema.DefaultConfiguration;
        }

        return new EffectivePluginConfiguration(
            source,
            json,
            schema.ConfigurationRequirement,
            diagnostics);
    }

    private static (PluginConfigurationSource Source, string? Json) ResolveGateway(
        string? gatewayConfiguration) =>
        string.IsNullOrWhiteSpace(gatewayConfiguration)
            ? (PluginConfigurationSource.None, null)
            : (PluginConfigurationSource.GatewaySettings, gatewayConfiguration);

    private static (PluginConfigurationSource Source, string? Json) ResolveServiceRoute(
        DomainPluginId pluginId,
        IReadOnlyList<PluginBinding>? serviceBindings,
        IReadOnlyList<PluginBinding>? routeBindings)
    {
        var route = Find(routeBindings, pluginId);
        if (!string.IsNullOrWhiteSpace(route?.Configuration))
        {
            return (PluginConfigurationSource.Route, route.Configuration);
        }

        var service = Find(serviceBindings, pluginId);
        if (!string.IsNullOrWhiteSpace(service?.Configuration))
        {
            return (PluginConfigurationSource.Service, service.Configuration);
        }

        return (PluginConfigurationSource.None, null);
    }

    private static PluginBinding? Find(
        IReadOnlyList<PluginBinding>? bindings,
        DomainPluginId pluginId) =>
        bindings?.FirstOrDefault(binding =>
            binding is not null &&
            binding.PluginId is not null &&
            string.Equals(binding.PluginId.Value, pluginId.Value, StringComparison.Ordinal));
}
