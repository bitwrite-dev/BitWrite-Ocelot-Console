using System.Text;
using System.Text.Json;

namespace BitWrite.OcelotConsole.Domain.Services;

/// <summary>
/// Produces a deterministic JSON representation suitable for artifact hashing.
/// </summary>
/// <remarks>
/// <para>
/// Objects have their properties written in ordinal key order, arrays keep their
/// order, and no insignificant whitespace is emitted. The same logical document
/// therefore serializes to the same bytes regardless of source property order.
/// </para>
/// <para>
/// Numbers keep the source token text (<see cref="JsonElement.GetRawText"/>)
/// rather than being re-formatted. Callers must therefore supply numbers that are
/// already in one canonical spelling; all BitWrite-produced artifacts are written
/// by <see cref="Write"/> from parsed documents with unchanged tokens, so the
/// output is stable across runs and nodes.
/// </para>
/// </remarks>
public static class CanonicalJson
{
    private const int MaxDepth = 64;

    /// <summary>
    /// Parses and canonicalizes a JSON document.
    /// </summary>
    /// <param name="json">The JSON text.</param>
    /// <returns>The canonical JSON text.</returns>
    /// <exception cref="ArgumentException"><paramref name="json"/> is empty or not valid JSON.</exception>
    public static string Canonicalize(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new ArgumentException("A JSON document is required.", nameof(json));
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return Write(document.RootElement);
        }
        catch (JsonException exception)
        {
            throw new ArgumentException("The value is not valid JSON.", nameof(json), exception);
        }
    }

    /// <summary>
    /// Writes one element canonically.
    /// </summary>
    /// <param name="element">The element to write.</param>
    /// <returns>The canonical JSON text.</returns>
    public static string Write(JsonElement element)
    {
        var builder = new StringBuilder();
        WriteElement(builder, element, depth: 0);
        return builder.ToString();
    }

    private static void WriteElement(StringBuilder builder, JsonElement element, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new ArgumentException("The JSON document is nested too deeply.");
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                WriteObject(builder, element, depth);
                break;
            case JsonValueKind.Array:
                WriteArray(builder, element, depth);
                break;
            case JsonValueKind.String:
                WriteString(builder, element.GetString());
                break;
            case JsonValueKind.Number:
                builder.Append(element.GetRawText());
                break;
            case JsonValueKind.True:
                builder.Append("true");
                break;
            case JsonValueKind.False:
                builder.Append("false");
                break;
            case JsonValueKind.Null:
                builder.Append("null");
                break;
            default:
                throw new ArgumentException($"Unsupported JSON value kind '{element.ValueKind}'.");
        }
    }

    private static void WriteObject(StringBuilder builder, JsonElement element, int depth)
    {
        builder.Append('{');

        var first = true;
        foreach (var property in element.EnumerateObject()
                     .OrderBy(property => property.Name, StringComparer.Ordinal))
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            WriteString(builder, property.Name);
            builder.Append(':');
            WriteElement(builder, property.Value, depth + 1);
        }

        builder.Append('}');
    }

    private static void WriteArray(StringBuilder builder, JsonElement element, int depth)
    {
        builder.Append('[');

        var first = true;
        foreach (var item in element.EnumerateArray())
        {
            if (!first)
            {
                builder.Append(',');
            }

            first = false;
            WriteElement(builder, item, depth + 1);
        }

        builder.Append(']');
    }

    private static void WriteString(StringBuilder builder, string? value)
    {
        // JsonSerializer produces deterministic escaping for a given runtime.
        builder.Append(JsonSerializer.Serialize(value));
    }
}
