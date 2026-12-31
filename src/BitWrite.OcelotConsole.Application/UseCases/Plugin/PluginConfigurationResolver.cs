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

    /// <summary>The editable Plugin registration default.</summary>
    PluginDefaultConfiguration = 5,
}

/// <summary>
/// The effective configuration of one Plugin for one scope.
/// </summary>
public sealed record EffectivePluginConfiguration(
    PluginConfigurationSource Source,
    string? Json,
    ConfigurationRequirement Requirement,
    IReadOnlyList<string> Diagnostics,
    ConfigurationSchema? Schema = null)
{
    /// <summary>Whether an explicit or default configuration document exists.</summary>
    public bool HasConfiguration => Json is not null;
}

/// <summary>
/// Resolves the effective Plugin configuration independently of activation.
/// </summary>
/// <remarks>
/// <para>
/// Gateway Plugins resolve from Gateway settings, then the schema default.
/// ServiceRoute Plugins resolve Route → Service → editable Plugin default →
/// package schema default. A present Route configuration fully replaces the
/// Service configuration; configuration documents are never merged.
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
        ConfigurationSchema? gatewaySchema,
        ConfigurationSchema? serviceSchema,
        ConfigurationSchema? routeSchema,
        string? gatewayConfiguration = null,
        IReadOnlyList<PluginBinding>? serviceBindings = null,
        IReadOnlyList<PluginBinding>? routeBindings = null,
        string? pluginDefaultConfiguration = null)
    {
        ArgumentNullException.ThrowIfNull(pluginId);

        var diagnostics = new List<string>();
        var (source, json, selectedSchema) = group == PluginGroup.Gateway
            ? (PluginConfigurationSource.GatewaySettings, gatewayConfiguration, gatewaySchema)
            : ResolveServiceRoute(
                pluginId,
                serviceSchema,
                routeSchema,
                serviceBindings,
                routeBindings,
                pluginDefaultConfiguration);

        if (selectedSchema is null)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return new EffectivePluginConfiguration(
                    PluginConfigurationSource.None,
                    null,
                    ConfigurationRequirement.None,
                    diagnostics);
            }

            diagnostics.Add(SchemaUnavailable);
            return new EffectivePluginConfiguration(
                source,
                json,
                ConfigurationRequirement.Unspecified,
                diagnostics);
        }

        if (selectedSchema.ConfigurationRequirement == ConfigurationRequirement.Unspecified)
        {
            diagnostics.Add(InvalidRequirement);
        }

        if (string.IsNullOrWhiteSpace(json) &&
            !string.IsNullOrWhiteSpace(selectedSchema.DefaultConfiguration))
        {
            source = PluginConfigurationSource.SchemaDefault;
            json = selectedSchema.DefaultConfiguration;
        }

        return new EffectivePluginConfiguration(
            source,
            string.IsNullOrWhiteSpace(json) ? null : json,
            selectedSchema.ConfigurationRequirement,
            diagnostics,
            selectedSchema);
    }

    private static (PluginConfigurationSource Source, string? Json) ResolveGateway(
        string? gatewayConfiguration) =>
        string.IsNullOrWhiteSpace(gatewayConfiguration)
            ? (PluginConfigurationSource.None, null)
            : (PluginConfigurationSource.GatewaySettings, gatewayConfiguration);

    private static (PluginConfigurationSource Source, string? Json, ConfigurationSchema? Schema)
        ResolveServiceRoute(
            DomainPluginId pluginId,
            ConfigurationSchema? serviceSchema,
            ConfigurationSchema? routeSchema,
            IReadOnlyList<PluginBinding>? serviceBindings,
            IReadOnlyList<PluginBinding>? routeBindings,
            string? pluginDefaultConfiguration)
    {
        var route = Find(routeBindings, pluginId);
        if (!string.IsNullOrWhiteSpace(route?.Configuration))
        {
            return (PluginConfigurationSource.Route, route.Configuration, routeSchema);
        }

        var service = Find(serviceBindings, pluginId);
        if (!string.IsNullOrWhiteSpace(service?.Configuration))
        {
            return (PluginConfigurationSource.Service, service.Configuration, serviceSchema);
        }

        if (!string.IsNullOrWhiteSpace(pluginDefaultConfiguration))
        {
            return (
                PluginConfigurationSource.PluginDefaultConfiguration,
                pluginDefaultConfiguration,
                serviceSchema ?? routeSchema);
        }

        return (PluginConfigurationSource.None, null, routeSchema ?? serviceSchema);
    }

    private static PluginBinding? Find(
        IReadOnlyList<PluginBinding>? bindings,
        DomainPluginId pluginId) =>
        bindings?.FirstOrDefault(binding =>
            binding is not null &&
            binding.PluginId is not null &&
            string.Equals(binding.PluginId.Value, pluginId.Value, StringComparison.Ordinal));
}
