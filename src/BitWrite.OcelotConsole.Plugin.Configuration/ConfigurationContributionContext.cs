using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// Everything a Configuration Plugin needs to produce one contribution.
/// </summary>
/// <remarks>
/// The host invokes a Configuration Plugin once per target and scope. The context does not
/// expose Control Plane Domain entities, persistence models, or Ocelot types.
/// </remarks>
public sealed record ConfigurationContributionContext
{
    /// <summary>
    /// Initializes a contribution context.
    /// </summary>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="target">The target resource and configuration scope.</param>
    /// <param name="configuration">The effective configuration document.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public ConfigurationContributionContext(
        PluginId pluginId,
        ConfigurationTarget target,
        ConfigurationDocument configuration)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(configuration);

        PluginId = pluginId;
        Target = target;
        Configuration = configuration;
    }

    /// <summary>
    /// The Plugin identity.
    /// </summary>
    public PluginId PluginId { get; }

    /// <summary>
    /// The target resource and configuration scope.
    /// </summary>
    public ConfigurationTarget Target { get; }

    /// <summary>
    /// The effective configuration document.
    /// </summary>
    public ConfigurationDocument Configuration { get; }

    /// <summary>
    /// The configuration scope of <see cref="Target"/>.
    /// </summary>
    public ConfigurationScope Scope => Target.Scope;
}
