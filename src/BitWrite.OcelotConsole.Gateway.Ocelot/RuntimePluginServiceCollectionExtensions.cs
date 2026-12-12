using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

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
/// factory and the Runtime Plugin lifecycle services (diagnostics sink,
/// controlled service and extension registries, lifecycle runner, and the
/// hosted lifecycle service). Resolving the catalog validates every
/// registration and fails with <see cref="RuntimePluginRegistrationException"/>
/// when identities are duplicated, Manifests are invalid, or declared
/// dependencies are unsatisfied.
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
    /// Ensures the Runtime Plugin catalog factory and lifecycle services are
    /// registered exactly once.
    /// </summary>
    /// <param name="services">The service collection.</param>
    internal static void TryAddRuntimePluginCatalog(IServiceCollection services)
    {
        services.TryAddSingleton<IRuntimePluginCatalog>(provider =>
            RuntimePluginCatalog.Create(provider.GetServices<IRuntimePlugin>()));
        TryAddRuntimePluginLifecycle(services);
    }

    /// <summary>
    /// Ensures the Runtime Plugin lifecycle services are registered exactly once.
    /// </summary>
    /// <param name="services">The service collection.</param>
    private static void TryAddRuntimePluginLifecycle(IServiceCollection services)
    {
        services.TryAddSingleton<RuntimeDiagnostics>();
        services.TryAddSingleton<IRuntimeDiagnostics>(provider =>
            provider.GetRequiredService<RuntimeDiagnostics>());

        services.TryAddSingleton<RuntimeServiceRegistry>();
        services.TryAddSingleton<IRuntimeServiceRegistry>(provider =>
            provider.GetRequiredService<RuntimeServiceRegistry>());

        services.TryAddSingleton<RuntimeExtensionRegistry>();
        services.TryAddSingleton<IRuntimeExtensionRegistry>(provider =>
            provider.GetRequiredService<RuntimeExtensionRegistry>());

        services.TryAddSingleton(provider =>
        {
            var environment = provider.GetService<IHostEnvironment>();
            var gatewayId = environment?.ApplicationName;
            var environmentName = environment?.EnvironmentName;

            return new GatewayIdentity(
                string.IsNullOrWhiteSpace(gatewayId) ? "gateway" : gatewayId,
                string.IsNullOrWhiteSpace(environmentName) ? "Production" : environmentName);
        });

        services.TryAddSingleton(_ => RuntimeConfiguration.Empty);

        services.TryAddSingleton<ActiveGatewayReleaseHolder>();

        // One release execution per request: assigned once at Request Gate
        // admission and shared by every branch of that request.
        services.TryAddScoped<RequestReleaseScope>();
        services.TryAddSingleton<IPluginExecutionPlanProvider>(provider =>
            provider.GetRequiredService<ActiveGatewayReleaseHolder>());
        services.TryAddSingleton<IActiveGatewayReleaseProvider>(provider =>
            provider.GetRequiredService<ActiveGatewayReleaseHolder>());
        services.TryAddSingleton<IActiveGatewayReleasePublisher>(provider =>
            provider.GetRequiredService<ActiveGatewayReleaseHolder>());

        services.TryAddSingleton(provider => new RuntimePluginLifecycle(
            provider.GetRequiredService<GatewayIdentity>(),
            provider.GetRequiredService<RuntimeConfiguration>(),
            provider.GetRequiredService<IRuntimePluginCatalog>(),
            provider.GetRequiredService<IRuntimeDiagnostics>(),
            provider.GetRequiredService<RuntimeServiceRegistry>(),
            provider.GetRequiredService<RuntimeExtensionRegistry>(),
            provider,
            provider.GetService<IPluginExecutionPlanProvider>()));

        services.TryAddSingleton<IRuntimePluginInventoryCollector, RuntimePluginInventoryCollector>();

        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IHostedService, RuntimePluginLifecycleHost>());
    }
}
