using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Translation helpers that apply Runtime service registrations to the Gateway
/// host service collection.
/// </summary>
public static class RuntimeServiceRegistryHostExtensions
{
    /// <summary>
    /// Adds every accepted Runtime service descriptor to
    /// <paramref name="services"/> using the lifetime the Capability declared.
    /// </summary>
    /// <remarks>
    /// Hosts must call this while the service collection is still mutable,
    /// that is, before the service provider is built. Singleton descriptors
    /// resolve to the same instance, scoped descriptors resolve per scope, and
    /// transient descriptors resolve to a new instance per resolution, matching
    /// <see cref="RuntimeServiceLifetime"/>.
    /// </remarks>
    /// <param name="registry">The populated Runtime service registry.</param>
    /// <param name="services">The host service collection.</param>
    /// <returns>The original service collection for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="registry"/> or <paramref name="services"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// An accepted descriptor carries an unsupported lifetime or shape.
    /// </exception>
    public static IServiceCollection ApplyTo(
        this RuntimeServiceRegistry registry,
        IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(services);

        foreach (var descriptor in registry.Descriptors)
        {
            services.Add(Translate(descriptor));
        }

        return services;
    }

    private static ServiceDescriptor Translate(RuntimeServiceDescriptor descriptor)
    {
        if (descriptor.Instance is not null)
        {
            return new ServiceDescriptor(descriptor.ServiceType, descriptor.Instance);
        }

        var lifetime = descriptor.Lifetime switch
        {
            RuntimeServiceLifetime.Singleton => ServiceLifetime.Singleton,
            RuntimeServiceLifetime.Scoped => ServiceLifetime.Scoped,
            RuntimeServiceLifetime.Transient => ServiceLifetime.Transient,
            _ => throw new InvalidOperationException(
                $"Service lifetime '{descriptor.Lifetime}' is not supported for service type '{descriptor.ServiceType}'."),
        };

        if (descriptor.ImplementationType is not null)
        {
            return new ServiceDescriptor(descriptor.ServiceType, descriptor.ImplementationType, lifetime);
        }

        if (descriptor.Factory is not null)
        {
            return new ServiceDescriptor(descriptor.ServiceType, descriptor.Factory, lifetime);
        }

        throw new InvalidOperationException(
            $"The Runtime service registration for '{descriptor.ServiceType}' has no implementation.");
    }
}
