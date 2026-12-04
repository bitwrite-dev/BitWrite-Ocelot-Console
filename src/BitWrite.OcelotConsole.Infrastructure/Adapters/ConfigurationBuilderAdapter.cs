using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using Microsoft.Extensions.Logging;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using GlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PublicPluginId = BitWrite.OcelotConsole.Plugin.Abstractions.PluginId;

namespace BitWrite.OcelotConsole.Infrastructure.Adapters;

public class ConfigurationBuilderAdapter : IConfigurationBuilder
{
    private readonly ConfigurationBuilder _domainBuilder;
    private readonly IConfigurationPluginCatalog _catalog;
    private readonly ILogger<ConfigurationBuilderAdapter>? _logger;

    public ConfigurationBuilderAdapter(
        ConfigurationBuilder domainBuilder,
        IConfigurationPluginCatalog catalog,
        ILogger<ConfigurationBuilderAdapter>? logger = null)
    {
        _domainBuilder = domainBuilder;
        _catalog = catalog;
        _logger = logger;
    }

    public OcelotConfiguration BuildConfiguration(
        IReadOnlyList<RouteConfiguration> routes,
        GlobalConfig globalConfig,
        OcelotVersion ocelotVersion,
        IReadOnlyList<DomainPlugin>? plugins = null)
    {
        var routeContributions = ResolveRouteContributions(routes, plugins);
        var globalContributions = ResolveGlobalContributions(plugins);

        return _domainBuilder.BuildConfiguration(
            routes,
            globalConfig,
            ocelotVersion,
            routeContributions,
            globalContributions);
    }

    public ConfigurationHash CalculateConfigurationHash(OcelotConfiguration configuration)
    {
        return _domainBuilder.CalculateConfigurationHash(configuration);
    }

    private IReadOnlyDictionary<RouteId, ConfigurationContributions> ResolveRouteContributions(
        IReadOnlyList<RouteConfiguration> routes,
        IReadOnlyList<DomainPlugin>? plugins)
    {
        var result = new Dictionary<RouteId, ConfigurationContributions>();
        if (plugins is null || plugins.Count == 0)
        {
            return result;
        }

        foreach (var route in routes)
        {
            var contributions = new ConfigurationContributions();

            foreach (var binding in route.PluginBindings ?? Array.Empty<PluginBinding>())
            {
                var installed = plugins.FirstOrDefault(plugin => plugin.Id.Value == binding.PluginId.Value);
                if (installed is null || !installed.IsEnabled)
                {
                    continue;
                }

                var plugin = _catalog.Find(binding.PluginId.Value);
                if (plugin is null)
                {
                    _logger?.LogWarning(
                        "Plugin {PluginId} is installed but not available on this host.",
                        binding.PluginId.Value);
                    continue;
                }

                var effectiveConfiguration = string.IsNullOrWhiteSpace(binding.Configuration)
                    ? installed.Configuration
                    : binding.Configuration;
                var document = ParseConfiguration(effectiveConfiguration, binding.PluginId.Value);
                var target = ConfigurationTarget.ForRoute(route.Id.ToString());

                foreach (var capability in plugin.ConfigurationCapabilities)
                {
                    var schema = capability.GetSchema(ConfigurationScope.Route);
                    if (schema is null)
                    {
                        continue;
                    }

                    ValidateConfiguration(plugin, capability, schema, document, ConfigurationScope.Route);
                    var contributionResult = Contribute(plugin, capability, target, document);
                    ApplyContributions(contributions, contributionResult, ConfigurationScope.Route);
                }
            }

            if (contributions.HasSettings)
            {
                result[route.Id] = contributions;
            }
        }

        return result;
    }

    private ConfigurationContributions? ResolveGlobalContributions(
        IReadOnlyList<DomainPlugin>? plugins)
    {
        if (plugins is null || plugins.Count == 0)
        {
            return null;
        }

        var contributions = new ConfigurationContributions();

        foreach (var installed in plugins
            .Where(plugin => plugin.IsEnabled)
            .OrderBy(plugin => plugin.Id.Value, StringComparer.Ordinal))
        {
            var plugin = _catalog.Find(installed.Id.Value);
            if (plugin is null)
            {
                _logger?.LogWarning(
                    "Plugin {PluginId} is installed but not available on this host.",
                    installed.Id.Value);
                continue;
            }

            var document = ParseConfiguration(installed.Configuration, installed.Id.Value);

            foreach (var capability in plugin.ConfigurationCapabilities)
            {
                var schema = capability.GetSchema(ConfigurationScope.Global);
                if (schema is null)
                {
                    continue;
                }

                ValidateConfiguration(plugin, capability, schema, document, ConfigurationScope.Global);
                var contributionResult = Contribute(
                    plugin,
                    capability,
                    ConfigurationTarget.Global,
                    document);
                ApplyContributions(contributions, contributionResult, ConfigurationScope.Global);
            }
        }

        return contributions.HasSettings ? contributions : null;
    }

    private static ConfigurationDocument ParseConfiguration(string? json, string pluginId)
    {
        if (!ConfigurationDocument.TryFromJson(json, out var document, out var error))
        {
            throw new InvalidOperationException(
                $"Plugin '{pluginId}' has invalid configuration: {error}");
        }

        return document;
    }

    private static void ValidateConfiguration(
        IConfigurationPlugin plugin,
        IConfigurationCapability capability,
        ConfigurationSchema schema,
        ConfigurationDocument document,
        ConfigurationScope scope)
    {
        var requirement = GetConfigurationRequirement(plugin, capability);
        if (document.IsEmpty &&
            requirement is ConfigurationRequirement.None or ConfigurationRequirement.Optional)
        {
            return;
        }

        var configurationValidation = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            document,
            scope,
            PublicPluginId.Create(plugin.Manifest.Id!),
            capability.Id);

        if (!configurationValidation.IsValid)
        {
            throw new InvalidOperationException(
                $"Plugin '{plugin.Manifest.Id}' has invalid configuration: " +
                string.Join("; ", configurationValidation.Diagnostics.Select(
                    diagnostic => $"{diagnostic.Code} at {diagnostic.Path}: {diagnostic.Message}")));
        }
    }

    private static ConfigurationContributionResult Contribute(
        IConfigurationPlugin plugin,
        IConfigurationCapability capability,
        ConfigurationTarget target,
        ConfigurationDocument document)
    {
        var context = new ConfigurationContributionContext(
            PublicPluginId.Create(plugin.Manifest.Id!),
            capability.Id,
            target,
            document);

        var contributionResult = capability
            .ContributeAsync(context, CancellationToken.None)
            .AsTask()
            .GetAwaiter()
            .GetResult();

        var validation = ConfigurationContributionResultValidator.Validate(contributionResult, context);
        if (!validation.IsValid)
        {
            throw new InvalidOperationException(
                $"Plugin '{plugin.Manifest.Id}' returned an invalid contribution result: " +
                string.Join("; ", validation.Diagnostics.Select(diagnostic => diagnostic.Message)));
        }

        return contributionResult;
    }

    private static void ApplyContributions(
        ConfigurationContributions target,
        ConfigurationContributionResult result,
        ConfigurationScope scope)
    {
        foreach (var contribution in result.Contributions)
        {
            OcelotContributionMapper.Apply(target, contribution, scope);
        }
    }

    private static ConfigurationRequirement GetConfigurationRequirement(
        IConfigurationPlugin plugin,
        IConfigurationCapability capability) =>
        (plugin.Manifest.Capabilities ?? Array.Empty<PluginCapabilityDescriptor>())
            .FirstOrDefault(candidate => string.Equals(
                candidate.Id,
                capability.Id.Value,
                StringComparison.Ordinal))
            ?.ConfigurationRequirement ?? ConfigurationRequirement.Unspecified;
}
