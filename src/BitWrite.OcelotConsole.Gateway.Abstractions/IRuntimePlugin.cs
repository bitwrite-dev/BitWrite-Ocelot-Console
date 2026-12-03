using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A Gateway Runtime Plugin.
/// </summary>
/// <remarks>
/// Runtime Plugin packages are referenced by the Gateway application at compile
/// time and registered explicitly by the Gateway owner. The Control Plane does
/// not deploy Runtime assemblies dynamically. A Plugin package may expose
/// multiple independently identified Runtime Capabilities.
/// </remarks>
public interface IRuntimePlugin
{
    /// <summary>
    /// The Plugin Manifest.
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// The Runtime Capability implementations.
    /// </summary>
    IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; }
}
