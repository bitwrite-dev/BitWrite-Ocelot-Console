namespace BitWrite.OcelotConsole.Domain.Plugins;

/// <summary>
/// The contract every Ocelot Console plugin implements.
/// </summary>
/// <remarks>
/// A plugin is discovered from its own assembly and describes itself through
/// <see cref="Manifest"/>. When the host builds the Ocelot configuration it calls
/// <see cref="ConfigureRoute"/> for every route the plugin is bound to, passing
/// the plugin's effective configuration (the route override when present,
/// otherwise the plugin-wide value).
///
/// This is the "configuration-contributing" contract: plugins only shape the
/// generated Ocelot configuration. Plugins that need to run middleware inside
/// the gateway will use a separate contract later, so this one stays focused.
/// </remarks>
public interface IOcelotPlugin
{
    /// <summary>
    /// The static definition of the plugin (identity, version, capabilities).
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// Lets the plugin contribute to one route's generated configuration.
    /// </summary>
    void ConfigureRoute(PluginRouteContext context);
}
