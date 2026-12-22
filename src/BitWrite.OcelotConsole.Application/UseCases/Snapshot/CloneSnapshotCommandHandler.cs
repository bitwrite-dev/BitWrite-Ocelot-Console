using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using Microsoft.Extensions.Logging;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

public class CloneSnapshotCommandHandler
{
    private readonly ISnapshotRepository _snapshotRepository;
    private readonly ISnapshotVersionAllocator _versionAllocator;
    private readonly IPluginRepository _plugins;
    private readonly IFencedDistributedLock _fencedLock;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly ILogger<CloneSnapshotCommandHandler>? _logger;

    public CloneSnapshotCommandHandler(
        ISnapshotRepository snapshotRepository,
        ISnapshotVersionAllocator versionAllocator,
        IPluginRepository plugins,
        IFencedDistributedLock fencedLock,
        IDomainEventDispatcher eventDispatcher,
        ILogger<CloneSnapshotCommandHandler>? logger = null)
    {
        _snapshotRepository = snapshotRepository;
        _versionAllocator = versionAllocator;
        _plugins = plugins;
        _fencedLock = fencedLock;
        _eventDispatcher = eventDispatcher;
        _logger = logger;
    }

    public async Task<CloneSnapshotResponse?> HandleAsync(CloneSnapshotCommand command, CancellationToken cancellationToken = default)
    {
        var sourceSnapshot = await _snapshotRepository.GetAsync(command.Version, cancellationToken);
        if (sourceSnapshot == null)
            return null;

        var newVersion = _versionAllocator.AllocateNext();
        var sourcePluginIds = SourcePluginIds(sourceSnapshot);
        var lease = await PluginFenceCoordinator.AcquireAsync(
            _fencedLock, sourcePluginIds, cancellationToken, _logger);
        try
        {
            var registrations = await PluginFenceCoordinator.CaptureRegistrationsAsync(
                _plugins,
                lease.PluginIds,
                requiredGroup: null,
                cancellationToken);
            var configurationRevision = await _snapshotRepository.GetConfigurationRevisionAsync(cancellationToken);

            var clonedSnapshot = DomainSnapshot.Create(
                sourceSnapshot.Content,
                sourceSnapshot.Hash,
                newVersion,
                command.InitiatedBy,
                artifacts: sourceSnapshot.Artifacts);

            await _snapshotRepository.AddFencedAsync(
                clonedSnapshot,
                PluginFenceCoordinator.ToWrite(lease, registrations, configurationRevision),
                cancellationToken);
        }
        finally
        {
            await PluginFenceCoordinator.ReleaseAsync(_fencedLock, lease.HeldLocks, _logger);
        }

        var createdEvent = new SnapshotCreated(newVersion, sourceSnapshot.Hash, command.InitiatedBy);
        await _eventDispatcher.DispatchAsync(createdEvent, cancellationToken);
        await _eventDispatcher.DispatchAsync(
            new AuditRecorded(
                command.InitiatedBy,
                "CloneSnapshot",
                "Snapshot",
                newVersion.Value.ToString(),
                "Success"),
            cancellationToken);

        return new CloneSnapshotResponse(newVersion, command.Version, command.NewName);
    }

    private static PluginId[] SourcePluginIds(DomainSnapshot snapshot)
    {
        if (snapshot.Artifacts is null)
            return [];

        using var document = JsonDocument.Parse(snapshot.Artifacts.ManifestJson.Content);
        if (!document.RootElement.TryGetProperty("plugins", out var plugins) ||
            plugins.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidDataException(
                $"Snapshot {snapshot.Version.Value} has a manifest without a Plugin lock array.");
        }

        return plugins.EnumerateArray()
            .Select(entry =>
            {
                var pluginId = entry.TryGetProperty("pluginId", out var value)
                    ? value.GetString()
                    : null;
                if (string.IsNullOrWhiteSpace(pluginId))
                {
                    throw new InvalidDataException(
                        $"Snapshot {snapshot.Version.Value} has a Plugin lock without a Plugin ID.");
                }

                return PluginId.From(pluginId);
            })
            .DistinctBy(id => id.Value, StringComparer.Ordinal)
            .OrderBy(id => id.Value, StringComparer.Ordinal)
            .ToArray();
    }
}
