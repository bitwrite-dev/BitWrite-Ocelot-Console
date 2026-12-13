using BitWrite.OcelotConsole.Domain.Aggregates.Publication;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public interface IPublicationRepository
{
    Task<Publication?> GetAsync(PublicationId id, CancellationToken cancellationToken = default);
    Task<Publication?> GetLatestAsync(CancellationToken cancellationToken = default);
    Task<List<Publication>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Publication publication, CancellationToken cancellationToken = default);
    Task UpdateAsync(Publication publication, CancellationToken cancellationToken = default);

    /// <summary>
    /// Persists the Publication only while the caller still owns the processing lock.
    /// </summary>
    Task<bool> UpdateIfLockOwnedAsync(
        Publication publication,
        string lockKey,
        string lockId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Registers the publication only when its Environment and Snapshot have never
    /// been published before, and returns the existing publication id otherwise.
    /// </summary>
    Task<PublicationId?> TryAddAsync(
        Publication publication,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Atomically registers the Publication and selects it as CurrentVersion.
    /// </summary>
    Task<PublicationRegistrationResult> RegisterCurrentAsync(
        Publication publication,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Finishes a registration interrupted after the uniqueness claim was written.
    /// </summary>
    Task<PublicationRegistrationResult> RecoverCurrentAsync(
        PublicationId publicationId,
        EnvironmentName environment,
        SnapshotId snapshotId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Whether any publication has been addressed to this gateway.
    /// </summary>
    /// <remarks>
    /// Gateway deletion depends on this, and the answer spans every publication
    /// ever written, so it cannot come from an aggregate.
    /// </remarks>
    Task<bool> HasGatewayBeenPublishedToAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken = default);
}

public enum PublicationRegistrationOutcome
{
    Registered,
    Recovered,
    Conflict,
}

public sealed record PublicationRegistrationResult(
    PublicationRegistrationOutcome Outcome,
    PublicationId? PublicationId = null,
    string? Reason = null);
