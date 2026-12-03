namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Optional startup and shutdown behavior for a Runtime Capability.
/// </summary>
/// <remarks>
/// <para>
/// The host calls <see cref="StartAsync"/> after registration and before the
/// Gateway begins serving traffic. It calls <see cref="StopAsync"/> during
/// graceful shutdown in reverse activation order.
/// </para>
/// <para>
/// Implementations must be idempotent or explicitly reject duplicate calls.
/// Cancellation must be observed, and shutdown should be bounded by the host's
/// shutdown timeout. Implementations must not block synchronously on async work.
/// </para>
/// </remarks>
public interface IRuntimeLifecycle
{
    /// <summary>
    /// Starts the Capability.
    /// </summary>
    /// <param name="context">The controlled lifecycle context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The explicit startup result.</returns>
    ValueTask<RuntimeOperationResult> StartAsync(
        RuntimeLifecycleContext context,
        CancellationToken cancellationToken);

    /// <summary>
    /// Stops the Capability.
    /// </summary>
    /// <param name="context">The controlled lifecycle context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The explicit shutdown result.</returns>
    ValueTask<RuntimeOperationResult> StopAsync(
        RuntimeLifecycleContext context,
        CancellationToken cancellationToken);
}
