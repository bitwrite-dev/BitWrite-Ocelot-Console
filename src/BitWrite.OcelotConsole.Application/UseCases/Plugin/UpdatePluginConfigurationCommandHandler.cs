using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Retired Plugin-wide configuration operation.
/// </summary>
public class UpdatePluginConfigurationCommandHandler
{
    public Task<PluginResponse?> HandleAsync(
        UpdatePluginConfigurationCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromException<PluginResponse?>(
            new DomainException(
                "Plugin-wide configuration is removed. Configure the Gateway, Service, or Route scope.",
                "PLUGIN_WIDE_CONFIGURATION_REMOVED"));
}
