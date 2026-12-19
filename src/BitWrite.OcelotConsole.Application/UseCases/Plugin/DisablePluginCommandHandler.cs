using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Retired Plugin-wide lifecycle operation.
/// </summary>
public class DisablePluginCommandHandler
{
    public Task<PluginResponse?> HandleAsync(
        DisablePluginCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromException<PluginResponse?>(
            new DomainException(
                "Plugin-wide disable is removed. Use the scoped Activation model.",
                "PLUGIN_LIFECYCLE_OWNED_BY_ACTIVATION"));
}
