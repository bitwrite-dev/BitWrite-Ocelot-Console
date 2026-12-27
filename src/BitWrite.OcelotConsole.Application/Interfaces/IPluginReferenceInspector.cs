using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.Interfaces;

public sealed record PluginReferenceInfo(
    string Type,
    string Id,
    string? Environment,
    string? Location = null,
    string? State = null);

public interface IPluginReferenceInspector
{
    Task<IReadOnlyList<PluginReferenceInfo>> InspectAsync(
        PluginId pluginId,
        CancellationToken cancellationToken = default);
}
