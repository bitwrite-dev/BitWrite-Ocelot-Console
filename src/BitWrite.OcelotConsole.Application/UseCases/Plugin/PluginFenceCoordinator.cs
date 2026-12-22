using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.Extensions.Logging;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

internal static class PluginFenceCoordinator
{
    internal readonly record struct HeldLock(string Resource, string Token);

    internal sealed record Lease(
        IReadOnlyList<PluginId> PluginIds,
        IReadOnlyList<HeldLock> HeldLocks);

    internal static async Task<Lease> AcquireAsync(
        IFencedDistributedLock locks,
        IEnumerable<PluginId> pluginIds,
        CancellationToken cancellationToken,
        ILogger? logger = null)
    {
        var orderedPluginIds = pluginIds
            .DistinctBy(id => id.Value, StringComparer.Ordinal)
            .OrderBy(id => id.Value, StringComparer.Ordinal)
            .ToArray();
        var heldLocks = new List<HeldLock>();

        try
        {
            foreach (var pluginId in orderedPluginIds)
            {
                var resource = $"plugin-reference:{pluginId.Value}";
                var acquired = await locks.AcquireFencedAsync(
                    resource,
                    TimeSpan.FromSeconds(30),
                    TimeSpan.FromSeconds(10),
                    cancellationToken);
                if (!acquired.Success || string.IsNullOrWhiteSpace(acquired.Token))
                {
                    throw new DomainException(
                        "The Plugin lock could not be acquired.",
                        "PLUGIN_LOCK_UNAVAILABLE");
                }

                heldLocks.Add(new HeldLock(resource, acquired.Token));
            }

            return new Lease(orderedPluginIds, heldLocks);
        }
        catch
        {
            await ReleaseAsync(locks, heldLocks, logger);
            throw;
        }
    }

    internal static async Task ReleaseAsync(
        IFencedDistributedLock locks,
        IReadOnlyList<HeldLock> heldLocks,
        ILogger? logger)
    {
        for (var index = heldLocks.Count - 1; index >= 0; index--)
        {
            var held = heldLocks[index];
            try
            {
                await locks.ReleaseAsync(held.Resource, held.Token, CancellationToken.None);
            }
            catch (Exception exception)
            {
                logger?.LogWarning(
                    exception,
                    "Failed to release Plugin lock {LockResource} with token {LockToken} after binding mutation.",
                    held.Resource,
                    held.Token);
            }
        }
    }

    internal static async Task<IReadOnlyDictionary<string, DomainPlugin>> CaptureRegistrationsAsync(
        IPluginRepository plugins,
        IEnumerable<PluginId> pluginIds,
        PluginRegistrationGroup? requiredGroup,
        CancellationToken cancellationToken)
    {
        var captured = new Dictionary<string, DomainPlugin>(StringComparer.Ordinal);
        foreach (var pluginId in pluginIds)
        {
            var plugin = await plugins.GetAsync(pluginId, cancellationToken)
                ?? throw new DomainException(
                    $"Plugin '{pluginId.Value}' is not registered.",
                    "PLUGIN_NOT_REGISTERED");
            if (requiredGroup is { } group && plugin.Metadata.Group != group)
            {
                throw new DomainException(
                    $"Plugin '{pluginId.Value}' is not a {group} Plugin.",
                    "PLUGIN_BINDING_GROUP_INVALID");
            }

            if (plugin.RegistrationIncarnation is null)
            {
                throw new DomainException(
                    "Registration incarnation is not assigned.",
                    "INVALID_REGISTRATION_INCARNATION");
            }

            captured[pluginId.Value] = plugin;
        }

        return captured;
    }

    internal static FencedPluginWrite ToWrite(
        Lease lease,
        IReadOnlyDictionary<string, DomainPlugin> plugins,
        long expectedConfigurationRevision)
    {
        var incarnations = new long[lease.PluginIds.Count];
        var revisions = new long[lease.PluginIds.Count];
        for (var index = 0; index < lease.PluginIds.Count; index++)
        {
            var plugin = plugins[lease.PluginIds[index].Value];
            incarnations[index] = plugin.RegistrationIncarnation!.Value;
            revisions[index] = plugin.RegistrationRevision;
        }

        return new FencedPluginWrite(
            lease.PluginIds,
            lease.HeldLocks.Select(held => held.Token).ToArray(),
            incarnations,
            revisions,
            expectedConfigurationRevision);
    }
}
