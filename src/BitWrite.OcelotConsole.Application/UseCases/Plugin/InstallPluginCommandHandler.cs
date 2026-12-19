using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Registers a discovered Plugin Manifest in the Control Plane.
/// </summary>
/// <remarks>
/// This operation does not install or deploy a package to a Gateway Node.
/// </remarks>
public class InstallPluginCommandHandler
{
    private readonly IPluginRepository _pluginRepository;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IConfigurationPluginCatalog _catalog;

    public InstallPluginCommandHandler(
        IPluginRepository pluginRepository,
        IDomainEventDispatcher eventDispatcher,
        IConfigurationPluginCatalog catalog)
    {
        _pluginRepository = pluginRepository;
        _eventDispatcher = eventDispatcher;
        _catalog = catalog;
    }

    public async Task<PluginResponse> HandleAsync(
        InstallPluginCommand command,
        CancellationToken cancellationToken = default)
    {
        var implementation = _catalog.Find(command.Id);
        var manifest = implementation?.Manifest;
        if (manifest is null)
        {
            throw new DomainException(
                $"Plugin Manifest for '{command.Id}' is not available in the Control Plane catalog.",
                "PLUGIN_MANIFEST_NOT_AVAILABLE");
        }

        var validation = PluginManifestValidator.Validate(manifest);
        if (!validation.IsValid)
        {
            throw new DomainException(
                "Plugin Manifest is invalid: " +
                string.Join("; ", validation.Diagnostics.Select(diagnostic =>
                    $"{diagnostic.Code}: {diagnostic.Message}")),
                "INVALID_PLUGIN_MANIFEST");
        }

        var pluginId = Domain.ValueObjects.Identity.PluginId.From(manifest.Id!);
        var existingPlugin = await _pluginRepository.GetAsync(pluginId, cancellationToken);
        if (existingPlugin is not null)
        {
            throw new InvalidOperationException(
                $"Plugin '{manifest.Id}' is already registered.");
        }

        var plugin = DomainPlugin.Register(
            pluginId,
            PluginRegistrationMapper.FromManifest(manifest));

        await _pluginRepository.AddAsync(plugin, cancellationToken);

        foreach (var domainEvent in plugin.DomainEvents)
        {
            await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        }
        plugin.ClearDomainEvents();

        await _eventDispatcher.DispatchAsync(
            new AuditRecorded(
                command.InitiatedBy,
                "RegisterPlugin",
                "Plugin",
                plugin.Id.Value,
                "Success"),
            cancellationToken);

        return MapToResponse(plugin);
    }

    internal static PluginResponse MapToResponse(DomainPlugin plugin) =>
        new(
            plugin.Id,
            plugin.Metadata.Name,
            plugin.Metadata.Version,
            plugin.Metadata.Description,
            plugin.Metadata.Group,
            plugin.Metadata.ManifestVersion,
            plugin.Metadata.Publisher,
            plugin.Metadata.PackageId,
            plugin.Metadata.PackageDigest,
            plugin.RegisteredAt,
            plugin.UpdatedAt);
}
