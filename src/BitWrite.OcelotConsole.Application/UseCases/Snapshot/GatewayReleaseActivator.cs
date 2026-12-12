using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// Activates one verified release: apply the Ocelot configuration, then publish
/// the complete release in one atomic transition.
/// </summary>
/// <remarks>
/// The external Ocelot application runs first. If it fails, nothing is
/// published and the previous release remains active. The publication itself
/// cannot fail partially because it replaces one immutable reference.
/// </remarks>
public sealed class GatewayReleaseActivator
{
    private readonly IActiveGatewayReleasePublisher _publisher;

    /// <summary>
    /// Initializes the activator.
    /// </summary>
    /// <param name="publisher">The single publication point.</param>
    /// <exception cref="ArgumentNullException"><paramref name="publisher"/> is <see langword="null"/>.</exception>
    public GatewayReleaseActivator(IActiveGatewayReleasePublisher publisher)
    {
        ArgumentNullException.ThrowIfNull(publisher);
        _publisher = publisher;
    }

    /// <summary>
    /// Applies the Ocelot configuration and publishes the release.
    /// </summary>
    /// <param name="release">The verified release.</param>
    /// <param name="applyOcelot">Applies the release's Ocelot configuration.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    public async Task ActivateAsync(
        ActiveGatewayRelease release,
        Func<string, CancellationToken, Task> applyOcelot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(applyOcelot);

        await applyOcelot(release.OcelotConfiguration, cancellationToken).ConfigureAwait(false);

        // Single atomic publication of configuration plus plan.
        _publisher.Publish(release);
    }
}
