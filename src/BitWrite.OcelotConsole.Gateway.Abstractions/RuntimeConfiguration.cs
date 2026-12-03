using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The effective JSON configuration supplied to a Runtime Capability.
/// </summary>
/// <remarks>
/// The host validates the JSON before invoking a Capability. Use
/// <see cref="TryFromJson"/> when the source may be untrusted, or
/// <see cref="FromJson"/> when invalid JSON should fail immediately.
/// </remarks>
public sealed record RuntimeConfiguration
{
    private RuntimeConfiguration(string? json, JsonElement? root)
    {
        Json = json;
        Root = root;
    }

    /// <summary>
    /// An empty Runtime configuration.
    /// </summary>
    public static RuntimeConfiguration Empty { get; } = new(null, null);

    /// <summary>
    /// The raw JSON, or <see langword="null"/> when no configuration is present.
    /// </summary>
    public string? Json { get; }

    /// <summary>
    /// The parsed JSON root, or <see langword="null"/> when no configuration is present.
    /// </summary>
    public JsonElement? Root { get; }

    /// <summary>
    /// Gets a value indicating whether the configuration is empty.
    /// </summary>
    public bool IsEmpty => Root is null;

    /// <summary>
    /// Parses a Runtime configuration.
    /// </summary>
    /// <param name="json">The JSON text, or <see langword="null"/> or whitespace for an empty configuration.</param>
    /// <returns>The parsed configuration.</returns>
    /// <exception cref="JsonException"><paramref name="json"/> is not valid JSON.</exception>
    public static RuntimeConfiguration FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Empty;
        }

        using var document = JsonDocument.Parse(json);
        return new RuntimeConfiguration(json, document.RootElement.Clone());
    }

    /// <summary>
    /// Attempts to parse a Runtime configuration without throwing for invalid JSON.
    /// </summary>
    /// <param name="json">The JSON text, or <see langword="null"/> or whitespace for an empty configuration.</param>
    /// <param name="configuration">The parsed configuration when the method succeeds; otherwise <see langword="null"/>.</param>
    /// <param name="error">A safe error message when the method fails; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the JSON is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryFromJson(
        string? json,
        [NotNullWhen(true)] out RuntimeConfiguration? configuration,
        out string? error)
    {
        try
        {
            configuration = FromJson(json);
            error = null;
            return true;
        }
        catch (JsonException)
        {
            configuration = null;
            error = "Runtime configuration JSON is not valid.";
            return false;
        }
    }
}
