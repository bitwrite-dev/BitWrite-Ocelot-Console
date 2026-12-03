namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// A consumer declaration from one Capability to a provider Capability.
/// </summary>
/// <remarks>
/// <para>
/// The containing Capability is the consumer. <see cref="Capability"/> identifies
/// the provider. The provider relationship is implied by the provider's
/// Capability descriptor and its declared contract version.
/// </para>
/// <para>
/// Optional dependencies allow a host to activate a consumer when the provider is
/// absent. A host must still validate the provider version when the provider is
/// present. Dependencies never reference Plugin implementation types.
/// </para>
/// </remarks>
public sealed record CapabilityDependency
{
    /// <summary>
    /// Gets or sets the provider Capability reference.
    /// </summary>
    public CapabilityReference? Capability { get; set; }

    /// <summary>
    /// Gets or sets the optional minimum provider contract version.
    /// </summary>
    /// <remarks>
    /// The value must be a Semantic Versioning 2.0.0 version when supplied. A host
    /// accepts a provider whose contract version is equal to or greater than this
    /// value.
    /// </remarks>
    public string? MinimumContractVersion { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the dependency is optional.
    /// </summary>
    public bool IsOptional { get; set; }
}
