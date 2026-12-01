namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// Settings for discovering and loading plugin assemblies.
/// </summary>
public sealed class PluginsOptions
{
    public const string SectionName = "Plugins";

    /// <summary>
    /// Directory scanned for plugin assemblies. Relative paths are resolved
    /// against the host content root. A missing directory yields no plugins.
    /// </summary>
    public string Directory { get; set; } = "plugins";
}
