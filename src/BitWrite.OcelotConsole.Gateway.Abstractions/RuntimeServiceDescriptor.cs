using BitWrite.OcelotConsole.Plugin.Abstractions;
namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Describes one service registration requested by a Runtime Plugin.
/// </summary>
/// <remarks>
/// Exactly one of <see cref="ImplementationType"/>, <see cref="Instance"/>, or
/// <see cref="Factory"/> is populated. The Gateway host translates the descriptor
/// to its own service container and must reject unsupported registration shapes.
/// </remarks>
public sealed record RuntimeServiceDescriptor
{
    private RuntimeServiceDescriptor(
        RuntimeServiceLifetime lifetime,
        Type serviceType,
        Type? implementationType,
        object? instance,
        Func<IServiceProvider, object>? factory)
    {
        Lifetime = lifetime;
        ServiceType = serviceType;
        ImplementationType = implementationType;
        Instance = instance;
        Factory = factory;
    }

    /// <summary>
    /// The service lifetime.
    /// </summary>
    public RuntimeServiceLifetime Lifetime { get; }

    /// <summary>
    /// The service type.
    /// </summary>
    public Type ServiceType { get; }

    /// <summary>
    /// The implementation type, when the service is type-activated.
    /// </summary>
    public Type? ImplementationType { get; }

    /// <summary>
    /// The singleton instance, when the service is instance-registered.
    /// </summary>
    public object? Instance { get; }

    /// <summary>
    /// The factory, when the service is factory-registered.
    /// </summary>
    public Func<IServiceProvider, object>? Factory { get; }

    /// <summary>
    /// Creates a type-activated service registration.
    /// </summary>
    /// <param name="lifetime">The service lifetime.</param>
    /// <param name="serviceType">The service type.</param>
    /// <param name="implementationType">The implementation type.</param>
    /// <returns>The service descriptor.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="lifetime"/> is not defined, or a type is missing.
    /// </exception>
    public static RuntimeServiceDescriptor ForType(
        RuntimeServiceLifetime lifetime,
        Type serviceType,
        Type implementationType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(implementationType);
        ValidateLifetime(lifetime);

        return new RuntimeServiceDescriptor(lifetime, serviceType, implementationType, null, null);
    }

    /// <summary>
    /// Creates a singleton instance registration.
    /// </summary>
    /// <param name="serviceType">The service type.</param>
    /// <param name="instance">The service instance.</param>
    /// <returns>The service descriptor.</returns>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public static RuntimeServiceDescriptor ForInstance(Type serviceType, object instance)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(instance);

        return new RuntimeServiceDescriptor(
            RuntimeServiceLifetime.Singleton,
            serviceType,
            null,
            instance,
            null);
    }

    /// <summary>
    /// Creates a factory-activated service registration.
    /// </summary>
    /// <param name="lifetime">The service lifetime.</param>
    /// <param name="serviceType">The service type.</param>
    /// <param name="factory">The service factory.</param>
    /// <returns>The service descriptor.</returns>
    /// <exception cref="ArgumentException"><paramref name="lifetime"/> is not defined.</exception>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public static RuntimeServiceDescriptor ForFactory(
        RuntimeServiceLifetime lifetime,
        Type serviceType,
        Func<IServiceProvider, object> factory)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ArgumentNullException.ThrowIfNull(factory);
        ValidateLifetime(lifetime);

        return new RuntimeServiceDescriptor(lifetime, serviceType, null, null, factory);
    }

    private static void ValidateLifetime(RuntimeServiceLifetime lifetime)
    {
        if (!Enum.IsDefined(typeof(RuntimeServiceLifetime), lifetime))
        {
            throw new ArgumentException("A supported service lifetime is required.", nameof(lifetime));
        }
    }

    /// <summary>
    /// The Plugin that registered this service, or null for host-owned entries.
    /// </summary>
    internal PluginId? OwnerPluginId { get; init; }

    internal RuntimeServiceDescriptor WithOwner(PluginId ownerPluginId)
    {
        ArgumentNullException.ThrowIfNull(ownerPluginId);
        return this with { OwnerPluginId = ownerPluginId };
    }
}
