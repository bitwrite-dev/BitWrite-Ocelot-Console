using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Infrastructure.Services;

/// <summary>
/// Repository-backed provider of the PE-04.06 configuration capture.
/// </summary>
/// <remarks>
/// <para>
/// Uses the optimistic consistency protocol owned by PE-05.02: read revision R0,
/// load every record, read R1, accept only when R0 equals R1. A concurrent
/// mutation advances the revision, so the capture retries and finally fails with
/// <see cref="ConfigurationRevisionChangedException"/> rather than returning
/// data from mixed revisions.
/// </para>
/// <para>
/// The provider only gathers data. Activation resolution, effective
/// configuration, ordering and plan construction remain in PE-04.06/PE-05.03.
/// </para>
/// </remarks>
public sealed class PluginExecutionConfigurationCaptureProvider :
    IPluginExecutionConfigurationCaptureProvider
{
    /// <summary>The bounded number of capture attempts.</summary>
    public const int MaxAttempts = 3;

    private readonly IRouteRepository _routeRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IPluginRepository _pluginRepository;
    private readonly IPluginActivationProfileRepository _activationProfileRepository;
    private readonly IConfigurationPluginCatalog _pluginCatalog;
    private readonly IPluginConfigurationSchemaProvider? _packageSchemas;
    private readonly IPluginDefaultConfigurationRepository _defaultConfigurations;
    private readonly IEnvironmentContext _environmentContext;
    private readonly IConfigurationRevisionStore _revisionStore;

    public PluginExecutionConfigurationCaptureProvider(
        IRouteRepository routeRepository,
        IServiceRepository serviceRepository,
        IPluginRepository pluginRepository,
        IPluginActivationProfileRepository activationProfileRepository,
        IConfigurationPluginCatalog pluginCatalog,
        IEnvironmentContext environmentContext,
        IConfigurationRevisionStore revisionStore,
        IPluginDefaultConfigurationRepository defaultConfigurations,
        IPluginConfigurationSchemaProvider? packageSchemas = null)
    {
        _routeRepository = routeRepository;
        _serviceRepository = serviceRepository;
        _pluginRepository = pluginRepository;
        _activationProfileRepository = activationProfileRepository;
        _pluginCatalog = pluginCatalog;
        _packageSchemas = packageSchemas;
        _defaultConfigurations = defaultConfigurations ?? throw new ArgumentNullException(nameof(defaultConfigurations));
        _environmentContext = environmentContext;
        _revisionStore = revisionStore;
    }

    /// <inheritdoc />
    public async Task<PluginExecutionConfigurationCapture> CaptureAsync(
        CancellationToken cancellationToken = default)
    {
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var r0 = await _revisionStore.GetCurrentAsync(cancellationToken);

            var routes = await _routeRepository.GetAllAsync(cancellationToken);
            var services = await _serviceRepository.GetAllAsync(cancellationToken);
            var installedPlugins = await _pluginRepository.GetAllAsync(cancellationToken);
            var activationProfile = await _activationProfileRepository.GetAsync(cancellationToken);
            var capturedPlugins = await BuildCapturedPluginsAsync(
                installedPlugins,
                activationProfile,
                routes,
                services,
                cancellationToken);

            var r1 = await _revisionStore.GetCurrentAsync(cancellationToken);

            if (r0 == r1)
            {
                return new PluginExecutionConfigurationCapture
                {
                    SourceRevision = r0.ToString(),
                    GatewayDeploymentId = _environmentContext.Current.Value,
                    ActivationProfile = activationProfile,
                    Routes = Array.AsReadOnly(routes
                        .Select(route => new CapturedRoute(
                            route.Key,
                            route.ServiceId.Value.ToString(),
                            Array.AsReadOnly(route.PluginBindings.ToArray())))
                        .ToArray()),
                    Services = Array.AsReadOnly(services
                        .Select(service => new CapturedService(
                            service.Id.Value.ToString(),
                            Array.AsReadOnly(service.PluginBindings.ToArray())))
                        .ToArray()),
                    Plugins = capturedPlugins,
                };
            }
        }

        throw new ConfigurationRevisionChangedException(MaxAttempts);
    }

    private async Task<IReadOnlyList<CapturedPlugin>> BuildCapturedPluginsAsync(
        IEnumerable<Domain.Aggregates.Plugin.Plugin> registered,
        PluginActivationProfile activationProfile,
        IReadOnlyList<Route> routes,
        IReadOnlyList<Service> services,
        CancellationToken cancellationToken)
    {
        var captured = new List<CapturedPlugin>();

        foreach (var plugin in registered)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var metadata = plugin.Metadata;
            var group = metadata.Group == Domain.Aggregates.Plugin.PluginRegistrationGroup.Gateway
                ? PluginGroup.Gateway
                : PluginGroup.ServiceRoute;
            var isGatewayEnabled = group == PluginGroup.Gateway &&
                PluginActivationResolver.Resolve(
                    group,
                    DomainPluginId.From(plugin.Id.Value),
                    activationProfile) == PluginActivation.Enabled;
            var hasExactPackage =
                !string.IsNullOrWhiteSpace(metadata.PackageId) &&
                !string.IsNullOrWhiteSpace(metadata.PackageDigest);
            var isServiceRouteEnabled = group == PluginGroup.ServiceRoute &&
                routes.Any(route =>
                {
                    var serviceBindings = services.FirstOrDefault(service =>
                        string.Equals(
                            service.Id.Value.ToString(),
                            route.ServiceId.Value.ToString(),
                            StringComparison.Ordinal))?.PluginBindings;
                    return PluginActivationResolver.Resolve(
                        group,
                        DomainPluginId.From(plugin.Id.Value),
                        activationProfile,
                        serviceBindings,
                        route.PluginBindings) == PluginActivation.Enabled;
                });

            // Inactive Plugins are not part of the Execution Plan and must not
            // make Snapshot creation depend on package/schema availability.
            // Active package-backed Plugins resolve schemas from their exact
            // registered package and never fall back to the local catalog.
            var usePackageSchemas = hasExactPackage &&
                (group == PluginGroup.Gateway ? isGatewayEnabled : isServiceRouteEnabled);
            var implementation = usePackageSchemas ||
                                 (hasExactPackage && !isGatewayEnabled && group == PluginGroup.Gateway) ||
                                 (hasExactPackage && !isServiceRouteEnabled && group == PluginGroup.ServiceRoute)
                ? null
                : _pluginCatalog.Find(plugin.Id.Value);

            ConfigurationSchema? gatewaySchema = null;
            ConfigurationSchema? serviceSchema = null;
            ConfigurationSchema? routeSchema = null;

            if (usePackageSchemas)
            {
                if (_packageSchemas is null)
                {
                    throw new InvalidOperationException(
                        $"The exact-package configuration schema provider is unavailable for registered Plugin '{plugin.Id.Value}'.");
                }

                if (group == PluginGroup.Gateway)
                {
                    gatewaySchema = await _packageSchemas.GetSchemaAsync(
                        plugin.Id.Value,
                        metadata.PackageId!,
                        metadata.Version,
                        metadata.PackageDigest!,
                        ConfigurationScope.Gateway,
                        cancellationToken);
                }
                else
                {
                    routeSchema = await _packageSchemas.GetSchemaAsync(
                        plugin.Id.Value,
                        metadata.PackageId!,
                        metadata.Version,
                        metadata.PackageDigest!,
                        ConfigurationScope.Route,
                        cancellationToken);
                    serviceSchema = await _packageSchemas.GetSchemaAsync(
                        plugin.Id.Value,
                        metadata.PackageId!,
                        metadata.Version,
                        metadata.PackageDigest!,
                        ConfigurationScope.Service,
                        cancellationToken);
                }
            }
            else if (group == PluginGroup.Gateway)
            {
                gatewaySchema = isGatewayEnabled
                    ? implementation?.GetSchema(ConfigurationScope.Gateway)
                    : null;
            }
            else
            {
                routeSchema = implementation?.GetSchema(ConfigurationScope.Route);
                serviceSchema = implementation?.GetSchema(ConfigurationScope.Service);
            }

            string? pluginDefaultConfiguration = null;
            if (isServiceRouteEnabled)
            {
                var storedDefault = await _defaultConfigurations.GetAsync(
                    plugin.Id.Value,
                    cancellationToken);
                if (storedDefault is not null &&
                    plugin.RegistrationIncarnation == storedDefault.RegistrationIncarnation)
                {
                    pluginDefaultConfiguration = storedDefault.Configuration;
                }
            }

            captured.Add(new CapturedPlugin(
                PluginId.Create(plugin.Id.Value),
                group,
                metadata.Version,
                metadata.PackageDigest,
                activationProfile.GetGatewayPluginConfiguration(plugin.Id),
                routeSchema,
                serviceSchema,
                gatewaySchema,
                metadata.Provides,
                metadata.Requires,
                metadata.Compatibility.SupportedOcelotVersions,
                pluginDefaultConfiguration));
        }

        return Array.AsReadOnly(captured.ToArray());
    }
}
