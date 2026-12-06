using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Explicit compile-time registration extensions for Gateway Runtime Plugins.
/// </summary>
/// <remarks>
/// <para>
/// Runtime Plugin packages are NuGet dependencies of the Gateway application.
/// Registration is always explicit and compile-time typed; the host never scans
/// directories or discovers assemblies at runtime.
/// </para>
/// <para>
/// The first registration installs the shared <see cref="IRuntimePluginCatalog"/>
/// factory. Resolving the catalog validates every registration and fails with
/// <see cref="RuntimePluginRegistrationException"/> when identities are
/// duplicated, Manifests are invalid, or declared dependencies are unsatisfied.
/// </para>
/// </remarks>
public static class RuntimePluginServiceCollectionExtensions
{
    /// <summary>
    /// Registers a compile-time referenced Runtime Plugin with the Gateway host.
    /// </summary>
    /// <typeparam name="TPlugin">The explicitly referenced Runtime Plugin type.</typeparam>
    /// <param name="services">The service collection.</param>
    /// <returns>The original service collection for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    public static IServiceCollection AddBitWritePlugin<TPlugin>(this IServiceCollection services)
        where TPlugin : class, IRuntimePlugin
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IRuntimePlugin, TPlugin>();
        TryAddRuntimePluginCatalog(services);

        return services;
    }

    /// <summary>
    /// Ensures the Runtime Plugin catalog factory is registered exactly once.
    /// </summary>
    /// <param name="services">The service collection.</param>
    internal static void TryAddRuntimePluginCatalog(IServiceCollection services)
    {
        services.TryAddSingleton<IRuntimePluginCatalog>(provider =>
            RuntimePluginCatalog.Create(provider.GetServices<IRuntimePlugin>()));
    }
}
