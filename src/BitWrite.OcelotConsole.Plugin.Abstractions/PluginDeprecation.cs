namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Deprecation and retirement metadata for a Plugin.
/// </summary>
/// <remarks>
/// Deprecation is advisory metadata for operators. Retirement identifies the point
/// after which a host may reject new installations or activations according to its
/// own lifecycle policy.
/// </remarks>
public sealed record PluginDeprecation
{
    /// <summary>
    /// Gets or sets a value indicating whether the Plugin is deprecated.
    /// </summary>
    public bool IsDeprecated { get; set; }

    /// <summary>
    /// Gets or sets the optional reason for deprecation.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>
    /// Gets or sets the optional stable Plugin ID of the replacement Plugin.
    /// </summary>
    public string? ReplacementPluginId { get; set; }

    /// <summary>
    /// Gets or sets the optional ISO 8601 date and time after which the Plugin should be retired.
    /// </summary>
    public string? RetireAfter { get; set; }
}
