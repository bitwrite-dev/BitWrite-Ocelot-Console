namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// The host and runtime versions a Plugin declares it supports.
/// </summary>
/// <remarks>
/// Compatibility is checked across independent dimensions. The Manifest schema
/// version and Plugin package version are not compatibility declarations and must
/// not be used as substitutes for these values.
/// </remarks>
public sealed record PluginCompatibility
{
    /// <summary>
    /// Gets or sets the minimum BitWrite version supported by the Plugin.
    /// </summary>
    public string? MinimumBitWriteVersion { get; set; }

    /// <summary>
    /// Gets or sets the target frameworks supported by the Plugin, for example <c>net10.0</c>.
    /// </summary>
    public IReadOnlyList<string>? SupportedTargetFrameworks { get; set; }

    /// <summary>
    /// Gets or sets the Ocelot versions supported by the Plugin, for example <c>18.0.0</c>.
    /// </summary>
    public IReadOnlyList<string>? SupportedOcelotVersions { get; set; }
}
