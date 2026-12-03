namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Describes one independently identified Capability exposed by a Plugin.
/// </summary>
/// <remarks>
/// <para>
/// A Capability is not the same thing as a Plugin category. A Plugin may expose
/// multiple Capabilities, and each Capability declares its own type, host,
/// contract version, configuration requirements, and execution scope.
/// </para>
/// <para>
/// Values are intentionally represented as strings where the host must report
/// validation diagnostics instead of failing during deserialization or
/// construction. Use <see cref="PluginManifestValidator"/> to validate a
/// Capability before it is published or activated.
/// </para>
/// </remarks>
public sealed record PluginCapabilityDescriptor
{
    /// <summary>
    /// Gets or sets the stable Capability ID.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the human-readable Capability name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets an optional human-readable description.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets the kind of responsibility the Capability provides.
    /// </summary>
    public CapabilityType Type { get; set; }

    /// <summary>
    /// Gets or sets the host in which the Capability executes.
    /// </summary>
    public PluginHost Host { get; set; }

    /// <summary>
    /// Gets or sets the Capability contract version, for example <c>1.0.0</c>.
    /// </summary>
    public string? ContractVersion { get; set; }

    /// <summary>
    /// Gets or sets whether the Capability requires configuration.
    /// </summary>
    public ConfigurationRequirement ConfigurationRequirement { get; set; }

    /// <summary>
    /// Gets or sets the configuration scopes the Capability supports.
    /// </summary>
    /// <remarks>
    /// This value is empty when <see cref="ConfigurationRequirement"/> is
    /// <see cref="ConfigurationRequirement.None"/>. Otherwise it must contain at
    /// least one supported scope.
    /// </remarks>
    public IReadOnlyList<ConfigurationScope>? SupportedConfigurationScopes { get; set; }

    /// <summary>
    /// Gets or sets the lifetime over which the Capability executes.
    /// </summary>
    /// <remarks>
    /// Configuration-only Capabilities may leave this value as
    /// <see cref="ExecutionScope.Unspecified"/> because they execute during
    /// configuration generation rather than inside a Gateway request lifetime.
    /// </remarks>
    public ExecutionScope ExecutionScope { get; set; }

    /// <summary>
    /// Gets or sets the provider Capabilities this Capability consumes.
    /// </summary>
    /// <remarks>
    /// Dependencies are declarative identities and optional minimum contract
    /// versions. They must not contain implementation types. Use
    /// <see cref="CapabilityDependencyValidator"/> to resolve providers across
    /// Manifests, reject missing required providers, and detect cycles.
    /// </remarks>
    public IReadOnlyList<CapabilityDependency>? Dependencies { get; set; }

    /// <summary>
    /// Gets or sets deterministic before/after ordering constraints.
    /// </summary>
    public CapabilityOrdering? Ordering { get; set; }
}
