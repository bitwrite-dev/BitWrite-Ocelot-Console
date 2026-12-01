using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.Plugins;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public class InstallPluginCommandHandler
{
    private readonly IPluginRepository _pluginRepository;
    private readonly IDomainEventDispatcher _eventDispatcher;
    private readonly IPluginRegistry _pluginRegistry;

    public InstallPluginCommandHandler(
        IPluginRepository pluginRepository,
        IDomainEventDispatcher eventDispatcher,
        IPluginRegistry pluginRegistry)
    {
        _pluginRepository = pluginRepository;
        _eventDispatcher = eventDispatcher;
        _pluginRegistry = pluginRegistry;
    }

    public async Task<PluginResponse> HandleAsync(InstallPluginCommand command, CancellationToken cancellationToken = default)
    {
        // The plugin must be deployed on this host. The manifest is the source of
        // truth for its metadata, so a client cannot install an arbitrary id or
        // claim a version/capabilities the assembly does not declare.
        var definition = _pluginRegistry.Find(command.Id)?.Manifest;
        if (definition is null)
        {
            throw new DomainException(
                $"Plugin '{command.Id}' is not available on this host.",
                "PLUGIN_NOT_AVAILABLE");
        }

        // Check if plugin already exists
        var pluginId = PluginId.From(definition.Id);
        var existingPlugin = await _pluginRepository.GetAsync(pluginId, cancellationToken);
        if (existingPlugin != null)
        {
            throw new InvalidOperationException($"Plugin with ID {definition.Id} already exists");
        }

        // Capability keys come from the manifest; the domain builds a
        // PluginCapability for each (e.g. plugin-rate-limiting).
        IReadOnlyList<PluginCapability> capabilities = definition.Capabilities
            .Where(key => !string.IsNullOrWhiteSpace(key))
            .Select(key => new PluginCapability
            {
                Key = key.Trim(),
                Name = key.Trim(),
                Scope = CapabilityScope.Route
            })
            .ToList();

        // A plugin installed without an explicit configuration starts from the
        // defaults its manifest declares.
        var configuration = string.IsNullOrWhiteSpace(command.Configuration)
            ? definition.DefaultConfiguration
            : command.Configuration;

        // Create Plugin aggregate
        var plugin = DomainPlugin.Install(
            definition.Id,
            definition.Name,
            definition.Version,
            definition.Description,
            definition.Scope,
            capabilities,
            configuration);

        // Persist
        await _pluginRepository.AddAsync(plugin, cancellationToken);

        // Dispatch domain events
        foreach (var domainEvent in plugin.DomainEvents)
        {
            await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        }
        plugin.ClearDomainEvents();

        // Dispatch audit event
        var auditEvent = new AuditRecorded(
            command.InitiatedBy,
            "InstallPlugin",
            "Plugin",
            plugin.Id.Value,
            "Success"
        );
        await _eventDispatcher.DispatchAsync(auditEvent, cancellationToken);

        return MapToResponse(plugin);
    }

    private static PluginResponse MapToResponse(DomainPlugin plugin)
    {
        return new PluginResponse(
            plugin.Id,
            plugin.Name,
            plugin.Version,
            plugin.Description,
            plugin.Scope,
            plugin.IsEnabled,
            plugin.InstalledAt,
            plugin.LastUpdated,
            plugin.LastEnabled,
            plugin.LastDisabled,
            plugin.GetCapabilityKeys(),
            plugin.Configuration);
    }
}
