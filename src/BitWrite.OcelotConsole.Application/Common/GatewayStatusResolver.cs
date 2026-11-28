using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Application.Common;

/// <summary>
/// Turns a recorded gateway status into the status that should be shown to an operator.
/// </summary>
/// <remarks>
/// Statuses are written by events: a node reports <c>Active</c> on every beat and
/// a publication marks the runtime as <c>Synchronized</c>. A node that is shut down
/// or loses its connection stops reporting, but nothing writes a new status, so the
/// last label would stay on screen forever.
/// <para>
/// A stale heartbeat is therefore reported as <c>Disconnected</c> at read time. The
/// recorded value is deliberately left in storage: when the node reports again its
/// real status reappears instead of being replaced by a state the control plane
/// cannot infer (a fresh heartbeat does not say whether configuration is still in
/// sync).
/// </para>
/// </remarks>
public static class GatewayStatusResolver
{
    /// <summary>
    /// A heartbeat older than this is no longer evidence that the gateway is up.
    /// Three missed beats at the nodes' 30-second interval.
    /// </summary>
    public static readonly TimeSpan HeartbeatStaleAfter = TimeSpan.FromSeconds(90);

    public static RuntimeStatus Resolve(
        RuntimeStatus recorded,
        DateTimeOffset? lastHeartbeat,
        DateTimeOffset now)
        => lastHeartbeat is null || now - lastHeartbeat.Value > HeartbeatStaleAfter
            ? RuntimeStatus.Disconnected
            : recorded;
}
