using BitWrite.OcelotConsole.Plugin.Abstractions;
using System.Net.Http;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Registers a downstream HTTP delegating handler.
/// </summary>
/// <remarks>
/// The handler type must derive from <see cref="DelegatingHandler"/>. The Gateway
/// host validates route selection, ordering, duplicate registration, and conflict
/// behavior before activation. Lower <see cref="Order"/> values run first.
/// </remarks>
public sealed record RuntimeDelegatingHandlerRegistration
{
    /// <summary>
    /// Initializes a delegating handler registration.
    /// </summary>
    /// <param name="handlerType">The handler type.</param>
    /// <param name="target">Whether the handler applies globally or to one Route.</param>
    /// <param name="routeId">The Route identity when <paramref name="target"/> is <see cref="RuntimeExtensionTarget.Route"/>.</param>
    /// <param name="order">The relative order among handlers.</param>
    /// <exception cref="ArgumentException">
    /// The target is not defined, the handler type is not a <see cref="DelegatingHandler"/>,
    /// or the Route identity is missing or unexpectedly present.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="handlerType"/> is <see langword="null"/>.</exception>
    public RuntimeDelegatingHandlerRegistration(
        Type handlerType,
        RuntimeExtensionTarget target = RuntimeExtensionTarget.Global,
        string? routeId = null,
        int order = 0)
    {
        ArgumentNullException.ThrowIfNull(handlerType);

        if (!Enum.IsDefined(typeof(RuntimeExtensionTarget), target))
        {
            throw new ArgumentException("A supported extension target is required.", nameof(target));
        }

        if (!typeof(DelegatingHandler).IsAssignableFrom(handlerType))
        {
            throw new ArgumentException(
                $"A delegating handler type must derive from {nameof(DelegatingHandler)}.",
                nameof(handlerType));
        }

        if (target == RuntimeExtensionTarget.Route && string.IsNullOrWhiteSpace(routeId))
        {
            throw new ArgumentException("A Route identity is required for a Route handler.", nameof(routeId));
        }

        if (target == RuntimeExtensionTarget.Global && routeId is not null)
        {
            throw new ArgumentException("A global handler must not specify a Route identity.", nameof(routeId));
        }

        HandlerType = handlerType;
        Target = target;
        RouteId = routeId;
        Order = order;
    }

    /// <summary>
    /// The handler type.
    /// </summary>
    public Type HandlerType { get; }

    /// <summary>
    /// Whether the handler applies globally or to one Route.
    /// </summary>
    public RuntimeExtensionTarget Target { get; }

    /// <summary>
    /// The Route identity, or <see langword="null"/> for a global handler.
    /// </summary>
    public string? RouteId { get; }

    /// <summary>
    /// The relative order among handlers.
    /// </summary>
    public int Order { get; }

    /// <summary>
    /// Creates a global handler registration.
    /// </summary>
    /// <param name="handlerType">The handler type.</param>
    /// <param name="order">The relative order among handlers.</param>
    /// <returns>The registration.</returns>
    public static RuntimeDelegatingHandlerRegistration ForGlobal(Type handlerType, int order = 0) =>
        new(handlerType, RuntimeExtensionTarget.Global, order: order);

    /// <summary>
    /// Creates a Route-scoped handler registration.
    /// </summary>
    /// <param name="handlerType">The handler type.</param>
    /// <param name="routeId">The Route identity.</param>
    /// <param name="order">The relative order among handlers.</param>
    /// <returns>The registration.</returns>
    public static RuntimeDelegatingHandlerRegistration ForRoute(
        Type handlerType,
        string routeId,
        int order = 0) =>
        new(handlerType, RuntimeExtensionTarget.Route, routeId, order);

    /// <summary>
    /// The Plugin that registered this handler, or null for host-owned entries.
    /// </summary>
    internal PluginId? OwnerPluginId { get; init; }

    internal RuntimeDelegatingHandlerRegistration WithOwner(PluginId ownerPluginId)
    {
        ArgumentNullException.ThrowIfNull(ownerPluginId);
        return this with { OwnerPluginId = ownerPluginId };
    }
}
