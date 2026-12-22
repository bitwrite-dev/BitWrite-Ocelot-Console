using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// The fencing context for one atomic Service/Route mutation.
/// </summary>
public sealed record FencedPluginWrite(
    IReadOnlyList<PluginId> PluginIds,
    IReadOnlyList<string> LockTokens,
    IReadOnlyList<long> Incarnations,
    IReadOnlyList<long> RegistrationRevisions,
    long ExpectedConfigurationRevision);
