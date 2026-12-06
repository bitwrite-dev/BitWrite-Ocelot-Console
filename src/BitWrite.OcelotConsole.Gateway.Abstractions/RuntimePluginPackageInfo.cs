using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Declared package identity metadata for a registered Runtime Plugin.
/// </summary>
/// <remarks>
/// <para>
/// Values are copied from the Plugin Manifest when the catalog is constructed;
/// they are not derived from files, assemblies, or package feeds at runtime.
/// <see cref="PackageId"/> and <see cref="PackageDigest"/> are
/// <see langword="null"/> when the author did not declare them.
/// </para>
/// <para>
/// The digest is author-declared Manifest metadata whose algorithm and source
/// are defined by the publishing workflow, not by this catalog. This type does
/// not verify signatures, authenticity, or file integrity; it exists so
/// inventory surfaces can report exactly what the Manifest declares.
/// </para>
/// </remarks>
/// <param name="PluginId">The stable Plugin identity.</param>
/// <param name="Version">The Semantic Versioning 2.0.0 package version.</param>
/// <param name="PackageId">The optional NuGet package ID that contains the Plugin.</param>
/// <param name="PackageDigest">The optional author-declared package digest or artifact hash.</param>
public sealed record RuntimePluginPackageInfo(
    PluginId PluginId,
    SemanticVersion Version,
    string? PackageId,
    string? PackageDigest);
