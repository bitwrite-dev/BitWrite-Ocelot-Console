namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// The declarative metadata a Plugin package publishes to BitWrite hosts.
/// </summary>
/// <remarks>
/// <para>
/// The Manifest is the stable contract between a Plugin package and the Control
/// Plane or Gateway that consumes it. Values are intentionally represented as
/// strings so that a host can validate a Manifest document and return structured
/// diagnostics instead of failing during deserialization or construction.
/// </para>
/// <para>
/// Use <see cref="PluginManifestValidator"/> to validate a Manifest before it is
/// registered, published, or activated. The Manifest must not contain secrets or
/// raw configuration values.
/// </para>
/// </remarks>
public sealed record PluginManifest
{
    /// <summary>
    /// Gets or sets the Manifest schema version, for example <c>1.0</c>.
    /// </summary>
    public string? ManifestVersion { get; set; }

    /// <summary>
    /// Gets or sets the stable Plugin ID.
    /// </summary>
    public string? Id { get; set; }

    /// <summary>
    /// Gets or sets the human-readable Plugin name.
    /// </summary>
    public string? Name { get; set; }

    /// <summary>
    /// Gets or sets the Semantic Versioning 2.0.0 package version.
    /// </summary>
    public string? Version { get; set; }

    /// <summary>
    /// Gets or sets an optional human-readable description.
    /// </summary>
    public string? Description { get; set; }

    /// <summary>
    /// Gets or sets an optional Lucide icon name used by the Control Plane UI.
    /// The value is a semantic icon key, not executable markup or an external URL.
    /// </summary>
    public string? Icon { get; set; }

    /// <summary>
    /// Gets or sets the publisher or owner identity.
    /// </summary>
    public string? Publisher { get; set; }

    /// <summary>
    /// Gets or sets the optional license identifier or license description.
    /// </summary>
    public string? License { get; set; }

    /// <summary>
    /// Gets or sets an optional absolute HTTP or HTTPS documentation URL.
    /// </summary>
    public string? DocumentationUrl { get; set; }

    /// <summary>
    /// Gets or sets an optional absolute HTTP or HTTPS source repository URL.
    /// </summary>
    public string? SourceRepository { get; set; }

    /// <summary>
    /// Gets or sets the optional NuGet package ID that contains the Plugin.
    /// </summary>
    public string? PackageId { get; set; }

    /// <summary>
    /// Gets or sets the optional package digest or artifact hash, when known.
    /// </summary>
    public string? PackageDigest { get; set; }

    /// <summary>
    /// Gets or sets the host compatibility declaration.
    /// </summary>
    public PluginCompatibility? Compatibility { get; set; }

    /// <summary>
    /// Gets or sets the Plugin group that determines where the Plugin is configured.
    /// </summary>
    /// <remarks>
    /// Every Plugin belongs to exactly one group: <see cref="PluginGroup.Gateway"/> for
    /// Gateway-wide settings, or <see cref="PluginGroup.ServiceRoute"/> for Service or
    /// Route settings.
    /// </remarks>
    public PluginGroup Group { get; set; }

    /// <summary>
    /// Gets or sets the optional runtime facts, contexts, or conditions this Plugin makes available.
    /// </summary>
    /// <remarks>
    /// These are descriptive Manifest metadata only. They do not identify a provider
    /// Plugin and do not create independently managed entities or a dependency graph.
    /// </remarks>
    public IReadOnlyList<string>? Provides { get; set; }

    /// <summary>
    /// Gets or sets the optional runtime facts, contexts, or conditions this Plugin requires.
    /// </summary>
    /// <remarks>
    /// These are descriptive Manifest metadata only. They do not identify a provider
    /// Plugin and do not create independently managed entities or a dependency graph.
    /// </remarks>
    public IReadOnlyList<string>? Requires { get; set; }

    /// <summary>
    /// Gets or sets the optional Plugin dependencies.
    /// </summary>
    public IReadOnlyList<PluginDependency>? Dependencies { get; set; }

    /// <summary>
    /// Gets or sets the optional deprecation or retirement metadata.
    /// </summary>
    public PluginDeprecation? Deprecation { get; set; }
}
