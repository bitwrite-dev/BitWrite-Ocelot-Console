using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// A Control Plane Configuration Plugin.
/// </summary>
/// <remarks>
/// The Plugin is the unit of configuration: the host invokes it once per target
/// and scope. Implementations may be invoked concurrently; they should be
/// stateless or thread-safe.
/// </remarks>
public interface IConfigurationPlugin
{
    /// <summary>
    /// The Plugin Manifest.
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// Gets the configuration schema for a scope.
    /// </summary>
    /// <param name="scope">The requested configuration scope.</param>
    /// <returns>The schema, or <see langword="null"/> when none applies.</returns>
    ConfigurationSchema? GetSchema(ConfigurationScope scope);

    /// <summary>
    /// Produces a contribution for one target and scope.
    /// </summary>
    /// <param name="context">The contribution context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The explicit contribution result.</returns>
    ValueTask<ConfigurationContributionResult> ContributeAsync(
        ConfigurationContributionContext context,
        CancellationToken cancellationToken);
}
