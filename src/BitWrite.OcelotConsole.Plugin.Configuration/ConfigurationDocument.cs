using System.Diagnostics.CodeAnalysis;
using System.Text.Json;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// The effective JSON configuration supplied to a Configuration Capability.
/// </summary>
/// <remarks>
/// The host validates the JSON before invoking a Capability. Use
/// <see cref="TryFromJson"/> when the source may be untrusted, or
/// <see cref="FromJson"/> when invalid JSON should fail immediately.
/// </remarks>
public sealed record ConfigurationDocument
{
    private ConfigurationDocument(string? json, JsonElement? root)
    {
        Json = json;
        Root = root;
    }

    /// <summary>
    /// An empty configuration document.
    /// </summary>
    public static ConfigurationDocument Empty { get; } = new(null, null);

    /// <summary>
    /// The raw JSON, or <see langword="null"/> when no configuration is present.
    /// </summary>
    public string? Json { get; }

    /// <summary>
    /// The parsed JSON root, or <see langword="null"/> when no configuration is present.
    /// </summary>
    public JsonElement? Root { get; }

    /// <summary>
    /// Gets a value indicating whether the document has no configuration.
    /// </summary>
    public bool IsEmpty => Root is null;

    /// <summary>
    /// Parses a configuration document.
    /// </summary>
    /// <param name="json">The JSON text, or <see langword="null"/> or whitespace for an empty document.</param>
    /// <returns>The parsed document.</returns>
    /// <exception cref="JsonException"><paramref name="json"/> is not valid JSON.</exception>
    public static ConfigurationDocument FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Empty;
        }

        using var document = JsonDocument.Parse(json);
        return new ConfigurationDocument(json, document.RootElement.Clone());
    }

    /// <summary>
    /// Attempts to parse a configuration document without throwing for invalid JSON.
    /// </summary>
    /// <param name="json">The JSON text, or <see langword="null"/> or whitespace for an empty document.</param>
    /// <param name="document">The parsed document when the method succeeds; otherwise <see langword="null"/>.</param>
    /// <param name="error">A safe error message when the method fails; otherwise <see langword="null"/>.</param>
    /// <returns><see langword="true"/> when the JSON is valid; otherwise <see langword="false"/>.</returns>
    public static bool TryFromJson(
        string? json,
        [NotNullWhen(true)] out ConfigurationDocument? document,
        out string? error)
    {
        try
        {
            document = FromJson(json);
            error = null;
            return true;
        }
        catch (JsonException)
        {
            document = null;
            error = "Configuration JSON is not valid.";
            return false;
        }
    }
}
