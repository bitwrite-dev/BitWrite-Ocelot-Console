using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// A Control Plane Configuration Plugin.
/// </summary>
/// <remarks>
/// A Plugin package may expose multiple independently identified Configuration
/// Capabilities. The Manifest declares all capabilities; this interface exposes
/// the implementations for the Control Plane configuration capabilities.
/// </remarks>
public interface IConfigurationPlugin
{
    /// <summary>
    /// The Plugin Manifest.
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// The Configuration Capability implementations.
    /// </summary>
    IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; }
}
