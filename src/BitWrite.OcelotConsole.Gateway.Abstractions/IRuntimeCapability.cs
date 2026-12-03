using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A single Runtime Capability implemented by a Plugin.
/// </summary>
/// <remarks>
/// <para>
/// A Capability registers supported services and extension points through the
/// controlled registration context. It may also implement
/// <see cref="IRuntimeLifecycle"/> and <see cref="IRuntimeHealthContributor"/>.
/// </para>
/// <para>
/// Implementations may be invoked concurrently by the host. They should be
/// stateless or thread-safe, and must not perform hidden blocking on async work.
/// </para>
/// </remarks>
public interface IRuntimeCapability
{
    /// <summary>
    /// The stable Capability identity.
    /// </summary>
    CapabilityId Id { get; }

    /// <summary>
    /// Registers the Capability's supported services and extension points.
    /// </summary>
    /// <param name="context">The controlled registration context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The explicit registration result.</returns>
    ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimeCapabilityRegistrationContext context,
        CancellationToken cancellationToken);
}
