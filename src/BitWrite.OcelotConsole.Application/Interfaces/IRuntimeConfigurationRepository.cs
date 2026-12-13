using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Repository for runtime configuration stored in Redis.
/// Provides abstraction over Redis so the Application layer does not depend
/// directly on StackExchange.Redis.
/// </summary>
public interface IRuntimeConfigurationRepository
{
    /// <summary>
    /// Sets the current published version for an environment.
    /// </summary>
    Task SetCurrentVersionAsync(
        string environment,
        string version,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the current published version for an environment.
    /// </summary>
    Task<string?> GetCurrentVersionAsync(
        string environment,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sets the authoritative CurrentVersion pointer to the exact Publication.
    /// </summary>
    Task SetCurrentPublicationAsync(
        string environment,
        PublicationId publicationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets the authoritative CurrentVersion Publication id for an environment.
    /// </summary>
    Task<PublicationId?> GetCurrentPublicationAsync(
        string environment,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Selects a Publication only while CurrentVersion still matches the value
    /// the caller based its decision on.
    /// </summary>
    Task<CurrentPublicationSelection> TrySelectCurrentPublicationAsync(
        string environment,
        PublicationId? expected,
        PublicationId desired,
        CancellationToken cancellationToken = default);
}

public enum CurrentPublicationSelection
{
    Selected,
    AlreadyCurrent,
    Conflict,
}
