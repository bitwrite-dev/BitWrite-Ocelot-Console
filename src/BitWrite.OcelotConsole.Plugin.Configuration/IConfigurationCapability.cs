using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// A single Configuration Capability implemented by a Plugin.
/// </summary>
/// <remarks>
/// <para>
/// A Capability is invoked by the Control Plane host for one target and scope at
/// a time. Implementations may be invoked concurrently; they should be stateless
/// or thread-safe. The host owns the Capability lifetime.
/// </para>
/// <para>
/// <see cref="GetSchema"/> returns the schema for a supported scope, or
/// <see langword="null"/> when no schema applies. The Manifest descriptor remains
/// the source of truth for supported scopes and configuration requirements.
/// </para>
/// </remarks>
public interface IConfigurationCapability
{
    /// <summary>
    /// The stable Capability identity.
    /// </summary>
    CapabilityId Id { get; }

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
