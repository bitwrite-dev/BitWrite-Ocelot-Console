using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Reads and writes the single Plugin activation profile.
/// </summary>
/// <remarks>
/// The profile holds Global and Gateway activation plus the two administrator
/// order lists. Service and Route bindings live on their own aggregates.
/// </remarks>
public interface IPluginActivationProfileRepository
{
    /// <summary>
    /// The current profile, or a fresh empty instance when none was written yet.
    /// </summary>
    Task<PluginActivationProfile> GetAsync(CancellationToken cancellationToken = default);

    Task UpdateAsync(PluginActivationProfile profile, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateAsync(
        PluginActivationProfile profile,
        long expectedRevision,
        CancellationToken cancellationToken = default);
    Task<bool> TryUpdateFencedAsync(
        Domain.ValueObjects.Identity.PluginId pluginId,
        PluginActivationProfile profile,
        long expectedRevision,
        string lockToken,
        long expectedIncarnation,
        long expectedRegistrationRevision,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fenced write for the Environment-wide Gateway Plugin configuration.
    /// It uses the same atomic profile compare-and-set as Activation writes.
    /// </summary>
    Task<bool> TryUpdateGatewayConfigurationFencedAsync(
        Domain.ValueObjects.Identity.PluginId pluginId,
        PluginActivationProfile profile,
        long expectedRevision,
        string lockToken,
        long expectedIncarnation,
        long expectedRegistrationRevision,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Fenced write for the Environment-wide Gateway Plugin order. Every listed
    /// Plugin contributes one lock token and one authoritative lifecycle identity;
    /// all are validated in the same atomic compare-and-set.
    /// </summary>
    Task<bool> TryUpdateGatewayOrderFencedAsync(
        IReadOnlyList<Domain.ValueObjects.Identity.PluginId> pluginIds,
        IReadOnlyList<string> lockTokens,
        IReadOnlyList<long> expectedIncarnations,
        IReadOnlyList<long> expectedRegistrationRevisions,
        PluginActivationProfile profile,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Clears the pending-capture flag without bumping the configuration revision.
    /// </summary>
    Task MarkCapturedAsync(CancellationToken cancellationToken = default);
}
