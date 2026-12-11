using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;

namespace BitWrite.OcelotConsole.Application.UseCases.Route;

public class GetEffectiveRouteQueryHandler
{
    private readonly IRouteRepository _routeRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IPluginRepository _pluginRepository;
    private readonly IConfigurationBuilder _configurationBuilder;
    private readonly IConfigurationCanonicalizer _canonicalizer;
    private readonly ISystemSettingsRepository _systemSettings;

    public GetEffectiveRouteQueryHandler(
        IRouteRepository routeRepository,
        IServiceRepository serviceRepository,
        IPluginRepository pluginRepository,
        IConfigurationBuilder configurationBuilder,
        IConfigurationCanonicalizer canonicalizer,
        ISystemSettingsRepository systemSettings)
    {
        _routeRepository = routeRepository;
        _serviceRepository = serviceRepository;
        _pluginRepository = pluginRepository;
        _configurationBuilder = configurationBuilder;
        _canonicalizer = canonicalizer;
        _systemSettings = systemSettings;
    }

    public async Task<GetEffectiveRouteResponse?> HandleAsync(GetEffectiveRouteQuery query, CancellationToken cancellationToken = default)
    {
        var route = await _routeRepository.GetAsync(query.Id, cancellationToken);
        if (route == null)
            return null;

        // Validate service exists
        var service = await _serviceRepository.GetAsync(route.ServiceId, cancellationToken);
        if (service == null)
        {
            throw new InvalidOperationException($"Service {route.ServiceId} not found");
        }

        // Build Ocelot configuration for this single route (effective config
        // includes all validation), resolving capability bindings against the
        // installed Plugin state.
        var routeConfig = RouteConfigurationMapper.Map(route);
        var plugins = await _pluginRepository.GetAllAsync(cancellationToken);
        var ocelotConfig = _configurationBuilder.BuildConfiguration(
            new List<RouteConfiguration> { routeConfig },
            new DomainGlobalConfig { BaseUrl = "", RequestIdKey = "" },
            (await _systemSettings.GetAsync(cancellationToken)).OcelotVersion!,
            plugins,
            new[] { service });

        // Canonicalize and return JSON
        var canonicalJson = _canonicalizer.CanonicalizeJson(ocelotConfig);

        return new GetEffectiveRouteResponse(canonicalJson);
    }

}
