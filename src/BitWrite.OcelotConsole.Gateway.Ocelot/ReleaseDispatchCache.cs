using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// The pre-composed Plugin dispatch chains of one stage for one release.
/// </summary>
public sealed class ReleaseStageChains
{
    /// <summary>
    /// Initializes the stage chains.
    /// </summary>
    /// <param name="gatewayChain">The Gateway Plugin chain.</param>
    /// <param name="routeChains">The ServiceRoute chains keyed by Route.Key.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public ReleaseStageChains(
        RequestDelegate gatewayChain,
        IReadOnlyDictionary<string, RequestDelegate> routeChains)
    {
        ArgumentNullException.ThrowIfNull(gatewayChain);
        ArgumentNullException.ThrowIfNull(routeChains);

        GatewayChain = gatewayChain;
        RouteChains = routeChains;
    }

    /// <summary>The Gateway Plugin chain for this stage.</summary>
    public RequestDelegate GatewayChain { get; }

    /// <summary>The ServiceRoute chains keyed ordinally by Route.Key.</summary>
    public IReadOnlyDictionary<string, RequestDelegate> RouteChains { get; }
}

/// <summary>
/// The complete immutable dispatch chains of one exact release.
/// </summary>
/// <remarks>
/// Chains are composed when the release is prepared, never during request
/// processing. The object is immutable and safe for concurrent reads.
/// </remarks>
public sealed class ReleaseDispatchChains
{
    private readonly IReadOnlyDictionary<GatewayPipelineStage, ReleaseStageChains> _stages;

    /// <summary>
    /// Initializes the release chains.
    /// </summary>
    /// <param name="release">The release these chains belong to.</param>
    /// <param name="stages">The chains of each stage.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public ReleaseDispatchChains(
        ActiveGatewayRelease release,
        IReadOnlyDictionary<GatewayPipelineStage, ReleaseStageChains> stages)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(stages);

        Release = release;
        _stages = stages;
    }

    /// <summary>The release these chains belong to.</summary>
    public ActiveGatewayRelease Release { get; }

    /// <summary>The chains of a stage, or null when the stage has none.</summary>
    public ReleaseStageChains? For(GatewayPipelineStage stage) =>
        _stages.TryGetValue(stage, out var chains) ? chains : null;
}

/// <summary>
/// One active release together with its exact dispatch chains.
/// </summary>
public sealed record ActiveReleaseExecution(
    ActiveGatewayRelease Release,
    ReleaseDispatchChains Chains,
    RuntimePluginReleaseRuntime? Runtime = null);

/// <summary>
/// Owns the active and Last Known-Good release executions.
/// </summary>
/// <remarks>
/// <para>
/// The active execution is replaced with one reference swap, so a request sees
/// either the complete previous release or the complete new release, never a
/// release with another release's chains.
/// </para>
/// <para>
/// At most two executions are retained (active and Last Known-Good), so
/// obsolete chains cannot leak. Because activation drains every admitted
/// request before switching, no in-flight request can reference a third
/// execution.
/// </para>
/// </remarks>
public sealed class ReleaseDispatchCache
{
    private ActiveReleaseExecution? _current;
    private ActiveReleaseExecution? _lastKnownGood;

    /// <summary>The active execution, or null when no release is active.</summary>
    public ActiveReleaseExecution? Current => Volatile.Read(ref _current);

    /// <summary>The previous execution, kept for recovery.</summary>
    public ActiveReleaseExecution? LastKnownGood => Volatile.Read(ref _lastKnownGood);

    /// <summary>
    /// Publishes a prepared execution as active.
    /// </summary>
    /// <returns>The previous active execution.</returns>
    public ActiveReleaseExecution? Activate(ActiveReleaseExecution candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        var previous = Interlocked.Exchange(ref _current, candidate);
        if (previous is not null)
        {
            Volatile.Write(ref _lastKnownGood, previous);
        }

        return previous;
    }

    /// <summary>
    /// Restores a specific execution and the Last Known-Good pointer captured before a candidate transaction.
    /// </summary>
    public void RestoreExecution(
        ActiveReleaseExecution? execution,
        ActiveReleaseExecution? lastKnownGood)
    {
        Interlocked.Exchange(ref _current, execution);
        Volatile.Write(ref _lastKnownGood, lastKnownGood);
    }

    /// <summary>
    /// Restores the Last Known-Good execution.
    /// </summary>
    /// <returns><see langword="true"/> when the restoration was confirmed.</returns>
    public bool Restore()
    {
        var lastKnownGood = Volatile.Read(ref _lastKnownGood);
        if (lastKnownGood is null)
        {
            return false;
        }

        Interlocked.Exchange(ref _current, lastKnownGood);
        return ReferenceEquals(Volatile.Read(ref _current), lastKnownGood);
    }
}

/// <summary>
/// The release associated with one admitted request.
/// </summary>
/// <remarks>
/// Registered as a scoped service. It is the only channel that survives Ocelot's
/// Aggregate context cloning for every branch of one request: the clone shares
/// <c>RequestServices</c> but not <c>Items</c> or <c>Features</c>. The value is
/// assigned once at admission and is immutable afterwards, so it carries no
/// mutable request state and no branch-specific data.
/// </remarks>
public sealed class RequestReleaseScope
{
    private ActiveReleaseExecution? _execution;

    /// <summary>The release captured for this request, or null before admission.</summary>
    public ActiveReleaseExecution? Execution => Volatile.Read(ref _execution);

    /// <summary>
    /// Captures the release for this request.
    /// </summary>
    /// <exception cref="InvalidOperationException">A release was already captured.</exception>
    public void Assign(ActiveReleaseExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);

        if (Interlocked.CompareExchange(ref _execution, execution, null) is not null)
        {
            throw new InvalidOperationException(
                "The active release has already been captured for this request.");
        }
    }
}
