using System.Text.Json;
using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Consumers;

internal sealed record ConsumerIdentityOptions(ConsumerIdentitySource Source, string Name)
{
    public static bool TryParse(
        RuntimeConfiguration configuration,
        out ConsumerIdentityOptions? options,
        out string? error)
    {
        options = null;
        error = null;

        if (configuration.IsEmpty || string.IsNullOrWhiteSpace(configuration.Json))
        {
            error = "Consumers Plugin configuration is required for an active Plugin entry.";
            return false;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(configuration.Json);
        }
        catch (JsonException)
        {
            error = "Consumers Plugin configuration must be valid JSON.";
            return false;
        }

        using (document)
        {
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                error = "Consumers Plugin configuration must be a JSON object.";
                return false;
            }

            var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.String ||
                    !values.TryAdd(property.Name, property.Value.GetString()))
                {
                    error = "Consumers Plugin configuration contains a duplicate property or a non-string value.";
                    return false;
                }

                if (!new[] { "source", "headerName", "claimType" }
                    .Contains(property.Name, StringComparer.OrdinalIgnoreCase))
                {
                    error = "Consumers Plugin configuration contains an unsupported property.";
                    return false;
                }
            }

            values.TryGetValue("source", out var source);
            values.TryGetValue("headerName", out var headerName);
            values.TryGetValue("claimType", out var claimType);

            if (string.Equals(source, "Header", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsValidHeaderName(headerName) || claimType is not null)
                {
                    error = "A valid headerName, and no claimType, is required when source is Header.";
                    return false;
                }

                options = new ConsumerIdentityOptions(ConsumerIdentitySource.Header, headerName!);
                return true;
            }

            if (string.Equals(source, "Claim", StringComparison.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(claimType) ||
                    claimType.Length > 256 ||
                    claimType.Any(char.IsControl) ||
                    headerName is not null)
                {
                    error = "A valid claimType, and no headerName, is required when source is Claim.";
                    return false;
                }

                options = new ConsumerIdentityOptions(ConsumerIdentitySource.Claim, claimType);
                return true;
            }

            error = "source must be either Header or Claim.";
            return false;
        }
    }

    private static bool IsValidHeaderName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256)
        {
            return false;
        }

        return value.All(character =>
            char.IsAsciiLetterOrDigit(character) ||
            character is '!' or '#' or '$' or '%' or '&' or '\'' or '*' or '+' or
                '-' or '.' or '^' or '_' or '|' or '~');
    }
}
