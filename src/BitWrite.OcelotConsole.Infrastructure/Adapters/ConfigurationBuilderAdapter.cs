using System.Text.Json;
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
    private const string RateLimitingContributionKey = "bitwrite.rate-limiting";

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
        var contributions = ResolveContributions(routes, plugins);
        return _domainBuilder.BuildConfiguration(routes, globalConfig, ocelotVersion, contributions);
    }

    public ConfigurationHash CalculateConfigurationHash(OcelotConfiguration configuration)
    {
        return _domainBuilder.CalculateConfigurationHash(configuration);
    }

    private IReadOnlyDictionary<RouteId, ConfigurationContributions> ResolveContributions(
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

                var capability = plugin.ConfigurationCapabilities
                    .FirstOrDefault(candidate => candidate.GetSchema(ConfigurationScope.Route) is not null);

                if (capability is null)
                {
                    continue;
                }

                var schema = capability.GetSchema(ConfigurationScope.Route);
                if (schema is null)
                {
                    continue;
                }

                var effectiveConfiguration = string.IsNullOrWhiteSpace(binding.Configuration)
                    ? installed.Configuration
                    : binding.Configuration;

                if (!ConfigurationDocument.TryFromJson(effectiveConfiguration, out var document, out var error))
                {
                    throw new InvalidOperationException(
                        $"Plugin '{binding.PluginId.Value}' has invalid configuration: {error}");
                }

                var requirement = (plugin.Manifest.Capabilities ?? Array.Empty<PluginCapabilityDescriptor>())
                    .FirstOrDefault(candidate => string.Equals(
                        candidate.Id,
                        capability.Id.Value,
                        StringComparison.Ordinal))
                    ?.ConfigurationRequirement ?? ConfigurationRequirement.Unspecified;

                if (!document.IsEmpty ||
                    requirement is ConfigurationRequirement.Required or ConfigurationRequirement.Unspecified)
                {
                    var configurationValidation = ConfigurationSchemaValidator.ValidateConfiguration(
                        schema,
                        document,
                        ConfigurationScope.Route,
                        PublicPluginId.Create(plugin.Manifest.Id!),
                        capability.Id);

                    if (!configurationValidation.IsValid)
                    {
                        throw new InvalidOperationException(
                            $"Plugin '{binding.PluginId.Value}' has invalid configuration: " +
                            string.Join("; ", configurationValidation.Diagnostics.Select(
                                diagnostic => $"{diagnostic.Code} at {diagnostic.Path}: {diagnostic.Message}")));
                    }
                }

                var context = new ConfigurationContributionContext(
                    PublicPluginId.Create(plugin.Manifest.Id!),
                    capability.Id,
                    ConfigurationTarget.ForRoute(route.Id.ToString()),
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
                        $"Plugin '{binding.PluginId.Value}' returned an invalid contribution result: " +
                        string.Join("; ", validation.Diagnostics.Select(diagnostic => diagnostic.Message)));
                }

                ApplyContributions(contributions, contributionResult);
            }

            if (contributions.RateLimitOptions is not null)
            {
                result[route.Id] = contributions;
            }
        }

        return result;
    }

    private static void ApplyContributions(
        ConfigurationContributions target,
        ConfigurationContributionResult result)
    {
        foreach (var contribution in result.Contributions)
        {
            if (!string.Equals(contribution.Key.Value, RateLimitingContributionKey, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"Configuration contribution key '{contribution.Key.Value}' is not supported.");
            }

            if (contribution.Value.ValueKind != JsonValueKind.Object ||
                !contribution.Value.TryGetProperty("limit", out var limitElement) ||
                !limitElement.TryGetInt32(out var limit) ||
                limit <= 0 ||
                !contribution.Value.TryGetProperty("period", out var periodElement) ||
                periodElement.ValueKind != JsonValueKind.String ||
                string.IsNullOrWhiteSpace(periodElement.GetString()))
            {
                continue;
            }

            target.RateLimitOptions = new OcelotRateLimitOptions
            {
                EnableRateLimiting = true,
                Limit = limit,
                Period = periodElement.GetString()!
            };
        }
    }
}
