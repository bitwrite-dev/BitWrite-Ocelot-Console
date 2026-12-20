namespace BitWrite.OcelotConsole.Application.Interfaces;

public interface IDistributedLock
{
    Task<LockResult> AcquireAsync(string resource, TimeSpan expiry, TimeSpan? waitTimeout = null, TimeSpan? retryInterval = null, CancellationToken cancellationToken = default);
    Task ReleaseAsync(string resource, string lockId, CancellationToken cancellationToken = default);
}

public record LockResult(
    bool Success,
    string? LockId,
    string? ErrorMessage
);


/// <summary>
/// A distributed lock whose acquisitions carry a fencing identity that a
/// persistence script can validate atomically.
/// </summary>
public interface IFencedDistributedLock
{
    Task<FencedLockResult> AcquireFencedAsync(
        string resource,
        TimeSpan expiry,
        TimeSpan? waitTimeout = null,
        CancellationToken cancellationToken = default);

    Task<bool> RenewFencedAsync(
        string resource,
        string token,
        TimeSpan expiry,
        CancellationToken cancellationToken = default);

    Task ReleaseAsync(
        string resource,
        string token,
        CancellationToken cancellationToken = default);
}

public sealed record FencedLockResult(
    bool Success,
    string? Token,
    string? ErrorMessage);
