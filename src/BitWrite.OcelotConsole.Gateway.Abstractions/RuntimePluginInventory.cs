using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Evidence that a Plugin package is physically present in the Gateway
/// deployment.
/// </summary>
/// <remarks>
/// Catalog membership is not evidence of installation. A Gateway reports
/// <see cref="Unknown"/> unless its host supplies an authoritative fact.
/// </remarks>
public enum RuntimeInstallationEvidence
{
    /// <summary>No installation fact is available.</summary>
    Unknown = 0,

    /// <summary>The Gateway host supplied an authoritative installation fact.</summary>
    HostDeclared = 1,
}

/// <summary>
/// Whether a Plugin is registered in the active Gateway Runtime catalog.
/// </summary>
public enum RuntimeRegistrationState
{
    /// <summary>The Plugin is not present in the active catalog.</summary>
    NotRegistered = 0,

    /// <summary>The Plugin was accepted by the active catalog.</summary>
    Registered = 1,
}

/// <summary>
/// The observed initialization result of a Capability.
/// </summary>
public enum RuntimeInitializationState
{
    /// <summary>No initialization phase has been observed.</summary>
    NotStarted = 0,

    /// <summary>Configuration and any applicable start phase completed.</summary>
    Initialized = 1,

    /// <summary>Configuration or start failed.</summary>
    InitializationFailed = 2,

    /// <summary>A declared Capability has no implementation in the catalog.</summary>
    MissingImplementation = 3,
}

/// <summary>
/// Evidence that an author-declared package digest was verified.
/// </summary>
/// <remarks>
/// A declared digest is never treated as verified by the catalog or by these
/// contracts. Verification is a separate concern with its own process.
/// </remarks>
public enum RuntimePackageDigestEvidence
{
    /// <summary>No digest was declared.</summary>
    None = 0,

    /// <summary>The digest is author-declared Manifest metadata, unverified here.</summary>
    Declared = 1,

    /// <summary>The digest was verified by an existing verification mechanism.</summary>
    Verified = 2,
}

/// <summary>
/// The evaluated compatibility of a Plugin or Capability.
/// </summary>
public enum RuntimeCompatibilityState
{
    /// <summary>No compatibility evaluation has been performed.</summary>
    NotEvaluated = 0,

    /// <summary>A reliable evaluation could not be produced.</summary>
    Unknown = 1,

    /// <summary>All evaluated compatibility dimensions passed.</summary>
    Compatible = 2,

    /// <summary>At least one evaluated compatibility dimension failed.</summary>
    Incompatible = 3,
}

/// <summary>
/// The completeness of one Gateway inventory collection attempt.
/// </summary>
public enum RuntimeCollectionOutcome
{
    /// <summary>Every registered catalog entry was represented.</summary>
    Complete = 0,

    /// <summary>Some entries were observed; omissions are not removals.</summary>
    Partial = 1,

    /// <summary>No entries could be collected.</summary>
    Failed = 2,
}

/// <summary>
/// An immutable Capability inventory observation.
/// </summary>
public sealed record RuntimeCapabilityInventoryEntry
{
    /// <summary>
    /// Initializes a Capability inventory observation.
    /// </summary>
    /// <param name="capabilityId">The Capability identity.</param>
    /// <param name="capabilityType">The declared Capability type.</param>
    /// <param name="contractVersion">The declared contract version, when available.</param>
    /// <param name="initialization">The observed initialization state.</param>
    /// <param name="health">The observed health state.</param>
    /// <param name="compatibility">The evaluated compatibility state.</param>
    /// <param name="lifecycle">The observed lifecycle snapshot, when available.</param>
    /// <param name="diagnostics">Diagnostics correlated to this Capability.</param>
    /// <exception cref="ArgumentNullException">An identity is <see langword="null"/>.</exception>
    public RuntimeCapabilityInventoryEntry(
        CapabilityId capabilityId,
        CapabilityType capabilityType,
        string? contractVersion,
        RuntimeInitializationState initialization,
        RuntimeHealthStatus health,
        RuntimeCompatibilityState compatibility,
        RuntimeCapabilityLifecycleState? lifecycle,
        IReadOnlyList<PluginDiagnostic>? diagnostics)
    {
        ArgumentNullException.ThrowIfNull(capabilityId);

        CapabilityId = capabilityId;
        CapabilityType = capabilityType;
        ContractVersion = contractVersion;
        Initialization = initialization;
        Health = health;
        Compatibility = compatibility;
        Lifecycle = lifecycle;
        Diagnostics = Array.AsReadOnly(diagnostics?.ToArray() ?? []);
    }

    /// <summary>The Capability identity.</summary>
    public CapabilityId CapabilityId { get; }

    /// <summary>The declared Capability type.</summary>
    public CapabilityType CapabilityType { get; }

    /// <summary>The declared contract version, when available.</summary>
    public string? ContractVersion { get; }

    /// <summary>The observed initialization state.</summary>
    public RuntimeInitializationState Initialization { get; }

    /// <summary>The observed health state. No contributor means Unknown.</summary>
    public RuntimeHealthStatus Health { get; }

    /// <summary>The evaluated compatibility state.</summary>
    public RuntimeCompatibilityState Compatibility { get; }

    /// <summary>The observed lifecycle snapshot, when available.</summary>
    public RuntimeCapabilityLifecycleState? Lifecycle { get; }

    /// <summary>Diagnostics correlated to this Capability.</summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }
}

/// <summary>
/// An immutable Plugin inventory observation.
/// </summary>
public sealed record RuntimePluginInventoryEntry
{
    /// <summary>
    /// Initializes a Plugin inventory observation.
    /// </summary>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="version">The declared Plugin version.</param>
    /// <param name="packageId">The declared package identity, when available.</param>
    /// <param name="packageVersion">The declared package version, when available.</param>
    /// <param name="packageDigest">The declared digest, when available.</param>
    /// <param name="digestEvidence">Evidence that the digest was verified.</param>
    /// <param name="installation">The installation evidence.</param>
    /// <param name="registration">The catalog registration state.</param>
    /// <param name="compatibility">The evaluated compatibility state.</param>
    /// <param name="capabilities">The Capability observations.</param>
    /// <param name="diagnostics">Diagnostics correlated to this Plugin.</param>
    /// <exception cref="ArgumentNullException">An identity, version, or collection is <see langword="null"/>.</exception>
    public RuntimePluginInventoryEntry(
        PluginId pluginId,
        SemanticVersion version,
        string? packageId,
        SemanticVersion? packageVersion,
        string? packageDigest,
        RuntimePackageDigestEvidence digestEvidence,
        RuntimeInstallationEvidence installation,
        RuntimeRegistrationState registration,
        RuntimeCompatibilityState compatibility,
        IReadOnlyList<RuntimeCapabilityInventoryEntry> capabilities,
        IReadOnlyList<PluginDiagnostic>? diagnostics)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(capabilities);

        PluginId = pluginId;
        Version = version;
        PackageId = packageId;
        PackageVersion = packageVersion;
        PackageDigest = packageDigest;
        DigestEvidence = digestEvidence;
        Installation = installation;
        Registration = registration;
        Compatibility = compatibility;
        Capabilities = Array.AsReadOnly(capabilities.ToArray());
        Diagnostics = Array.AsReadOnly(diagnostics?.ToArray() ?? []);
    }

    /// <summary>The Plugin identity.</summary>
    public PluginId PluginId { get; }

    /// <summary>The declared Plugin version.</summary>
    public SemanticVersion Version { get; }

    /// <summary>The declared package identity, when available.</summary>
    public string? PackageId { get; }

    /// <summary>The declared package version, when available.</summary>
    public SemanticVersion? PackageVersion { get; }

    /// <summary>The author-declared digest, when available.</summary>
    public string? PackageDigest { get; }

    /// <summary>Evidence that the digest was verified.</summary>
    public RuntimePackageDigestEvidence DigestEvidence { get; }

    /// <summary>The installation evidence.</summary>
    public RuntimeInstallationEvidence Installation { get; }

    /// <summary>The catalog registration state.</summary>
    public RuntimeRegistrationState Registration { get; }

    /// <summary>The evaluated compatibility state.</summary>
    public RuntimeCompatibilityState Compatibility { get; }

    /// <summary>The Capability observations.</summary>
    public IReadOnlyList<RuntimeCapabilityInventoryEntry> Capabilities { get; }

    /// <summary>Diagnostics correlated to this Plugin.</summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }
}

/// <summary>
/// An immutable, Gateway-owned inventory snapshot.
/// </summary>
/// <remarks>
/// This contract contains no transport, session, heartbeat, or persistence
/// concerns. Those belong to later integration stages.
/// </remarks>
public sealed record RuntimePluginInventorySnapshot
{
    /// <summary>
    /// Initializes an inventory snapshot with defensive copies of its collections.
    /// </summary>
    /// <param name="collectedAtUtc">When the snapshot was collected.</param>
    /// <param name="outcome">The collection completeness.</param>
    /// <param name="plugins">The Plugin observations.</param>
    /// <param name="diagnostics">Collection-level diagnostics.</param>
    /// <exception cref="ArgumentNullException">The plugin collection is <see langword="null"/>.</exception>
    public RuntimePluginInventorySnapshot(
        DateTimeOffset collectedAtUtc,
        RuntimeCollectionOutcome outcome,
        IReadOnlyList<RuntimePluginInventoryEntry> plugins,
        IReadOnlyList<PluginDiagnostic>? diagnostics)
    {
        ArgumentNullException.ThrowIfNull(plugins);

        CollectedAtUtc = collectedAtUtc;
        Outcome = outcome;
        Plugins = Array.AsReadOnly(plugins.ToArray());
        Diagnostics = Array.AsReadOnly(diagnostics?.ToArray() ?? []);
    }

    /// <summary>When the snapshot was collected.</summary>
    public DateTimeOffset CollectedAtUtc { get; }

    /// <summary>The collection completeness.</summary>
    public RuntimeCollectionOutcome Outcome { get; }

    /// <summary>The Plugin observations.</summary>
    public IReadOnlyList<RuntimePluginInventoryEntry> Plugins { get; }

    /// <summary>Collection-level diagnostics.</summary>
    public IReadOnlyList<PluginDiagnostic> Diagnostics { get; }
}
