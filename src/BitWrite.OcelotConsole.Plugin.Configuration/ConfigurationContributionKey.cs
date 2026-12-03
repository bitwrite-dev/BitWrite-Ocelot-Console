using System.Diagnostics.CodeAnalysis;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// The stable logical key of a configuration contribution.
/// </summary>
/// <remarks>
/// The key identifies a supported contribution slot. It is not an Ocelot JSON
/// path; the Control Plane adapter maps the key to version-specific output.
/// </remarks>
public sealed record ConfigurationContributionKey
{
    /// <summary>
    /// The maximum length of a contribution key.
    /// </summary>
    public const int MaxLength = 128;

    private ConfigurationContributionKey(string value) => Value = value;

    /// <summary>
    /// The key value.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Creates a validated contribution key.
    /// </summary>
    /// <param name="value">The key value.</param>
    /// <returns>A validated contribution key.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty, too long, or malformed.</exception>
    public static ConfigurationContributionKey Create(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!IsValid(value))
        {
            throw new ArgumentException(
                $"A configuration contribution key must be 1-{MaxLength} ASCII characters, " +
                "start and end with a letter or digit, and contain only letters, digits, dots, hyphens, or underscores.",
                nameof(value));
        }

        return new ConfigurationContributionKey(value);
    }

    /// <summary>
    /// Attempts to create a validated contribution key.
    /// </summary>
    /// <param name="value">The candidate key value.</param>
    /// <param name="key">The validated key when the method succeeds; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryCreate(
        string? value,
        [NotNullWhen(true)] out ConfigurationContributionKey? key)
    {
        if (IsValid(value))
        {
            key = new ConfigurationContributionKey(value!);
            return true;
        }

        key = null;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => Value;

    private static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength)
        {
            return false;
        }

        if (!IsLetterOrDigit(value[0]) || !IsLetterOrDigit(value[^1]))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!IsAllowed(character))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAllowed(char character) =>
        IsLetterOrDigit(character) || character is '.' or '-' or '_';

    private static bool IsLetterOrDigit(char character) =>
        character is >= 'a' and <= 'z'
            or >= 'A' and <= 'Z'
            or >= '0' and <= '9';
}
