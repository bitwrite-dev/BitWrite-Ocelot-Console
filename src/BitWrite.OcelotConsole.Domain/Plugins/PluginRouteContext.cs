using BitWrite.OcelotConsole.Domain.Services;

namespace BitWrite.OcelotConsole.Domain.Plugins;

/// <summary>
/// Everything a plugin needs to contribute to one route's Ocelot configuration.
/// </summary>
public sealed class PluginRouteContext
{
    public PluginRouteContext(
        RouteConfiguration route,
        string? configuration,
        PluginRouteContributions contributions)
    {
        Route = route;
        Configuration = configuration;
        Contributions = contributions;
    }

    /// <summary>
    /// The route being built. Read-only: plugins inspect it, they do not mutate
    /// the management model.
    /// </summary>
    public RouteConfiguration Route { get; }

    /// <summary>
    /// The effective plugin configuration as JSON: the route's override when one
    /// is set, otherwise the plugin-wide configuration. May be null or blank,
    /// which means the plugin should fall back to its defaults.
    /// </summary>
    public string? Configuration { get; }

    /// <summary>
    /// The slots the plugin fills in to affect the generated route. The builder
    /// applies these over the route's own values.
    /// </summary>
    public PluginRouteContributions Contributions { get; }
}

/// <summary>
/// The Ocelot route settings a plugin may contribute.
/// </summary>
/// <remarks>
/// Only the slots a plugin actually needs are exposed here; more are added as
/// new plugins require them. A null slot means the plugin contributes nothing
/// and the route's own setting (if any) is kept.
/// </remarks>
public sealed class PluginRouteContributions
{
    public OcelotRateLimitOptions? RateLimitOptions { get; set; }
}
