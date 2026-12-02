using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// A version that follows Semantic Versioning 2.0.0.
/// </summary>
/// <remarks>
/// <para>
/// Numeric components are limited to <see cref="int"/> range. Pre-release and
/// build-metadata identifiers follow the SemVer 2.0.0 grammar, including the rule
/// that numeric pre-release identifiers must not contain leading zeros.
/// </para>
/// <para>
/// <see cref="CompareTo(SemanticVersion?)"/> implements SemVer precedence and
/// ignores build metadata. Record equality is structural and therefore includes
/// build metadata; two versions that differ only by build metadata compare equal
/// for precedence but are not equal values.
/// </para>
/// </remarks>
public sealed record SemanticVersion : IComparable<SemanticVersion>, IComparable
{
    private static readonly Regex VersionPattern = new(
        "^(?<major>0|[1-9][0-9]*)\\.(?<minor>0|[1-9][0-9]*)\\.(?<patch>0|[1-9][0-9]*)" +
        "(?:-(?<prerelease>(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*)" +
        "(?:\\.(?:0|[1-9][0-9]*|[0-9]*[a-zA-Z-][0-9a-zA-Z-]*))*))?" +
        "(?:\\+(?<build>[0-9a-zA-Z-]+(?:\\.[0-9a-zA-Z-]+)*))?$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private SemanticVersion(
        int major,
        int minor,
        int patch,
        string? prerelease,
        string? buildMetadata)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = prerelease;
        BuildMetadata = buildMetadata;
    }

    /// <summary>
    /// The major version component.
    /// </summary>
    public int Major { get; }

    /// <summary>
    /// The minor version component.
    /// </summary>
    public int Minor { get; }

    /// <summary>
    /// The patch version component.
    /// </summary>
    public int Patch { get; }

    /// <summary>
    /// The dot-separated pre-release identifier without the leading hyphen, or
    /// <see langword="null"/> for a release version.
    /// </summary>
    public string? Prerelease { get; }

    /// <summary>
    /// The dot-separated build metadata without the leading plus sign, or
    /// <see langword="null"/> when no build metadata is present.
    /// </summary>
    public string? BuildMetadata { get; }

    /// <summary>
    /// Gets a value indicating whether this is a pre-release version.
    /// </summary>
    public bool IsPrerelease => Prerelease is not null;

    /// <summary>
    /// Parses a Semantic Versioning 2.0.0 value.
    /// </summary>
    /// <param name="value">The version text.</param>
    /// <returns>The parsed version.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="FormatException"><paramref name="value"/> is not a valid SemVer 2.0.0 value.</exception>
    public static SemanticVersion Parse(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!TryParse(value, out var version))
        {
            throw new FormatException($"'{value}' is not a valid Semantic Versioning 2.0.0 value.");
        }

        return version;
    }

    /// <summary>
    /// Attempts to parse a Semantic Versioning 2.0.0 value.
    /// </summary>
    /// <param name="value">The version text.</param>
    /// <param name="version">The parsed version when the method succeeds; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryParse(string? value, [NotNullWhen(true)] out SemanticVersion? version)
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

        if (!TryParseComponent(match.Groups["major"].Value, out var major) ||
            !TryParseComponent(match.Groups["minor"].Value, out var minor) ||
            !TryParseComponent(match.Groups["patch"].Value, out var patch))
        {
            return false;
        }

        var prerelease = match.Groups["prerelease"].Success
            ? match.Groups["prerelease"].Value
            : null;

        var buildMetadata = match.Groups["build"].Success
            ? match.Groups["build"].Value
            : null;

        version = new SemanticVersion(major, minor, patch, prerelease, buildMetadata);
        return true;
    }

    /// <inheritdoc />
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
        {
            return result;
        }

        result = Patch.CompareTo(other.Patch);
        return result != 0 ? result : ComparePrerelease(Prerelease, other.Prerelease);
    }

    /// <inheritdoc />
    int IComparable.CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is SemanticVersion other)
        {
            return CompareTo(other);
        }

        throw new ArgumentException($"Object must be of type {nameof(SemanticVersion)}.", nameof(obj));
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var value = $"{Major}.{Minor}.{Patch}";

        if (Prerelease is not null)
        {
            value += $"-{Prerelease}";
        }

        if (BuildMetadata is not null)
        {
            value += $"+{BuildMetadata}";
        }

        return value;
    }

    private static bool TryParseComponent(string value, out int component) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out component);

    private static int ComparePrerelease(string? left, string? right)
    {
        if (ReferenceEquals(left, right))
        {
            return 0;
        }

        if (left is null)
        {
            return 1;
        }

        if (right is null)
        {
            return -1;
        }

        var leftIdentifiers = left.Split('.');
        var rightIdentifiers = right.Split('.');
        var sharedLength = Math.Min(leftIdentifiers.Length, rightIdentifiers.Length);

        for (var index = 0; index < sharedLength; index++)
        {
            var result = ComparePrereleaseIdentifier(leftIdentifiers[index], rightIdentifiers[index]);
            if (result != 0)
            {
                return result;
            }
        }

        return leftIdentifiers.Length.CompareTo(rightIdentifiers.Length);
    }

    private static int ComparePrereleaseIdentifier(string left, string right)
    {
        var leftIsNumeric = IsNumeric(left);
        var rightIsNumeric = IsNumeric(right);

        if (leftIsNumeric && rightIsNumeric)
        {
            var result = left.Length.CompareTo(right.Length);
            return result != 0 ? result : string.CompareOrdinal(left, right);
        }

        if (leftIsNumeric)
        {
            return -1;
        }

        if (rightIsNumeric)
        {
            return 1;
        }

        return string.CompareOrdinal(left, right);
    }

    private static bool IsNumeric(string value)
    {
        foreach (var character in value)
        {
            if (character is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
