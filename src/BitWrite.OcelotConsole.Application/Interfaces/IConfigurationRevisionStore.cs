using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Reads and acknowledges the environment-scoped configuration revision.
/// </summary>
/// <remarks>
/// One revision is shared by every Snapshot-affecting mutation. Mutations
/// increment it atomically with their record write (see the Redis repositories);
/// this port only exposes the read and the compare-and-acknowledge side.
/// </remarks>
public interface IConfigurationRevisionStore
{
    /// <summary>The committed configuration revision.</summary>
    Task<ConfigurationRevision> GetCurrentAsync(CancellationToken cancellationToken = default);

    /// <summary>The revision the last successful Snapshot captured.</summary>
    Task<ConfigurationRevision> GetLastCapturedAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Acknowledges <paramref name="captured"/> as published, but only when it is
    /// still the committed revision.
    /// </summary>
    /// <remarks>
    /// A concurrent edit after the capture advances the revision, so a stale
    /// capture must not acknowledge it.
    /// </remarks>
    /// <returns><see langword="true"/> when the captured revision was acknowledged.</returns>
    Task<bool> AcknowledgeAsync(
        ConfigurationRevision captured,
        CancellationToken cancellationToken = default);
}
