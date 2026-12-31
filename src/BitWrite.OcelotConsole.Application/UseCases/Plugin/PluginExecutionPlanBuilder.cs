using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Stable diagnostic codes produced while building an Execution Plan.
/// </summary>
public static class PluginPlanBuildDiagnosticCodes
{
    public const string SourceRevisionMissing = "PLAN_SOURCE_REVISION_MISSING";
    public const string DeploymentIdMissing = "PLAN_DEPLOYMENT_ID_MISSING";
    public const string PluginDuplicate = "PLAN_PLUGIN_DUPLICATE";
    public const string RouteKeyInvalid = "PLAN_ROUTE_KEY_INVALID";
    public const string RouteKeyDuplicate = "PLAN_ROUTE_KEY_DUPLICATE";
    public const string PackageVersionInvalid = "PLAN_PACKAGE_VERSION_INVALID";
    public const string ContentDigestMissing = "PLAN_CONTENT_DIGEST_MISSING";
    public const string ConfigurationInvalid = "PLAN_CONFIGURATION_INVALID";
    public const string ConfigurationNotAccepted = "PLAN_CONFIGURATION_NOT_ACCEPTED";
    public const string ConfigurationRequired = "PLAN_CONFIGURATION_REQUIRED";
}

/// <summary>
/// The outcome of building an Execution Plan.
/// </summary>
/// <remarks>
/// Invariant: <see cref="IsValid"/> is true only when <see cref="Plan"/> is a
/// complete non-null plan and there is no error diagnostic. Any failure yields a
/// null plan; a partially valid plan is never returned.
/// </remarks>
public sealed record PluginExecutionPlanBuildResult(
    PluginExecutionPlan? Plan,
    IReadOnlyList<PluginPlanDiagnostic> Diagnostics,
    string SourceRevision,
    bool IsValid);

/// <summary>
/// Builds the immutable Gateway-level Plugin Execution Plan from one capture.
/// </summary>
/// <remarks>
/// The builder composes the approved Task 3–5 contracts: activation resolution,
/// effective configuration resolution, and strict order / Manifest validation.
/// It performs no Runtime initialization, no per-request work, and no Snapshot
/// serialization.
/// </remarks>
public static class PluginExecutionPlanBuilder
{
    public static PluginExecutionPlanBuildResult Build(PluginExecutionConfigurationCapture capture)
    {
        ArgumentNullException.ThrowIfNull(capture);

        var diagnostics = new List<PluginPlanDiagnostic>();

        if (string.IsNullOrWhiteSpace(capture.SourceRevision))
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                PluginPlanBuildDiagnosticCodes.SourceRevisionMissing,
                "The configuration capture has no source revision."));
        }

        if (string.IsNullOrWhiteSpace(capture.GatewayDeploymentId))
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                PluginPlanBuildDiagnosticCodes.DeploymentIdMissing,
                "The configuration capture has no Gateway deployment identity."));
        }

        var plugins = IndexPlugins(capture.Plugins, diagnostics);
        var knownPlugins = plugins.Values
            .Select(plugin => new KnownPlugin(plugin.PluginId, plugin.Group))
            .ToList();
        var profile = capture.ActivationProfile ?? PluginActivationProfile.Create();

        var gatewayPlugins = BuildGatewaySection(
            plugins,
            knownPlugins,
            profile,
            diagnostics);

        var serviceRoutePlans = BuildServiceRoutePlans(
            capture,
            plugins,
            knownPlugins,
            profile,
            diagnostics);

        if (diagnostics.Count > 0)
        {
            return new PluginExecutionPlanBuildResult(
                null,
                diagnostics,
                capture.SourceRevision ?? string.Empty,
                false);
        }

        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            capture.GatewayDeploymentId,
            gatewayPlugins,
            serviceRoutePlans);

        return new PluginExecutionPlanBuildResult(
            plan,
            diagnostics,
            capture.SourceRevision,
            true);
    }

    private static List<PluginExecutionEntry> BuildGatewaySection(
        IReadOnlyDictionary<string, CapturedPlugin> plugins,
        IReadOnlyList<KnownPlugin> knownPlugins,
        PluginActivationProfile profile,
        List<PluginPlanDiagnostic> diagnostics)
    {
        var active = new List<PluginPlanEntry>();

        foreach (var plugin in plugins.Values.Where(plugin => plugin.Group == PluginGroup.Gateway))
        {
            var activation = PluginActivationResolver.Resolve(
                PluginGroup.Gateway,
                ToDomainId(plugin.PluginId),
                profile);

            if (activation == PluginActivation.Enabled)
            {
                active.Add(ToPlanEntry(plugin));
            }
        }

        var order = PluginExecutionValidator.Validate(
            PluginGroup.Gateway,
            profile.GatewayPluginOrder.Select(ToSdkId).ToList(),
            active,
            knownPlugins);
        diagnostics.AddRange(order.Diagnostics);

        var entries = new List<PluginExecutionEntry>();
        foreach (var pluginId in order.EffectiveOrder)
        {
            var plugin = plugins[pluginId.Value];
            var entry = BuildEntry(
                plugin,
                PluginGroup.Gateway,
                gatewayConfiguration: plugin.GatewayConfiguration,
                diagnostics);
            if (entry is not null)
            {
                entries.Add(entry);
            }
        }

        return entries;
    }

    private static List<ServiceRoutePluginPlan> BuildServiceRoutePlans(
        PluginExecutionConfigurationCapture capture,
        IReadOnlyDictionary<string, CapturedPlugin> plugins,
        IReadOnlyList<KnownPlugin> knownPlugins,
        PluginActivationProfile profile,
        List<PluginPlanDiagnostic> diagnostics)
    {
        var plans = new List<ServiceRoutePluginPlan>();
        var seenRouteKeys = new HashSet<string>(StringComparer.Ordinal);
        var order = profile.ServiceRoutePluginOrder.Select(ToSdkId).ToList();

        foreach (var route in capture.Routes ?? [])
        {
            if (route is null)
            {
                continue;
            }

            var routeKey = route.RouteKey?.Trim();
            if (string.IsNullOrEmpty(routeKey))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanBuildDiagnosticCodes.RouteKeyInvalid,
                    "A captured Route has no Route.Key."));
                continue;
            }

            if (!seenRouteKeys.Add(routeKey))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanBuildDiagnosticCodes.RouteKeyDuplicate,
                    $"Route key '{routeKey}' has more than one execution plan."));
                continue;
            }

            var serviceBindings = FindServiceBindings(capture.Services, route.ServiceId);
            var active = new List<PluginPlanEntry>();

            foreach (var plugin in plugins.Values.Where(plugin => plugin.Group == PluginGroup.ServiceRoute))
            {
                var activation = PluginActivationResolver.Resolve(
                    PluginGroup.ServiceRoute,
                    ToDomainId(plugin.PluginId),
                    profile,
                    serviceBindings,
                    route.PluginBindings);

                if (activation == PluginActivation.Enabled)
                {
                    active.Add(ToPlanEntry(plugin));
                }
            }

            var routeOrder = PluginExecutionValidator.Validate(
                PluginGroup.ServiceRoute,
                order,
                active,
                knownPlugins);
            diagnostics.AddRange(routeOrder.Diagnostics);

            var entries = new List<PluginExecutionEntry>();
            foreach (var pluginId in routeOrder.EffectiveOrder)
            {
                var plugin = plugins[pluginId.Value];
                var entry = BuildEntry(
                    plugin,
                    PluginGroup.ServiceRoute,
                    gatewayConfiguration: null,
                    diagnostics,
                    serviceBindings,
                    route.PluginBindings);
                if (entry is not null)
                {
                    entries.Add(entry);
                }
            }

            plans.Add(new ServiceRoutePluginPlan(routeKey, entries));
        }

        return plans;
    }

    private static PluginExecutionEntry? BuildEntry(
        CapturedPlugin plugin,
        PluginGroup group,
        string? gatewayConfiguration,
        List<PluginPlanDiagnostic> diagnostics,
        IReadOnlyList<PluginBinding>? serviceBindings = null,
        IReadOnlyList<PluginBinding>? routeBindings = null)
    {
        var effective = PluginConfigurationResolver.Resolve(
            group,
            ToDomainId(plugin.PluginId),
            plugin.GatewaySchema,
            plugin.ServiceSchema,
            plugin.RouteSchema,
            gatewayConfiguration,
            serviceBindings,
            routeBindings,
            plugin.PluginDefaultConfiguration);

        foreach (var code in effective.Diagnostics)
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                code,
                $"Plugin '{plugin.PluginId.Value}' configuration could not be resolved.",
                plugin.PluginId));
        }

        if (effective.Requirement == ConfigurationRequirement.Unspecified)
        {
            return null;
        }

        if (!ConfigurationDocument.TryFromJson(effective.Json, out var document, out var error))
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                PluginPlanBuildDiagnosticCodes.ConfigurationInvalid,
                $"Plugin '{plugin.PluginId.Value}' configuration is not valid JSON: {error}",
                plugin.PluginId));
            return null;
        }

        if (effective.Requirement == ConfigurationRequirement.None)
        {
            if (!document.IsEmpty)
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanBuildDiagnosticCodes.ConfigurationNotAccepted,
                    $"Plugin '{plugin.PluginId.Value}' does not accept configuration but one was supplied.",
                    plugin.PluginId));
                return null;
            }
        }
        else if (effective.Requirement == ConfigurationRequirement.Required && document.IsEmpty)
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                PluginPlanBuildDiagnosticCodes.ConfigurationRequired,
                $"Plugin '{plugin.PluginId.Value}' requires configuration but none was resolved.",
                plugin.PluginId));
            return null;
        }

        if (effective.Schema is null)
        {
            if (effective.Requirement != ConfigurationRequirement.None || !document.IsEmpty)
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanBuildDiagnosticCodes.ConfigurationNotAccepted,
                    $"Plugin '{plugin.PluginId.Value}' has configuration but no configuration schema is available.",
                    plugin.PluginId));
                return null;
            }

            if (string.IsNullOrWhiteSpace(plugin.PackageVersion) ||
                !SemanticVersion.TryParse(plugin.PackageVersion, out var schemaLessVersion))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanBuildDiagnosticCodes.PackageVersionInvalid,
                    $"Plugin '{plugin.PluginId.Value}' has no valid exact package version.",
                    plugin.PluginId));
                return null;
            }

            if (string.IsNullOrWhiteSpace(plugin.ContentDigest))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanBuildDiagnosticCodes.ContentDigestMissing,
                    $"Plugin '{plugin.PluginId.Value}' has no package content digest.",
                    plugin.PluginId));
                return null;
            }

            return new PluginExecutionEntry(
                plugin.PluginId,
                schemaLessVersion!,
                plugin.ContentDigest,
                RuntimeConfiguration.Empty);
        }

        if (effective.Requirement != ConfigurationRequirement.None)
        {
            var validationScope = effective.Source switch
            {
                PluginConfigurationSource.Service => ConfigurationScope.Service,
                PluginConfigurationSource.PluginDefaultConfiguration => ConfigurationScope.Service,
                PluginConfigurationSource.Route => ConfigurationScope.Route,
                PluginConfigurationSource.GatewaySettings => ConfigurationScope.Gateway,
                _ => group == PluginGroup.Gateway
                    ? ConfigurationScope.Gateway
                    : ConfigurationScope.Route,
            };
            var validation = ConfigurationSchemaValidator.ValidateConfiguration(
                effective.Schema,
                document,
                validationScope,
                plugin.PluginId);

            foreach (var diagnostic in validation.Diagnostics)
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    diagnostic.Code,
                    diagnostic.Message,
                    plugin.PluginId));
            }

            if (!validation.IsValid)
            {
                return null;
            }
        }

        if (string.IsNullOrWhiteSpace(plugin.PackageVersion) ||
            !SemanticVersion.TryParse(plugin.PackageVersion, out var packageVersion))
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                PluginPlanBuildDiagnosticCodes.PackageVersionInvalid,
                $"Plugin '{plugin.PluginId.Value}' has no valid exact package version.",
                plugin.PluginId));
            return null;
        }

        if (string.IsNullOrWhiteSpace(plugin.ContentDigest))
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                PluginPlanBuildDiagnosticCodes.ContentDigestMissing,
                $"Plugin '{plugin.PluginId.Value}' has no package content digest.",
                plugin.PluginId));
            return null;
        }

        if (!RuntimeConfiguration.TryFromJson(effective.Json, out var runtimeConfiguration, out _))
        {
            diagnostics.Add(new PluginPlanDiagnostic(
                PluginPlanBuildDiagnosticCodes.ConfigurationInvalid,
                $"Plugin '{plugin.PluginId.Value}' configuration is not valid Runtime JSON.",
                plugin.PluginId));
            return null;
        }

        return new PluginExecutionEntry(
            plugin.PluginId,
            packageVersion,
            plugin.ContentDigest,
            runtimeConfiguration);
    }

    private static Dictionary<string, CapturedPlugin> IndexPlugins(
        IReadOnlyList<CapturedPlugin>? plugins,
        List<PluginPlanDiagnostic> diagnostics)
    {
        var byId = new Dictionary<string, CapturedPlugin>(StringComparer.Ordinal);

        foreach (var plugin in plugins ?? [])
        {
            if (plugin is null || plugin.PluginId is null)
            {
                continue;
            }

            if (!byId.TryAdd(plugin.PluginId.Value, plugin))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanBuildDiagnosticCodes.PluginDuplicate,
                    $"Plugin '{plugin.PluginId.Value}' appears more than once in the capture.",
                    plugin.PluginId));
            }
        }

        return byId;
    }

    private static IReadOnlyList<PluginBinding>? FindServiceBindings(
        IReadOnlyList<CapturedService>? services,
        string serviceId) =>
        services?.FirstOrDefault(service =>
            service is not null &&
            string.Equals(service.ServiceId, serviceId, StringComparison.Ordinal))?
            .PluginBindings;

    private static PluginPlanEntry ToPlanEntry(CapturedPlugin plugin) =>
        new(
            plugin.PluginId,
            plugin.Provides ?? [],
            plugin.Requires ?? []);

    private static DomainPluginId ToDomainId(PluginId pluginId) =>
        DomainPluginId.From(pluginId.Value);

    private static PluginId ToSdkId(DomainPluginId pluginId) =>
        PluginId.Create(pluginId.Value);
}
