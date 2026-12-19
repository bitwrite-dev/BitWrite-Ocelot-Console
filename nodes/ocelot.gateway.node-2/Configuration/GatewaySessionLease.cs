namespace ocelot.gateway.node2.Configuration;

/// <summary>
/// The process-session credentials owned by this Gateway process.
/// </summary>
/// <remarks>
/// The lease identifies the current process session for activation
/// authorization. It is not Gateway identity and does not survive restart.
/// </remarks>
public sealed class GatewaySessionLease
{
    private GatewaySessionCredentials? _current;

    public GatewaySessionCredentials? Current => Volatile.Read(ref _current);

    public void Update(GatewaySessionCredentials session) =>
        Volatile.Write(ref _current, session);

    public void Clear() => Volatile.Write(ref _current, null);
}
