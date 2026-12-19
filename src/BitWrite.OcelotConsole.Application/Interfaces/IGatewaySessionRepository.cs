using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// The wire protocol a Gateway registration is currently using.
/// </summary>
public enum GatewayProtocolMode
{
    /// <summary>Legacy registration and heartbeat behavior.</summary>
    Legacy = 0,

    /// <summary>Session-aware registration and heartbeat behavior.</summary>
    SessionAware = 1,
}

/// <summary>
/// The persisted session state of a Gateway registration.
/// </summary>
/// <param name="GatewayId">The Gateway identity.</param>
/// <param name="ProtocolMode">The current protocol mode.</param>
/// <param name="RegistrationGeneration">The CP-issued registration generation.</param>
/// <param name="ActiveSessionId">The active session identity, when present.</param>
/// <param name="SessionToken">The current fencing token.</param>
/// <param name="LeaseExpiresAtUtc">The lease expiry in server time, when present.</param>
/// <param name="BootstrapFingerprint">The stored HMAC fingerprint, when present.</param>
public sealed record GatewaySessionState(
    GatewayId GatewayId,
    GatewayNodeId GatewayNodeId,
    GatewayProtocolMode ProtocolMode,
    long RegistrationGeneration,
    string? ActiveSessionId,
    long SessionToken,
    DateTimeOffset? LeaseExpiresAtUtc,
    string? BootstrapFingerprint);

/// <summary>
/// The outcome of a session acquisition attempt.
/// </summary>
/// <param name="Succeeded">Whether a session was acquired or replayed.</param>
/// <param name="SessionId">The acquired or replayed session identity.</param>
/// <param name="SessionToken">The fencing token.</param>
/// <param name="RegistrationGeneration">The registration generation.</param>
/// <param name="LeaseExpiresAtUtc">The lease expiry.</param>
/// <param name="ProtocolMode">The protocol mode after the attempt.</param>
/// <param name="RejectedCode">A domain error code when the attempt failed.</param>
public sealed record GatewaySessionAcquisitionResult(
    bool Succeeded,
    string? SessionId,
    long SessionToken,
    long RegistrationGeneration,
    DateTimeOffset? LeaseExpiresAtUtc,
    GatewayProtocolMode ProtocolMode,
    string? RejectedCode);

/// <summary>
/// A Gateway-reported inventory snapshot as carried by a session-aware heartbeat.
/// </summary>
/// <param name="Json">The serialized inventory snapshot.</param>
/// <param name="Outcome">Complete, Partial, or Failed.</param>
/// <param name="Sequence">The inventory sequence within the active session.</param>
/// <param name="CollectedAtUtc">The Gateway collection timestamp.</param>
/// <param name="DiagnosticCodes">Stable diagnostic codes attached to the collection.</param>
public sealed record GatewayInventoryReport(
    string Json,
    string Outcome,
    long Sequence,
    DateTimeOffset CollectedAtUtc,
    IReadOnlyList<string> DiagnosticCodes,
    string? ProjectionJson = null);

/// <summary>
/// The outcome of a heartbeat attempt.
/// </summary>
/// <param name="Accepted">Whether the heartbeat was accepted.</param>
/// <param name="ProtocolMode">The registration protocol mode.</param>
/// <param name="LeaseExpiresAtUtc">The renewed lease expiry, when applicable.</param>
/// <param name="RejectedCode">A domain error code when the heartbeat was rejected.</param>
/// <param name="PreviousStatus">The status recorded before the heartbeat, when accepted.</param>
public sealed record GatewayHeartbeatResult(
    bool Accepted,
    GatewayProtocolMode ProtocolMode,
    DateTimeOffset? LeaseExpiresAtUtc,
    string? RejectedCode,
    RuntimeStatus? PreviousStatus = null);

/// <summary>
/// Atomic Gateway registration session operations backed by a single Redis hash.
/// </summary>
public interface IGatewaySessionRepository
{
    /// <summary>
    /// Initializes session fields for a newly created Gateway registration without
    /// changing the generation of an existing registration.
    /// </summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    Task InitializeRegistrationAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken);

    /// <summary>Lists the provisioned Nodes registered under one logical Gateway.</summary>
    Task<IReadOnlyList<GatewayNodeId>> GetNodeIdsAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken);

    /// <summary>Removes one Node without removing its logical Gateway.</summary>
    Task RemoveNodeAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken);

    /// <summary>Gets the persisted session state.</summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The state, or <see langword="null"/> when the registration does not exist.</returns>
    Task<GatewaySessionState?> GetAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Registers or rotates the bootstrap secret fingerprint.
    /// </summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <param name="fingerprint">The HMAC fingerprint.</param>
    /// <param name="rotate">Whether replacement of an existing fingerprint is allowed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when the fingerprint was stored.</returns>
    Task<bool> RegisterSecretAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string fingerprint,
        bool rotate,
        CancellationToken cancellationToken);

    /// <summary>
    /// Revokes the bootstrap fingerprint and invalidates the active session without
    /// changing ProtocolMode or RegistrationGeneration.
    /// </summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true"/> when a registration was updated.</returns>
    Task<bool> RevokeSecretAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Acquires a session atomically. Replay of an active nonce returns the original
    /// session; replay of an inactive nonce is rejected.
    /// </summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <param name="fingerprint">The computed bootstrap fingerprint.</param>
    /// <param name="registrationGeneration">The expected registration generation.</param>
    /// <param name="nonce">The client nonce, scoped by Gateway and generation.</param>
    /// <param name="sessionId">The new session identity to use when acquiring.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The acquisition outcome.</returns>
    Task<GatewaySessionAcquisitionResult> AcquireSessionAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string fingerprint,
        long registrationGeneration,
        string nonce,
        string sessionId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Validates and records a heartbeat atomically, renewing a session lease where
    /// the registration is SessionAware.
    /// </summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <param name="status">The reported status label.</param>
    /// <param name="registrationGeneration">The session generation, when supplied.</param>
    /// <param name="sessionId">The session identity, when supplied.</param>
    /// <param name="sessionToken">The fencing token, when supplied.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The heartbeat outcome.</returns>
    Task<GatewayHeartbeatResult> RecordHeartbeatAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string status,
        long? registrationGeneration,
        string? sessionId,
        long? sessionToken,
        CancellationToken cancellationToken);

    /// <summary>
    /// Records a session-aware heartbeat and applies inventory acceptance rules
    /// atomically with lease renewal.
    /// </summary>
    /// <param name="gatewayId">The Gateway identity.</param>
    /// <param name="status">The reported status label.</param>
    /// <param name="registrationGeneration">The session generation.</param>
    /// <param name="sessionId">The session identity.</param>
    /// <param name="sessionToken">The fencing token.</param>
    /// <param name="inventory">The Gateway-reported inventory, when present.</param>
    /// <param name="inventoryInvalid">Whether the inventory payload failed structural validation.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The heartbeat outcome.</returns>
    Task<GatewayHeartbeatResult> RecordHeartbeatAsync(
        GatewayId gatewayId,
        GatewayNodeId gatewayNodeId,
        string status,
        long? registrationGeneration,
        string? sessionId,
        long? sessionToken,
        GatewayInventoryReport? inventory,
        bool inventoryInvalid,
        CancellationToken cancellationToken);
}
