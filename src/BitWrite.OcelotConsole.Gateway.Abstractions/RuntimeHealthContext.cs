using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The controlled context used when a Runtime Capability reports health.
/// </summary>
public sealed record RuntimeHealthContext
{
    /// <summary>
    /// Initializes a health context.
    /// </summary>
    /// <param name="gateway">The Gateway identity.</param>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="capabilityId">The Capability identity.</param>
    /// <param name="services">The Gateway service provider.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public RuntimeHealthContext(
        GatewayIdentity gateway,
        PluginId pluginId,
        CapabilityId capabilityId,
        IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(capabilityId);
        ArgumentNullException.ThrowIfNull(services);

        Gateway = gateway;
        PluginId = pluginId;
        CapabilityId = capabilityId;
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
    /// The Gateway service provider.
    /// </summary>
    public IServiceProvider Services { get; }
}
