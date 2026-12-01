using BitWrite.OcelotConsole.Domain.Plugins;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// The plugin implementations discovered at startup, keyed by manifest id.
/// </summary>
public interface IPluginCatalog : IPluginRegistry
{
    IReadOnlyCollection<IOcelotPlugin> Plugins { get; }
}
