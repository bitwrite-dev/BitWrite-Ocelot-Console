using AppIPluginRepository = BitWrite.OcelotConsole.Application.Interfaces.IPluginRepository;
using AppLifecycleToken = BitWrite.OcelotConsole.Application.Interfaces.PluginRegistrationLifecycleToken;
using AppPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using AppPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using InfraIPluginRepository = BitWrite.OcelotConsole.Infrastructure.Repositories.IPluginRepository;

namespace BitWrite.OcelotConsole.Infrastructure.Adapters;

/// <summary>
/// Adapter that implements Application.Interfaces.IPluginRepository using Infrastructure.Repositories.IPluginRepository.
/// </summary>
public class PluginRepositoryAdapter : AppIPluginRepository
{
    private readonly InfraIPluginRepository _infraRepository;

    public PluginRepositoryAdapter(InfraIPluginRepository infraRepository)
    {
        _infraRepository = infraRepository;
    }

    public Task<AppPlugin?> GetAsync(AppPluginId id, CancellationToken cancellationToken = default)
    {
        return _infraRepository.GetAsync(id, cancellationToken);
    }

    public Task<List<AppPlugin>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return _infraRepository.GetAllAsync(cancellationToken);
    }

    public Task AddAsync(AppPlugin plugin, CancellationToken cancellationToken = default)
    {
        return _infraRepository.AddAsync(plugin, cancellationToken);
    }

    public Task<AppLifecycleToken> AddFencedAsync(
        AppPlugin plugin,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        return _infraRepository.AddFencedAsync(plugin, lockToken, cancellationToken);
    }

    public Task UpdateAsync(AppPlugin plugin, CancellationToken cancellationToken = default)
    {
        return _infraRepository.UpdateAsync(plugin, cancellationToken);
    }

    public Task<bool> TryUpdateAsync(
        AppPlugin plugin,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        return _infraRepository.TryUpdateAsync(plugin, expectedRevision, cancellationToken);
    }

    public Task<bool> TryUpdateFencedAsync(
        AppPlugin plugin,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        return _infraRepository.TryUpdateFencedAsync(
            plugin,
            expectedRevision,
            lockToken,
            cancellationToken);
    }

    public Task<bool> ValidateFencedLifecycleAsync(
        AppPluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        return _infraRepository.ValidateFencedLifecycleAsync(
            id,
            expectedIncarnation,
            expectedRevision,
            lockToken,
            cancellationToken);
    }

    public Task<bool> TryDeleteFencedAsync(
        AppPluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        return _infraRepository.TryDeleteFencedAsync(
            id,
            expectedIncarnation,
            expectedRevision,
            lockToken,
            cancellationToken);
    }

    public Task DeleteAsync(AppPluginId id, CancellationToken cancellationToken = default)
    {
        return _infraRepository.DeleteAsync(id, cancellationToken);
    }

    public Task<bool> TryDeleteAsync(
        AppPluginId id,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        return _infraRepository.TryDeleteAsync(id, expectedRevision, cancellationToken);
    }
}
