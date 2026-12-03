namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Classifies a Plugin by the hosts targeted by its Capabilities.
/// </summary>
/// <remarks>
/// Plugin category is derived from Capabilities and is not the same thing as
/// <see cref="CapabilityType"/>. Use <see cref="PluginCategoryResolver"/> to
/// resolve the category for a Manifest.
/// </remarks>
public enum PluginCategory
{
    /// <summary>
    /// The category cannot be determined from the Manifest.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// All declared Capabilities target the Control Plane.
    /// </summary>
    Configuration = 1,

    /// <summary>
    /// All declared Capabilities target the Gateway Runtime.
    /// </summary>
    Runtime = 2,

    /// <summary>
    /// The Plugin declares both Control Plane and Gateway Runtime Capabilities.
    /// </summary>
    Hybrid = 3,
}
