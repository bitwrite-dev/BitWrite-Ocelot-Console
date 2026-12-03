using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The controlled context used during Runtime Capability startup and shutdown.
/// </summary>
/// <remarks>
/// The context is valid only for the duration of the lifecycle call. The
/// <see cref="Services"/> provider is owned by the Gateway host and must not be
/// retained beyond the call.
/// </remarks>
public sealed record RuntimeLifecycleContext
{
    /// <summary>
    /// Initializes a lifecycle context.
    /// </summary>
    /// <param name="gateway">The Gateway identity.</param>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="capabilityId">The Capability identity.</param>
    /// <param name="configuration">The effective Runtime configuration.</param>
    /// <param name="catalog">The active Runtime Plugin catalog.</param>
    /// <param name="diagnostics">The Runtime diagnostics sink.</param>
    /// <param name="services">The Gateway service provider.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public RuntimeLifecycleContext(
        GatewayIdentity gateway,
        PluginId pluginId,
        CapabilityId capabilityId,
        RuntimeConfiguration configuration,
        IRuntimePluginCatalog catalog,
        IRuntimeDiagnostics diagnostics,
        IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(capabilityId);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(services);

        Gateway = gateway;
        PluginId = pluginId;
        CapabilityId = capabilityId;
        Configuration = configuration;
        Catalog = catalog;
        Diagnostics = diagnostics;
        Services = services;
    }

    /// <summary>
    /// The Gateway identity.
    /// </summary>
    public GatewayIdentity Gateway { get; }

    /// <summary>
    /// The Plugin identity.
    /// </summary>
    public PluginId PluginId { get; }

    /// <summary>
    /// The Capability identity.
    /// </summary>
    public CapabilityId CapabilityId { get; }

    /// <summary>
    /// The effective Runtime configuration.
    /// </summary>
    public RuntimeConfiguration Configuration { get; }

    /// <summary>
    /// The active Runtime Plugin catalog.
    /// </summary>
    public IRuntimePluginCatalog Catalog { get; }

    /// <summary>
    /// The Runtime diagnostics sink.
    /// </summary>
    public IRuntimeDiagnostics Diagnostics { get; }

    /// <summary>
    /// The Gateway service provider.
    /// </summary>
    public IServiceProvider Services { get; }
}
