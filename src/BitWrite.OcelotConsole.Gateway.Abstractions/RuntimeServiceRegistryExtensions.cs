namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Typed convenience methods for <see cref="IRuntimeServiceRegistry"/>.
/// </summary>
public static class RuntimeServiceRegistryExtensions
{
    /// <summary>
    /// Registers a singleton service implemented by the service type itself.
    /// </summary>
    /// <typeparam name="TService">The service and implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    public static void AddSingleton<TService>(this IRuntimeServiceRegistry registry)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(TService),
            typeof(TService)));
    }

    /// <summary>
    /// Registers a singleton service with a separate implementation type.
    /// </summary>
    /// <typeparam name="TService">The service type.</typeparam>
    /// <typeparam name="TImplementation">The implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    public static void AddSingleton<TService, TImplementation>(this IRuntimeServiceRegistry registry)
        where TImplementation : class, TService
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(TService),
            typeof(TImplementation)));
    }

    /// <summary>
    /// Registers a singleton service instance.
    /// </summary>
    /// <typeparam name="TService">The service type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="instance">The service instance.</param>
    public static void AddSingleton<TService>(this IRuntimeServiceRegistry registry, TService instance)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForInstance(typeof(TService), instance));
    }

    /// <summary>
    /// Registers a singleton service created by a factory.
    /// </summary>
    /// <typeparam name="TService">The service type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="factory">The service factory.</param>
    public static void AddSingleton<TService>(
        this IRuntimeServiceRegistry registry,
        Func<IServiceProvider, TService> factory)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Singleton,
            typeof(TService),
            provider => factory(provider)));
    }

    /// <summary>
    /// Registers a scoped service implemented by the service type itself.
    /// </summary>
    /// <typeparam name="TService">The service and implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    public static void AddScoped<TService>(this IRuntimeServiceRegistry registry)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Scoped,
            typeof(TService),
            typeof(TService)));
    }

    /// <summary>
    /// Registers a scoped service with a separate implementation type.
    /// </summary>
    /// <typeparam name="TService">The service type.</typeparam>
    /// <typeparam name="TImplementation">The implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    public static void AddScoped<TService, TImplementation>(this IRuntimeServiceRegistry registry)
        where TImplementation : class, TService
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Scoped,
            typeof(TService),
            typeof(TImplementation)));
    }

    /// <summary>
    /// Registers a scoped service created by a factory.
    /// </summary>
    /// <typeparam name="TService">The service type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="factory">The service factory.</param>
    public static void AddScoped<TService>(
        this IRuntimeServiceRegistry registry,
        Func<IServiceProvider, TService> factory)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Scoped,
            typeof(TService),
            provider => factory(provider)));
    }

    /// <summary>
    /// Registers a transient service implemented by the service type itself.
    /// </summary>
    /// <typeparam name="TService">The service and implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    public static void AddTransient<TService>(this IRuntimeServiceRegistry registry)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Transient,
            typeof(TService),
            typeof(TService)));
    }

    /// <summary>
    /// Registers a transient service with a separate implementation type.
    /// </summary>
    /// <typeparam name="TService">The service type.</typeparam>
    /// <typeparam name="TImplementation">The implementation type.</typeparam>
    /// <param name="registry">The service registry.</param>
    public static void AddTransient<TService, TImplementation>(this IRuntimeServiceRegistry registry)
        where TImplementation : class, TService
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Transient,
            typeof(TService),
            typeof(TImplementation)));
    }

    /// <summary>
    /// Registers a transient service created by a factory.
    /// </summary>
    /// <typeparam name="TService">The service type.</typeparam>
    /// <param name="registry">The service registry.</param>
    /// <param name="factory">The service factory.</param>
    public static void AddTransient<TService>(
        this IRuntimeServiceRegistry registry,
        Func<IServiceProvider, TService> factory)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(registry);

        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Transient,
            typeof(TService),
            provider => factory(provider)));
    }
}
