using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

/// <summary>
/// Owns the current Redis representation of Service/Route Plugin bindings.
/// The persisted contract is PluginId-based; legacy binding shapes are not migrated.
/// </summary>
internal static class PluginBindingPersistence
{
    private sealed record StoredPluginBinding(
        string PluginId,
        bool Required,
        string? Configuration,
        string Activation);

    public static string Serialize(IReadOnlyList<PluginBinding> bindings) =>
        RedisSerializer.Serialize(bindings
            .Select(binding => new StoredPluginBinding(
                binding.PluginId.Value,
                binding.Required,
                binding.Configuration,
                binding.Activation.ToString()))
            .ToArray());

    public static List<PluginBinding> Deserialize(string? json, string resourceName)
    {
        if (string.IsNullOrWhiteSpace(json))
            return [];

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw InvalidRecord(resourceName, "the root value must be an array");

            var bindings = new List<PluginBinding>();
            var seenPluginIds = new HashSet<string>(StringComparer.Ordinal);

            foreach (var element in document.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                    throw InvalidRecord(resourceName, "each binding must be an object");

                if (!element.TryGetProperty("pluginId", out var idElement) ||
                    idElement.ValueKind != JsonValueKind.String)
                {
                    throw InvalidRecord(resourceName, "each binding must contain a string pluginId");
                }

                var pluginId = idElement.GetString();
                if (string.IsNullOrWhiteSpace(pluginId) ||
                    !string.Equals(pluginId, pluginId.Trim(), StringComparison.Ordinal))
                {
                    throw InvalidRecord(resourceName, "pluginId must be a non-empty exact Plugin identity");
                }

                if (!element.TryGetProperty("required", out var requiredElement) ||
                    requiredElement.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    throw InvalidRecord(resourceName, "each binding must contain a Boolean required value");
                }

                string? configuration = null;
                if (element.TryGetProperty("configuration", out var configurationElement))
                {
                    if (configurationElement.ValueKind == JsonValueKind.String)
                        configuration = configurationElement.GetString();
                    else if (configurationElement.ValueKind != JsonValueKind.Null)
                        throw InvalidRecord(resourceName, "configuration must be a string or null");
                }

                if (!element.TryGetProperty("activation", out var activationElement) ||
                    activationElement.ValueKind != JsonValueKind.String)
                {
                    throw InvalidRecord(resourceName, "each binding must contain an activation value");
                }

                var activationText = activationElement.GetString();
                if (!Enum.TryParse<PluginActivation>(activationText, ignoreCase: false, out var activation) ||
                    !Enum.IsDefined(activation))
                {
                    throw InvalidRecord(resourceName, "activation contains an unsupported value");
                }

                var id = PluginId.From(pluginId);
                if (!seenPluginIds.Add(id.Value))
                    throw InvalidRecord(resourceName, $"Plugin '{id.Value}' is bound more than once");

                bindings.Add(new PluginBinding(
                    id,
                    requiredElement.GetBoolean(),
                    configuration,
                    activation));
            }

            return bindings;
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (
            exception is JsonException or DomainException or ArgumentException or FormatException)
        {
            throw new InvalidDataException(
                $"Persisted {resourceName} PluginBindings do not match the current PluginId-based format. " +
                "Correct or reset the affected development data; no legacy binding migration is performed.",
                exception);
        }
    }

    private static InvalidDataException InvalidRecord(string resourceName, string reason) =>
        new(
            $"Persisted {resourceName} PluginBindings are invalid: {reason}. " +
            "The current PluginId-based format is required; no legacy binding migration is performed.");
}
