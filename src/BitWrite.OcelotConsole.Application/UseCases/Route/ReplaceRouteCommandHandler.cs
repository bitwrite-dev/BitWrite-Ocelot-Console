using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.Extensions.Logging;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;

namespace BitWrite.OcelotConsole.Application.UseCases.Route;

/// <summary>
/// Replaces the configuration of a stored route.
/// </summary>
/// <remarks>
/// Applies every field unconditionally, so the persisted route ends up holding
/// exactly what the command carries. The previous handler skipped method,
/// upstream path and downstream targets outright and treated a null everywhere
/// as "leave unchanged", which meant a retargeted route reported success and
/// kept sending traffic to the old targets.
/// </remarks>
public class ReplaceRouteCommandHandler
{
    private readonly IRouteRepository _routeRepository;
    private readonly IServiceRepository _serviceRepository;
    private readonly IPluginRepository _plugins;
    private readonly IFencedDistributedLock _fencedLock;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly ILogger<ReplaceRouteCommandHandler>? _logger;

    public ReplaceRouteCommandHandler(
        IRouteRepository routeRepository,
        IServiceRepository serviceRepository,
        IPluginRepository plugins,
        IFencedDistributedLock fencedLock,
        IDomainEventDispatcher eventDispatcher,
        ILogger<ReplaceRouteCommandHandler>? logger = null)
    {
        _routeRepository = routeRepository;
        _serviceRepository = serviceRepository;
        _plugins = plugins;
        _fencedLock = fencedLock;
        _eventDispatcher = eventDispatcher;
        _logger = logger;
    }

    public async Task<RouteResponse?> HandleAsync(
        ReplaceRouteCommand command,
        CancellationToken cancellationToken = default)
    {
        var route = await _routeRepository.GetAsync(command.Id, cancellationToken);
        if (route == null)
            return null;

        // Checked before the write, so a route is never pointed at a service
        // that does not exist.
        if (command.ServiceId != route.ServiceId)
        {
            var service = await _serviceRepository.GetAsync(command.ServiceId, cancellationToken);
            if (service == null)
                throw new InvalidOperationException($"Service {command.ServiceId} not found");
        }

        var requiredPluginIds = RequiredPluginIds(route, command);
        for (var attempt = 1; attempt <= MaxLockSetAttempts; attempt++)
        {
            if (requiredPluginIds.Length == 0)
            {
                var configurationRevision = await _routeRepository.GetConfigurationRevisionAsync(cancellationToken);
                var current = await _routeRepository.GetAsync(command.Id, cancellationToken);
                if (current == null)
                    return null;

                var recomputed = RequiredPluginIds(current, command);
                if (recomputed.Length != 0)
                {
                    requiredPluginIds = recomputed;
                    continue;
                }

                ApplyReplace(current, command);
                await _routeRepository.UpdateFencedAsync(
                    current,
                    new FencedPluginWrite([], [], [], [], configurationRevision),
                    cancellationToken);
                await PublishAsync(current, command.InitiatedBy, cancellationToken);
                return RouteResponseMapper.Map(current);
            }

            var lease = await PluginFenceCoordinator.AcquireAsync(
                _fencedLock, requiredPluginIds, cancellationToken, _logger);
            try
            {
                var configurationRevision = await _routeRepository.GetConfigurationRevisionAsync(cancellationToken);
                var current = await _routeRepository.GetAsync(command.Id, cancellationToken);
                if (current == null)
                    return null;

                var recomputed = RequiredPluginIds(current, command);
                if (!lease.PluginIds.Select(id => id.Value)
                        .SequenceEqual(recomputed.Select(id => id.Value)))
                {
                    requiredPluginIds = recomputed;
                    if (attempt == MaxLockSetAttempts)
                    {
                        throw new DomainException(
                            "Route Plugin bindings changed repeatedly while locks were being acquired.",
                            "PLUGIN_REVISION_CONFLICT");
                    }

                    continue;
                }

                var registrations = await PluginFenceCoordinator.CaptureRegistrationsAsync(
                    _plugins,
                    lease.PluginIds,
                    PluginRegistrationGroup.ServiceRoute,
                    cancellationToken);
                ApplyReplace(current, command);
                await _routeRepository.UpdateFencedAsync(
                    current,
                    PluginFenceCoordinator.ToWrite(lease, registrations, configurationRevision),
                    cancellationToken);
                await PublishAsync(current, command.InitiatedBy, cancellationToken);
                return RouteResponseMapper.Map(current);
            }
            finally
            {
                await PluginFenceCoordinator.ReleaseAsync(_fencedLock, lease.HeldLocks, _logger);
            }
        }

        throw new DomainException(
            "Route Plugin bindings changed repeatedly while locks were being acquired.",
            "PLUGIN_REVISION_CONFLICT");
    }

    private const int MaxLockSetAttempts = 3;

    private static PluginId[] RequiredPluginIds(DomainRoute route, ReplaceRouteCommand command) =>
        route.PluginBindings
            .Select(binding => binding.PluginId)
            .Concat((command.PluginBindings ?? []).Select(binding => binding.PluginId))
            .DistinctBy(id => id.Value, StringComparer.Ordinal)
            .OrderBy(id => id.Value, StringComparer.Ordinal)
            .ToArray();

    private static void ApplyReplace(DomainRoute route, ReplaceRouteCommand command) =>
        route.Replace(
            command.Method,
            command.UpstreamPath,
            command.ServiceId,
            command.DownstreamTargets,
            command.Key,
            command.Host,
            command.AuthenticationOptions,
            command.RateLimitOptions,
            command.QoSOptions,
            command.CacheOptions,
            command.LoadBalancerOptions,
            downstreamTemplate: command.DownstreamTemplate,
            downstreamMethod: command.DownstreamMethod,
            downstreamHttpVersion: command.DownstreamHttpVersion,
            downstreamHttpVersionPolicy: command.DownstreamHttpVersionPolicy,
            acceptAnyServerCertificate: command.AcceptAnyServerCertificate,
            delegatingHandlers: command.DelegatingHandlers,
            httpClientOptions: command.HttpClientOptions,
            timeoutSeconds: command.TimeoutSeconds,
            pluginBindings: command.PluginBindings ?? []);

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
                "ReplaceRoute",
                "Route",
                route.Id.Value.ToString(),
                "Success"),
            cancellationToken);
    }
}
