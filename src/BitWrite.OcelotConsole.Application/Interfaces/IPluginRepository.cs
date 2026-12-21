using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public interface IPluginRepository
{
    Task<DomainPlugin?> GetAsync(PluginId id, CancellationToken cancellationToken = default);
    Task<List<DomainPlugin>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(DomainPlugin plugin, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a registration under an exact Plugin-scoped fencing token and
    /// returns the lifecycle identity allocated by Redis.
    /// </summary>
    Task<PluginRegistrationLifecycleToken> AddFencedAsync(
        DomainPlugin plugin,
        string lockToken,
        CancellationToken cancellationToken = default);
    Task UpdateAsync(DomainPlugin plugin, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateAsync(DomainPlugin plugin, long expectedRevision, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateFencedAsync(
        DomainPlugin plugin,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Read-only validation that a no-op replacement still owns the current
    /// lifecycle and fencing identity.
    /// </summary>
    Task<bool> ValidateFencedLifecycleAsync(
        PluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default);
    Task DeleteAsync(PluginId id, CancellationToken cancellationToken = default);
    Task<bool> TryDeleteAsync(PluginId id, long expectedRevision, CancellationToken cancellationToken = default);
    Task<bool> TryDeleteFencedAsync(
        PluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default);
}
