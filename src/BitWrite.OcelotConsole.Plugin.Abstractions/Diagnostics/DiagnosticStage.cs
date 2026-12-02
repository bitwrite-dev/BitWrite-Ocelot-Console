namespace BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

/// <summary>
/// Identifies the lifecycle stage that produced a Plugin diagnostic.
/// </summary>
/// <remarks>
/// Stable stage values let operators group diagnostics without parsing free-form
/// messages. A diagnostic also carries a stable code, the Plugin and Capability
/// identities when known, and an optional configuration path.
/// </remarks>
public enum DiagnosticStage
{
    /// <summary>
    /// The stage is unknown or was not supplied.
    /// </summary>
    Unknown = 0,

    /// <summary>
    /// The Plugin package or assembly is being discovered.
    /// </summary>
    Discovery = 1,

    /// <summary>
    /// The Plugin Manifest is being validated.
    /// </summary>
    ManifestValidation = 2,

    /// <summary>
    /// Capability descriptors, hosts, scopes, or dependencies are being validated.
    /// </summary>
    CapabilityValidation = 3,

    /// <summary>
    /// Plugin configuration is being validated against its schema.
    /// </summary>
    ConfigurationValidation = 4,

    /// <summary>
    /// The Plugin or Capability is being registered with a host.
    /// </summary>
    Registration = 5,

    /// <summary>
    /// The Plugin or Capability is being activated.
    /// </summary>
    Activation = 6,

    /// <summary>
    /// A request-time or background runtime failure occurred.
    /// </summary>
    Runtime = 7,
}
