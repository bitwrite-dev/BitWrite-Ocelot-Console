using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.Extensions.Logging;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;

namespace BitWrite.OcelotConsole.Application.UseCases.Route;

public class CreateRouteCommandHandler
{
    private readonly IRouteRepository _routeRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IPluginRepository _plugins;
    private readonly IFencedDistributedLock _fencedLock;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly ILogger<CreateRouteCommandHandler>? _logger;

    public CreateRouteCommandHandler(
        IRouteRepository routeRepository,
        IServiceRepository serviceRepository,
        IPluginRepository plugins,
        IFencedDistributedLock fencedLock,
        IDomainEventDispatcher eventDispatcher,
        ILogger<CreateRouteCommandHandler>? logger = null)
    {
        _routeRepository = routeRepository;
        _serviceRepository = serviceRepository;
        _plugins = plugins;
        _fencedLock = fencedLock;
        _eventDispatcher = eventDispatcher;
        _logger = logger;
    }

    public async Task<RouteResponse> HandleAsync(CreateRouteCommand command, CancellationToken cancellationToken = default)
    {
        var service = await _serviceRepository.GetAsync(command.ServiceId, cancellationToken);
        if (service == null)
        {
            throw new InvalidOperationException($"Service {command.ServiceId} not found");
        }

        var affectedPluginIds = (command.PluginBindings ?? [])
            .Select(binding => binding.PluginId)
            .ToArray();
        if (affectedPluginIds.Length == 0)
        {
            var route = BuildRoute(command);
            await _routeRepository.AddAsync(route, cancellationToken);
            await PublishAsync(route, command.InitiatedBy, cancellationToken);
            return RouteResponseMapper.Map(route);
        }

        var lease = await PluginFenceCoordinator.AcquireAsync(
            _fencedLock, affectedPluginIds, cancellationToken, _logger);
        try
        {
            var registrations = await PluginFenceCoordinator.CaptureRegistrationsAsync(
                _plugins,
                lease.PluginIds,
                PluginRegistrationGroup.ServiceRoute,
                cancellationToken);
            var route = BuildRoute(command);
            var configurationRevision = await _routeRepository.GetConfigurationRevisionAsync(cancellationToken);
            await _routeRepository.AddFencedAsync(
                route,
                PluginFenceCoordinator.ToWrite(lease, registrations, configurationRevision),
                cancellationToken);
            await PublishAsync(route, command.InitiatedBy, cancellationToken);
            return RouteResponseMapper.Map(route);
        }
        finally
        {
            await PluginFenceCoordinator.ReleaseAsync(_fencedLock, lease.HeldLocks, _logger);
        }
    }

    private static DomainRoute BuildRoute(CreateRouteCommand command)
    {
        // Create Route aggregate
        var route = DomainRoute.Create(
            command.Method,
            command.UpstreamPath,
            command.ServiceId,
            command.DownstreamTargets,
            command.Key,
            command.Host,
            pluginBindings: command.PluginBindings,
            downstreamTemplate: command.DownstreamTemplate,
            downstreamMethod: command.DownstreamMethod,
            downstreamHttpVersion: command.DownstreamHttpVersion,
            downstreamHttpVersionPolicy: command.DownstreamHttpVersionPolicy,
            acceptAnyServerCertificate: command.AcceptAnyServerCertificate,
            delegatingHandlers: command.DelegatingHandlers,
            httpClientOptions: command.HttpClientOptions,
            timeoutSeconds: command.TimeoutSeconds
        );

        // Set optional feature configurations
        if (command.AuthenticationOptions != null)
            route.SetAuthentication(command.AuthenticationOptions);
        if (command.RateLimitOptions != null)
            route.SetRateLimit(command.RateLimitOptions);
        if (command.QoSOptions != null)
            route.SetQoS(command.QoSOptions);
        if (command.CacheOptions != null)
            route.SetCache(command.CacheOptions);
        if (command.LoadBalancerOptions != null)
            route.SetLoadBalancer(command.LoadBalancerOptions);

        return route;
    }

    private async Task PublishAsync(
        DomainRoute route,
        string initiatedBy,
        CancellationToken cancellationToken)
    {
        foreach (var domainEvent in route.DomainEvents)
            await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        route.ClearDomainEvents();

        await _eventDispatcher.DispatchAsync(
            new AuditRecorded(
                initiatedBy,
                "CreateRoute",
                "Route",
                route.Id.Value.ToString(),
                "Success"),
            cancellationToken);
    }
}
