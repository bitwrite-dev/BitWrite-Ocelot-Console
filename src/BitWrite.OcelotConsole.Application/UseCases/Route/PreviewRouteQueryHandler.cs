using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;

namespace BitWrite.OcelotConsole.Application.UseCases.Route;

public class PreviewRouteQueryHandler
{
    private readonly IRouteRepository _routeRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IPluginRepository _pluginRepository;
    private readonly IConfigurationBuilder _configurationBuilder;
    private readonly IConfigurationCanonicalizer _canonicalizer;
    private readonly ISystemSettingsRepository _systemSettings;

    public PreviewRouteQueryHandler(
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

    public async Task<PreviewRouteResponse?> HandleAsync(PreviewRouteQuery query, CancellationToken cancellationToken = default)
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

        // Build Ocelot configuration for this single route, including the
        // installed Plugin state its capability bindings resolve against.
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

        return new PreviewRouteResponse(canonicalJson);
    }

}
