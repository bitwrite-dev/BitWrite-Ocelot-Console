using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The controlled context used by a Runtime Plugin during registration.
/// </summary>
/// <remarks>
/// The context exposes only host-neutral registration surfaces. It does not
/// expose ASP.NET Core, Ocelot, DI container, or Control Plane Domain types.
/// </remarks>
public sealed record RuntimePluginRegistrationContext
{
    /// <summary>
    /// Initializes a registration context.
    /// </summary>
    /// <param name="gateway">The Gateway identity.</param>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="configuration">The effective Runtime configuration.</param>
    /// <param name="catalog">The active Runtime Plugin catalog.</param>
    /// <param name="diagnostics">The Runtime diagnostics sink.</param>
    /// <param name="services">The service-registration surface.</param>
    /// <param name="extensions">The Gateway extension-registration surface.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public RuntimePluginRegistrationContext(
        GatewayIdentity gateway,
        PluginId pluginId,
        RuntimeConfiguration configuration,
        IRuntimePluginCatalog catalog,
        IRuntimeDiagnostics diagnostics,
        IRuntimeServiceRegistry services,
        IRuntimeExtensionRegistry extensions)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(extensions);

        Gateway = gateway;
        PluginId = pluginId;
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
