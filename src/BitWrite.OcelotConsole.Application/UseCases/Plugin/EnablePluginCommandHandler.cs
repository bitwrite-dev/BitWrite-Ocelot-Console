using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Retired Plugin-wide lifecycle operation.
/// </summary>
/// <remarks>
/// Desired Activation is owned by <c>PluginActivationProfile</c> and the
/// Service/Route Plugin bindings. The endpoint is removed in PE-06.02; until
/// then it fails explicitly instead of maintaining a competing flag.
/// </remarks>
public class EnablePluginCommandHandler
{
    public Task<PluginResponse?> HandleAsync(
        EnablePluginCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromException<PluginResponse?>(
            new DomainException(
                "Plugin-wide enable is removed. Use the scoped Activation model.",
                "PLUGIN_LIFECYCLE_OWNED_BY_ACTIVATION"));
}
