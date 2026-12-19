namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Shared timing policy for Gateway liveness and inventory freshness.
/// </summary>
/// <remarks>
/// The session lease establishes whether a reporting process may mutate Node
/// state. Inventory staleness only describes how old an accepted observation is;
/// it never rewrites that observation into a negative fact.
/// </remarks>
public static class GatewayObservationPolicy
{
    /// <summary>How long an acquired process session remains valid.</summary>
    public const int SessionLeaseSeconds = 120;

    /// <summary>How long a session nonce is retained for replay detection.</summary>
    public const int NonceRetentionSeconds = 420;

    /// <summary>The default interval between Gateway heartbeats.</summary>
    public const int DefaultHeartbeatSeconds = 30;

    /// <summary>When an accepted inventory observation is presented as stale.</summary>
    public const int InventoryStaleAfterSeconds = 90;
}
