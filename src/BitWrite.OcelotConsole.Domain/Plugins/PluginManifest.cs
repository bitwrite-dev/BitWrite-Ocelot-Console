using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Domain.Plugins;

/// <summary>
/// The static definition a plugin declares about itself.
/// </summary>
/// <remarks>
/// This is what the plugin assembly offers. It is deliberately separate from the
/// per-environment installed record stored by the control plane: installing a
/// plugin records <em>that</em> definition was installed, not a second copy of
/// its metadata.
/// </remarks>
/// <param name="Id">Stable identifier, for example <c>plugin-rate-limiting</c>.</param>
/// <param name="Name">Human-readable name shown in the dashboard.</param>
/// <param name="Version">The plugin version, for example <c>1.0.0</c>.</param>
/// <param name="Description">Optional description shown to operators.</param>
/// <param name="Scope">Whether the plugin is installed globally or per route.</param>
/// <param name="Capabilities">The capability keys this plugin contributes.</param>
/// <param name="ConfigurationSchemaJson">
/// Optional JSON Schema for the plugin configuration, used to validate the
/// global value and per-route overrides.
/// </param>
/// <param name="DefaultConfiguration">
/// Optional configuration the dashboard uses when installing the plugin, so the
/// sensible defaults live with the plugin instead of in the UI.
/// </param>
public sealed record PluginManifest(
    string Id,
    string Name,
    string Version,
    string? Description,
    PluginScope Scope,
    IReadOnlyList<string> Capabilities,
    string? ConfigurationSchemaJson = null,
    string? DefaultConfiguration = null);
