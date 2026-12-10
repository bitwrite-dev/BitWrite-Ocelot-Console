using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The controlled context used when a Runtime Plugin reports health.
/// </summary>
public sealed record RuntimeHealthContext
{
    /// <summary>
    /// Initializes a health context.
    /// </summary>
    /// <param name="gateway">The Gateway identity.</param>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="services">The Gateway service provider.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public RuntimeHealthContext(
        GatewayIdentity gateway,
        PluginId pluginId,
        IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(services);

        Gateway = gateway;
        PluginId = pluginId;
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
    /// The Gateway service provider.
    /// </summary>
    public IServiceProvider Services { get; }
}
