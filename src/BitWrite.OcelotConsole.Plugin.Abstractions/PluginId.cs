using System.Diagnostics.CodeAnalysis;

namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// The stable, case-sensitive identity of a Plugin.
/// </summary>
/// <remarks>
/// <para>
/// A Plugin ID is independent of the NuGet package ID, the assembly name, and the
/// display name. It must remain stable for the lifetime of the Plugin because
/// Control Plane bindings, persisted configuration, and Gateway inventories refer
/// to it.
/// </para>
/// <para>
/// Use a reverse-DNS style value such as <c>com.example.rate-limiting</c> or a
/// package-style kebab-case value such as <c>plugin-rate-limiting</c>. The host
/// does not normalize the value, so authors must treat it as case-sensitive.
/// </para>
/// </remarks>
public sealed record PluginId
{
    /// <summary>
    /// The maximum length of a Plugin ID.
    /// </summary>
    public const int MaxLength = ContractIdentifier.MaxLength;

    private PluginId(string value) => Value = value;

    /// <summary>
    /// The declared identifier value.
    /// </summary>
    public string Value { get; }

    /// <summary>
    /// Creates a validated Plugin ID.
    /// </summary>
    /// <param name="value">The identifier value.</param>
    /// <returns>A validated Plugin ID.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="value"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="value"/> is empty, too long, or contains unsupported characters.</exception>
    public static PluginId Create(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        if (!ContractIdentifier.IsValid(value))
        {
            throw new ArgumentException(
                $"A Plugin ID must be 1-{MaxLength} ASCII characters, start and end with a letter or digit, " +
                "and contain only letters, digits, dots, hyphens, or underscores.",
                nameof(value));
        }

        return new PluginId(value);
    }

    /// <summary>
    /// Attempts to create a validated Plugin ID.
    /// </summary>
    /// <param name="value">The candidate identifier value.</param>
    /// <param name="pluginId">The validated identifier when the method succeeds; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when <paramref name="value"/> is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryCreate(string? value, [NotNullWhen(true)] out PluginId? pluginId)
    {
        if (ContractIdentifier.IsValid(value))
        {
            pluginId = new PluginId(value!);
            return true;
        }

        pluginId = null;
        return false;
    }

    /// <inheritdoc />
    public override string ToString() => Value;
}
