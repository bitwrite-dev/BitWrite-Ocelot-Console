using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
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
        IReadOnlyList<DomainPlugin>? plugins = null,
        IReadOnlyList<Service>? services = null)
    {
        var routeContributions = ResolveRouteContributions(routes, plugins, services);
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
        IReadOnlyList<DomainPlugin>? plugins,
        IReadOnlyList<Service>? services)
    {
        var result = new Dictionary<RouteId, ConfigurationContributions>();

        foreach (var route in routes)
        {
            var contributions = new ConfigurationContributions();
            var sources = new List<ConfigurationContributionSource>();
            var sequence = 0;
            var serviceBindings = services?
                .FirstOrDefault(service => service.Id.Value == route.ServiceId.Value)?
                .PluginBindings;
            var resolution = PluginBindingResolver.Resolve(
                route.PluginBindings,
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
                var plugin = resolved.Plugin;
                var effective = PluginConfigurationResolver.Resolve(
                    plugin.Manifest.Group,
                    resolved.Binding.PluginId,
                    plugin.GetSchema(ConfigurationScope.Gateway),
                    plugin.GetSchema(ConfigurationScope.Service),
                    plugin.GetSchema(ConfigurationScope.Route),
                    serviceBindings: serviceBindings,
                    routeBindings: route.PluginBindings);
                ReportConfigurationDiagnostics(effective, plugin.Manifest.Id);

                if (effective.Schema is null)
                {
                    continue;
                }

                EnsureValidRequirement(effective, plugin.Manifest.Id);

                var document = ParseConfiguration(effective.Json, plugin.Manifest.Id!);
                ValidateConfiguration(
                    plugin,
                    effective.Schema,
                    document,
                    effective.Source == PluginConfigurationSource.Service
                        ? ConfigurationScope.Service
                        : ConfigurationScope.Route);
                var contributionResult = Contribute(
                    plugin,
                    ConfigurationTarget.ForRoute(route.Id.ToString()),
                    document);
                CollectContributions(
                    sources,
                    plugin,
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

        foreach (var registered in plugins.OrderBy(plugin => plugin.Id.Value, StringComparer.Ordinal))
        {
            var plugin = _catalog.Find(registered.Id.Value);
            if (plugin is null)
            {
                _logger?.LogWarning(
                    "Plugin {PluginId} is registered but not available on this host.",
                    registered.Id.Value);
                continue;
            }

            var effective = PluginConfigurationResolver.Resolve(
                plugin.Manifest.Group,
                registered.Id,
                plugin.GetSchema(ConfigurationScope.Gateway),
                plugin.GetSchema(ConfigurationScope.Service),
                plugin.GetSchema(ConfigurationScope.Global));
            ReportConfigurationDiagnostics(effective, plugin.Manifest.Id);
            EnsureValidRequirement(effective, plugin.Manifest.Id);

            if (effective.Schema is not null)
            {
                var document = ParseConfiguration(effective.Json, plugin.Manifest.Id!);
                ValidateConfiguration(plugin, effective.Schema, document, ConfigurationScope.Global);
                var contributionResult = Contribute(
                    plugin,
                    ConfigurationTarget.Global,
                    document);
                CollectContributions(
                    sources,
                    plugin,
                    contributionResult,
                    ref sequence);
            }
        }

        ApplyResolvedContributions(contributions, sources, ConfigurationScope.Global);

        return contributions.HasSettings ? contributions : null;
    }


    private void ReportConfigurationDiagnostics(
        EffectivePluginConfiguration effective,
        string? pluginId)
    {
        foreach (var diagnostic in effective.Diagnostics)
        {
            _logger?.LogWarning(
                "{DiagnosticCode}: Plugin {PluginId} configuration resolution",
                diagnostic,
                pluginId);
        }
    }

    private static void EnsureValidRequirement(
        EffectivePluginConfiguration effective,
        string? pluginId)
    {
        if (effective.Diagnostics.Contains(PluginConfigurationResolver.InvalidRequirement))
        {
            throw new InvalidOperationException(
                $"Plugin '{pluginId}' configuration schema must declare a configuration " +
                "requirement of None, Optional, or Required.");
        }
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
        ConfigurationSchema schema,
        ConfigurationDocument document,
        ConfigurationScope scope)
    {
        var requirement = schema.ConfigurationRequirement;
        if (document.IsEmpty &&
            requirement is ConfigurationRequirement.None or ConfigurationRequirement.Optional)
        {
            return;
        }

        var configurationValidation = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            document,
            scope,
            PublicPluginId.Create(plugin.Manifest.Id!));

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
        ConfigurationTarget target,
        ConfigurationDocument document)
    {
        var context = new ConfigurationContributionContext(
            PublicPluginId.Create(plugin.Manifest.Id!),
            target,
            document);

        var contributionResult = plugin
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
        ConfigurationContributionResult result,
        ref int sequence)
    {
        foreach (var contribution in result.Contributions)
        {
            target.Add(new ConfigurationContributionSource(
                plugin.Manifest.Id!,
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

}
