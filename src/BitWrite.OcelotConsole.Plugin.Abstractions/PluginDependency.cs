namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// A dependency from one Plugin on another Plugin.
/// </summary>
/// <remarks>
/// Dependencies are identified by stable Plugin ID. The optional minimum version
/// is a Semantic Versioning 2.0.0 value; hosts resolve the exact compatible
/// version according to their own dependency policy.
/// </remarks>
public sealed record PluginDependency
{
    /// <summary>
    /// Gets or sets the stable Plugin ID of the dependency.
    /// </summary>
    public string? PluginId { get; set; }

    /// <summary>
    /// Gets or sets the optional minimum compatible Plugin version.
    /// </summary>
    public string? MinimumVersion { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the dependency is optional.
    /// </summary>
    public bool IsOptional { get; set; }
}
