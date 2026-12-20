using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Retired package-uninstall operation.
/// </summary>
/// <remarks>
/// Control Plane registration removal is not package uninstall. Its reference
/// protection and endpoint semantics are completed with PE-06.02/PE-06.07.
/// </remarks>
public class UninstallPluginCommandHandler
{
    public Task<bool> HandleAsync(
        UninstallPluginCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromException<bool>(
            new DomainException(
                "Control Plane registration removal is not package uninstall and is not exposed here yet.",
                "PLUGIN_UNREGISTRATION_DEFERRED"));
}
