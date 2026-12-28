using System.Text.Json;
using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier;

internal sealed record ResponseModifierOptions(int? StatusCode, IReadOnlyDictionary<string, string> Headers)
{
    private static readonly HashSet<string> ReservedHeaders = new(StringComparer.OrdinalIgnoreCase)
    {
        "connection", "content-encoding", "content-length", "keep-alive", "te",
        "trailer", "transfer-encoding", "upgrade"
    };

    public static bool TryParse(
        RuntimeConfiguration configuration,
        out ResponseModifierOptions? options,
        out string? error)
    {
        options = null;
        error = null;

        if (configuration.IsEmpty || string.IsNullOrWhiteSpace(configuration.Json))
        {
            error = "Response Modifier Plugin configuration is required for an active Plugin entry.";
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(configuration.Json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Fail("Response Modifier configuration must be a JSON object.", out error);

            int? statusCode = null;
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in root.EnumerateObject())
            {
                if (string.Equals(property.Name, "statusCode", StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind != JsonValueKind.Number ||
                        !property.Value.TryGetInt32(out var value) ||
                        value is < 200 or > 599)
                        return Fail("statusCode must be an integer between 200 and 599.", out error);

                    statusCode = value;
                }
                else if (string.Equals(property.Name, "headers", StringComparison.OrdinalIgnoreCase))
                {
                    if (property.Value.ValueKind != JsonValueKind.Object)
                        return Fail("headers must be a JSON object of string values.", out error);

                    foreach (var header in property.Value.EnumerateObject())
                    {
                        if (!IsValidHeaderName(header.Name) ||
                            ReservedHeaders.Contains(header.Name) ||
                            header.Value.ValueKind != JsonValueKind.String ||
                            header.Value.GetString() is not { } headerValue ||
                            headerValue.Length > 1024 ||
                            headerValue.Any(char.IsControl) ||
                            !headers.TryAdd(header.Name, headerValue))
                            return Fail($"Header '{header.Name}' is invalid or cannot be modified by this Plugin.", out error);
                    }
                }
                else
                {
                    return Fail($"Unsupported Response Modifier configuration property '{property.Name}'.", out error);
                }
            }

            if (headers.Count > 32)
                return Fail("At most 32 response headers may be configured.", out error);

            options = new ResponseModifierOptions(statusCode, headers);
            return true;
        }
        catch (JsonException)
        {
            return Fail("Response Modifier configuration must be valid JSON.", out error);
        }
    }

    private static bool IsValidHeaderName(string value) =>
        value.Length is > 0 and <= 128 &&
        value.All(character =>
            char.IsAsciiLetterOrDigit(character) ||
            character is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or
                '-' or '.' or '^' or '_' or '`' or '|' or '~');

    private static bool Fail(string message, out string? error)
    {
        error = message;
        return false;
    }
}
