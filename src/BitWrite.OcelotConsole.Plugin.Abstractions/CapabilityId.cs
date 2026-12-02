using System.Diagnostics.CodeAnalysis;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// The stable, case-sensitive identity of a Plugin Capability.
/// </summary>
/// <remarks>
/// <para>
/// A Capability ID is scoped logically to a Plugin but is declared explicitly so
/// that it remains stable when it is persisted, bound to a route, or reported by
/// a Gateway. Capability IDs are not inferred from the Plugin name or package.
/// </para>
/// <para>
/// Use the same identifier rules as <see cref="PluginId"/>: ASCII letters, digits,
/// dots, hyphens, and underscores, starting and ending with a letter or digit.
/// </para>
/// </remarks>
public sealed record CapabilityId
{
    /// <summary>
    /// The maximum length of a Capability ID.
    /// </summary>
    public const int MaxLength = ContractIdentifier.MaxLength;

    private CapabilityId(string value) => Value = value;

    /// <summary>
    /// The declared identifier value.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Creates a validated Capability ID.
    /// </summary>
    /// <param name="value">The identifier value.</param>
    /// <returns>A validated Capability ID.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty, too long, or contains unsupported characters.</exception>
    public static CapabilityId Create(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!ContractIdentifier.IsValid(value))
        {
            throw new ArgumentException(
                $"A Capability ID must be 1-{MaxLength} ASCII characters, start and end with a letter or digit, " +
                "and contain only letters, digits, dots, hyphens, or underscores.",
                nameof(value));
        }

        return new CapabilityId(value);
    }

    /// <summary>
    /// Attempts to create a validated Capability ID.
    /// </summary>
    /// <param name="value">The candidate identifier value.</param>
    /// <param name="capabilityId">The validated identifier when the method succeeds; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryCreate(string? value, [NotNullWhen(true)] out CapabilityId? capabilityId)
    {
        if (ContractIdentifier.IsValid(value))
        {
            capabilityId = new CapabilityId(value!);
            return true;
        }

        capabilityId = null;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}
