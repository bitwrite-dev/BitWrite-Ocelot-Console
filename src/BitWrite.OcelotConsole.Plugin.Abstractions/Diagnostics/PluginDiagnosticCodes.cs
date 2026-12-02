namespace BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

/// <summary>
/// Stable diagnostic codes produced by the Plugin abstractions.
/// </summary>
/// <remarks>
/// Codes are part of the public contract and must not be renamed without a
/// deprecation cycle. Human-readable messages may change; consumers should
/// branch on the code, not on the message text.
/// </remarks>
public static class PluginDiagnosticCodes
{
    /// <summary>
    /// A Plugin ID is missing, malformed, or outside the supported length.
    /// </summary>
    public const string InvalidPluginId = "plugin.id.invalid";

    /// <summary>
    /// A Capability ID is missing, malformed, or outside the supported length.
    /// </summary>
    public const string InvalidCapabilityId = "plugin.capability.id.invalid";

    /// <summary>
    /// A version value is not a valid Semantic Versioning 2.0.0 value.
    /// </summary>
    public const string InvalidSemanticVersion = "plugin.version.invalid";
}
