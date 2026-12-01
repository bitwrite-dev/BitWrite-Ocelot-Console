using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Events;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public class UpdatePluginConfigurationCommandHandler
{
    private readonly IPluginRepository _pluginRepository;
    private readonly IDomainEventDispatcher _eventDispatcher;

    public UpdatePluginConfigurationCommandHandler(
        IPluginRepository pluginRepository,
        IDomainEventDispatcher eventDispatcher)
    {
        _pluginRepository = pluginRepository;
        _eventDispatcher = eventDispatcher;
    }

    public async Task<PluginResponse?> HandleAsync(
        UpdatePluginConfigurationCommand command,
        CancellationToken cancellationToken = default)
    {
        var plugin = await _pluginRepository.GetAsync(command.Id, cancellationToken);
        if (plugin == null)
            return null;

        plugin.UpdateConfiguration(command.Configuration);

        await _pluginRepository.UpdateAsync(plugin, cancellationToken);

        foreach (var domainEvent in plugin.DomainEvents)
        {
            await _eventDispatcher.DispatchAsync(domainEvent, cancellationToken);
        }
        plugin.ClearDomainEvents();

        var auditEvent = new AuditRecorded(
            command.InitiatedBy,
            "UpdatePluginConfiguration",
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
            plugin.Configuration
        );
    }
}
