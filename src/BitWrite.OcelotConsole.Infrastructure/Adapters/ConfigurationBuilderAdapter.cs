using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Route;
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

        foreach (var route in routes)
        {
            var contributions = new ConfigurationContributions();
            var sources = new List<ConfigurationContributionSource>();
            var sequence = 0;
            var resolution = CapabilityBindingResolver.Resolve(
                route.CapabilityBindings,
                plugins,
                _catalog);

            if (resolution.Errors.Count > 0)
            {
                throw new InvalidOperationException(
                    string.Join("; ", resolution.Errors.Select(error => error.Message)));
            }

            foreach (var warning in resolution.Warnings)
            {
                _logger?.LogWarning("{WarningCode}: {WarningMessage}", warning.Code, warning.Message);
            }

            foreach (var resolved in resolution.Resolved)
            {
                var capability = resolved.Capability;
                if (capability is null)
                {
                    continue;
                }

                var schema = capability.GetSchema(ConfigurationScope.Route);
                if (schema is null)
                {
                    continue;
                }

                var document = ResolveEffectiveConfiguration(
                    resolved.Plugin,
                    schema,
                    resolved.InstalledPlugin.Configuration,
                    resolved.Binding.Configuration);
                ValidateConfiguration(
                    resolved.Plugin,
                    capability,
                    schema,
                    document,
                    ConfigurationScope.Route);
                var contributionResult = Contribute(
                    resolved.Plugin,
                    capability,
                    ConfigurationTarget.ForRoute(route.Id.ToString()),
                    document);
                CollectContributions(
                    sources,
                    resolved.Plugin,
                    capability,
                    contributionResult,
                    ref sequence);
            }

            ApplyResolvedContributions(contributions, sources, ConfigurationScope.Route);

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
        var sources = new List<ConfigurationContributionSource>();
        var sequence = 0;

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

            foreach (var capability in plugin.ConfigurationCapabilities)
            {
                var schema = capability.GetSchema(ConfigurationScope.Global);
                if (schema is null)
                {
                    continue;
                }

                var document = ResolveEffectiveConfiguration(
                    plugin,
                    schema,
                    installed.Configuration,
                    resourceOverride: null);
                ValidateConfiguration(plugin, capability, schema, document, ConfigurationScope.Global);
                var contributionResult = Contribute(
                    plugin,
                    capability,
                    ConfigurationTarget.Global,
                    document);
                CollectContributions(
                    sources,
                    plugin,
                    capability,
                    contributionResult,
                    ref sequence);
            }
        }

        ApplyResolvedContributions(contributions, sources, ConfigurationScope.Global);

        return contributions.HasSettings ? contributions : null;
    }

    private static ConfigurationDocument ResolveEffectiveConfiguration(
        IConfigurationPlugin plugin,
        ConfigurationSchema schema,
        string? pluginConfiguration,
        string? resourceOverride)
    {
        // Precedence: resource override, then Plugin-wide configuration, then
        // the Plugin default. Each layer replaces the previous one rather than
        // merging, so an explicit configuration is never silently completed.
        var configuration = !string.IsNullOrWhiteSpace(resourceOverride)
            ? resourceOverride
            : !string.IsNullOrWhiteSpace(pluginConfiguration)
                ? pluginConfiguration
                : schema.DefaultConfiguration;

        return ParseConfiguration(configuration, plugin.Manifest.Id!);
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

    private static void CollectContributions(
        List<ConfigurationContributionSource> target,
        IConfigurationPlugin plugin,
        IConfigurationCapability capability,
        ConfigurationContributionResult result,
        ref int sequence)
    {
        foreach (var contribution in result.Contributions)
        {
            target.Add(new ConfigurationContributionSource(
                plugin.Manifest.Id!,
                capability.Id.Value,
                sequence++,
                contribution));
        }
    }

    private static void ApplyResolvedContributions(
        ConfigurationContributions target,
        IReadOnlyList<ConfigurationContributionSource> sources,
        ConfigurationScope scope)
    {
        foreach (var contribution in ConfigurationContributionResolver.Resolve(sources))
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
