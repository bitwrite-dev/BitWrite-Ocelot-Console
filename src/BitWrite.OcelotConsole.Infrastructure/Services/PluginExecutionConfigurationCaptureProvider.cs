using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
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
    private readonly IGatewayRepository _gatewayRepository;
    private readonly IConfigurationRevisionStore _revisionStore;

    public PluginExecutionConfigurationCaptureProvider(
        IRouteRepository routeRepository,
        IServiceRepository serviceRepository,
        IPluginRepository pluginRepository,
        IPluginActivationProfileRepository activationProfileRepository,
        IConfigurationPluginCatalog pluginCatalog,
        IGatewayRepository gatewayRepository,
        IConfigurationRevisionStore revisionStore)
    {
        _routeRepository = routeRepository;
        _serviceRepository = serviceRepository;
        _pluginRepository = pluginRepository;
        _activationProfileRepository = activationProfileRepository;
        _pluginCatalog = pluginCatalog;
        _gatewayRepository = gatewayRepository;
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
            var gatewayDeploymentId = await ResolveGatewayDeploymentIdAsync(cancellationToken);

            var r1 = await _revisionStore.GetCurrentAsync(cancellationToken);

            if (r0 == r1)
            {
                return new PluginExecutionConfigurationCapture
                {
                    SourceRevision = r0.ToString(),
                    GatewayDeploymentId = gatewayDeploymentId,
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
                    Plugins = BuildCapturedPlugins(installedPlugins),
                };
            }
        }

        throw new ConfigurationRevisionChangedException(MaxAttempts);
    }

    private async Task<string> ResolveGatewayDeploymentIdAsync(CancellationToken cancellationToken)
    {
        // The product manages exactly one Gateway deployment. More than one
        // registration would make the deployment identity ambiguous, so the
        // capture fails closed rather than guessing.
        var gateways = await _gatewayRepository.GetAllAsync(cancellationToken);

        return gateways.Count switch
        {
            1 => gateways[0].Id.Value.ToString(),
            0 => throw new InvalidOperationException(
                "No Gateway is registered, so the execution plan has no deployment identity."),
            _ => throw new InvalidOperationException(
                "More than one Gateway is registered; the managed Gateway deployment is ambiguous."),
        };
    }

    private IReadOnlyList<CapturedPlugin> BuildCapturedPlugins(IEnumerable<Domain.Aggregates.Plugin.Plugin> installed)
    {
        var manifests = _pluginCatalog.Manifests
            .Where(manifest => manifest?.Id is not null)
            .GroupBy(manifest => manifest.Id!, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var captured = new List<CapturedPlugin>();

        foreach (var plugin in installed)
        {
            if (!manifests.TryGetValue(plugin.Id.Value, out var manifest))
            {
                // No Manifest means no Group or Schema: it cannot participate in
                // the plan, and the order/binding validation reports it.
                continue;
            }

            var implementation = _pluginCatalog.Find(plugin.Id.Value);

            captured.Add(new CapturedPlugin(
                PluginId.Create(manifest.Id!),
                manifest.Group,
                manifest.Version,
                manifest.PackageDigest,
                plugin.Configuration,
                implementation?.GetSchema(ConfigurationScope.Route),
                implementation?.GetSchema(ConfigurationScope.Global),
                manifest.Provides ?? [],
                manifest.Requires ?? []));
        }

        return Array.AsReadOnly(captured.ToArray());
    }
}
