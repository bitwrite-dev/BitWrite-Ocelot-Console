using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// The configuration schema and optional default for one configuration scope.
/// </summary>
/// <remarks>
/// <see cref="SchemaVersion"/> is the Plugin's configuration schema version. It is
/// independent of the Plugin package version, Manifest schema version, and the
/// JSON Schema dialect declared inside <see cref="JsonSchema"/>.
/// </remarks>
public sealed record ConfigurationSchema
{
    /// <summary>
    /// Gets or sets the scope this schema applies to.
    /// </summary>
    public ConfigurationScope Scope { get; init; }

    /// <summary>
    /// Gets or sets the Plugin configuration schema version.
    /// </summary>
    public string? SchemaVersion { get; init; }

    /// <summary>
    /// Gets or sets the JSON Schema document.
    /// </summary>
    public string? JsonSchema { get; init; }

    /// <summary>
    /// Gets or sets the optional default configuration JSON object.
    /// </summary>
    public string? DefaultConfiguration { get; init; }

    /// <summary>
    /// Gets or sets whether configuration is required for this scope.
    /// </summary>
    public ConfigurationRequirement ConfigurationRequirement { get; init; } = ConfigurationRequirement.Unspecified;
}
