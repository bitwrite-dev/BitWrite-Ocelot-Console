using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Retired package-upgrade operation.
/// </summary>
/// <remarks>
/// Registration metadata replacement is not a Gateway package upgrade. The
/// lifecycle endpoint redesign belongs to PE-06.02.
/// </remarks>
public class UpgradePluginCommandHandler
{
    public Task<PluginResponse?> HandleAsync(
        UpgradePluginCommand command,
        CancellationToken cancellationToken = default) =>
        Task.FromException<PluginResponse?>(
            new DomainException(
                "No Gateway package distribution mechanism exists for Plugin upgrade.",
                "PLUGIN_PACKAGE_UPGRADE_UNSUPPORTED"));
}
