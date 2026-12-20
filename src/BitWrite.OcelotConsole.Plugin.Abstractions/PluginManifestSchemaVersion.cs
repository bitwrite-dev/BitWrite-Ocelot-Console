using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// The schema version of a Plugin Manifest.
/// </summary>
/// <remarks>
/// <para>
/// The Manifest schema version is independent of the Plugin package version and
/// the Plugin contract version. It identifies the shape and validation rules
/// of the Manifest document itself.
/// </para>
/// <para>
/// The current schema is <c>1.0</c>. A host accepts only the current major and
/// minor versions it knows about; unknown major or newer minor versions are
/// rejected so that a host never silently ignores metadata it cannot interpret.
/// </para>
/// <para>
/// The Plugin-first Manifest shape (Plugin group and optional <c>Provides</c> /
/// <c>Requires</c> instead of legacy capability descriptors) is retained at <c>1.0</c>
/// deliberately. The authoring packages are preview releases versioned in
/// lock-step, and the direct-replacement policy explicitly drops compatibility
/// with the unreleased legacy Manifest, so no mixed host/Plugin version
/// combination can exist. The version is bumped when the first stable Manifest
/// schema is published, not for preview-only shape changes.
/// </para>
/// </remarks>
public sealed record PluginManifestSchemaVersion
{
    private static readonly Regex VersionPattern = new(
        "^(?<major>0|[1-9][0-9]*)\\.(?<minor>0|[1-9][0-9]*)$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private PluginManifestSchemaVersion(int major, int minor)
    {
        Major = major;
        Minor = minor;
    }

    /// <summary>
    /// The major version supported by this package.
    /// </summary>
    public const int CurrentMajor = 1;

    /// <summary>
    /// The minor version supported by this package.
    /// </summary>
    public const int CurrentMinor = 0;

    /// <summary>
    /// The current Manifest schema version.
    /// </summary>
    public static PluginManifestSchemaVersion Current { get; } = new(CurrentMajor, CurrentMinor);

    /// <summary>
    /// The major version component.
    /// </summary>
    public int Major { get; }

    /// <summary>
    /// The minor version component.
    /// </summary>
    public int Minor { get; }

    /// <summary>
    /// Gets a value indicating whether this host supports the schema version.
    /// </summary>
    public bool IsSupported => Major == CurrentMajor && Minor <= CurrentMinor;

    /// <summary>
    /// Parses a Manifest schema version in <c>major.minor</c> form.
    /// </summary>
    /// <param name="value">The version text.</param>
    /// <returns>The parsed schema version.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not a valid <c>major.minor</c> schema version.</exception>
    public static PluginManifestSchemaVersion Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!TryParse(value, out var version))
        {
            throw new FormatException(
                $"'{value}' is not a valid Plugin Manifest schema version. Expected '<major>.<minor>'.");
        }

        return version;
    }

    /// <summary>
    /// Attempts to parse a Manifest schema version in <c>major.minor</c> form.
    /// </summary>
    /// <param name="value">The version text.</param>
    /// <param name="version">The parsed version when the method succeeds; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(
        string? value,
        [NotNullWhen(true)] out PluginManifestSchemaVersion? version)
    {
        version = null;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var match = VersionPattern.Match(value);
        if (!match.Success)
        {
            return false;
        }

        if (!int.TryParse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(match.Groups["minor"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var minor))
        {
            return false;
        }

        version = new PluginManifestSchemaVersion(major, minor);
        return true;
    }

    /// <inheritdoc />
    public override string ToString() => $"{Major}.{Minor}";
}
