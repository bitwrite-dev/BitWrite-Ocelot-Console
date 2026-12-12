using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// The single publication point for the active Gateway release.
/// </summary>
/// <remarks>
/// One reference is swapped with <c>Interlocked.Exchange</c>, so a reader sees
/// either the previous complete release or the new complete release. The Ocelot configuration and the Plugin Execution Plan are fields of
/// the same immutable object and can never be observed from different releases.
/// </remarks>
public sealed class ActiveGatewayReleaseHolder :
    IActiveGatewayReleaseProvider,
    IActiveGatewayReleasePublisher,
    IPluginExecutionPlanProvider
{
    private ActiveGatewayRelease? _current;
    private readonly ReleaseDispatchCache? _cache;

    /// <summary>Creates a standalone holder.</summary>
    public ActiveGatewayReleaseHolder()
    {
    }

    /// <summary>
    /// Creates a read-only projection of the one authoritative publication point.
    /// </summary>
    /// <param name="cache">The cache that owns the active execution.</param>
    public ActiveGatewayReleaseHolder(ReleaseDispatchCache cache) =>
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));

    /// <inheritdoc />
    public ActiveGatewayRelease? Current =>
        _cache?.Current?.Release ?? Volatile.Read(ref _current);

    PluginExecutionPlan? IPluginExecutionPlanProvider.Current => Current?.PluginExecutionPlan;

    /// <inheritdoc />
    public ActiveGatewayRelease? Publish(ActiveGatewayRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);

        if (_cache is not null)
        {
            throw new NotSupportedException(
                "The active release is published with its dispatch chains through ReleaseDispatchCache.");
        }

        return Interlocked.Exchange(ref _current, release);
    }
}
