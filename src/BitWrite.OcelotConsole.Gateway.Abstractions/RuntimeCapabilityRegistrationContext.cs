using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The controlled context used by a Runtime Capability during registration.
/// </summary>
/// <remarks>
/// The context exposes only host-neutral registration surfaces. It does not
/// expose ASP.NET Core, Ocelot, DI container, or Control Plane Domain types.
/// </remarks>
public sealed record RuntimeCapabilityRegistrationContext
{
    /// <summary>
    /// Initializes a registration context.
    /// </summary>
    /// <param name="gateway">The Gateway identity.</param>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="capabilityId">The Capability identity.</param>
    /// <param name="configuration">The effective Runtime configuration.</param>
    /// <param name="catalog">The active Runtime Plugin catalog.</param>
    /// <param name="diagnostics">The Runtime diagnostics sink.</param>
    /// <param name="services">The service-registration surface.</param>
    /// <param name="extensions">The Gateway extension-registration surface.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public RuntimeCapabilityRegistrationContext(
        GatewayIdentity gateway,
        PluginId pluginId,
        CapabilityId capabilityId,
        RuntimeConfiguration configuration,
        IRuntimePluginCatalog catalog,
        IRuntimeDiagnostics diagnostics,
        IRuntimeServiceRegistry services,
        IRuntimeExtensionRegistry extensions)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(capabilityId);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(extensions);

        Gateway = gateway;
        PluginId = pluginId;
        CapabilityId = capabilityId;
        Configuration = configuration;
        Catalog = catalog;
        Diagnostics = diagnostics;
        Services = services;
        Extensions = extensions;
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
    /// The service-registration surface.
    /// </summary>
    public IRuntimeServiceRegistry Services { get; }

    /// <summary>
    /// The Gateway extension-registration surface.
    /// </summary>
    public IRuntimeExtensionRegistry Extensions { get; }
}
