using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// Validates Configuration Plugin schema and default metadata.
/// </summary>
/// <remarks>
/// This validator checks metadata shape and JSON syntax. It does not evaluate the
/// JSON Schema against configuration values; that is the host adapter's
/// responsibility because it depends on the selected schema library and Ocelot
/// version.
/// </remarks>
public static class ConfigurationSchemaValidator
{
    /// <summary>
    /// Validates a configuration schema.
    /// </summary>
    /// <param name="schema">The schema to validate.</param>
    /// <param name="expectedScope">The scope the host requested, when known.</param>
    /// <param name="pluginId">The Plugin identity when known.</param>
    /// <param name="capabilityId">The Capability identity when known.</param>
    /// <returns>The validation result.</returns>
    public static ConfigurationValidationResult Validate(
        ConfigurationSchema? schema,
        ConfigurationScope? expectedScope = null,
        PluginId? pluginId = null,
        CapabilityId? capabilityId = null)
    {
        var diagnostics = new List<PluginDiagnostic>();

        if (schema is null)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingConfigurationSchema,
                "A configuration schema is required.",
                pluginId,
                capabilityId,
                "schema");

            return new ConfigurationValidationResult(diagnostics);
        }

        if (schema.Scope == ConfigurationScope.Unspecified ||
            !Enum.IsDefined(typeof(ConfigurationScope), schema.Scope))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidConfigurationSchemaScope,
                "A supported configuration schema scope is required.",
                pluginId,
                capabilityId,
                "schema.scope");
        }
        else if (expectedScope is not null && schema.Scope != expectedScope.Value)
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.ConfigurationSchemaScopeMismatch,
                $"The configuration schema scope '{schema.Scope}' does not match the requested scope '{expectedScope}'.",
                pluginId,
                capabilityId,
                "schema.scope");
        }

        if (string.IsNullOrWhiteSpace(schema.SchemaVersion))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingConfigurationSchemaVersion,
                "A configuration schema version is required.",
                pluginId,
                capabilityId,
                "schema.version");
        }

        if (string.IsNullOrWhiteSpace(schema.JsonSchema))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.MissingConfigurationSchema,
                "A JSON Schema document is required.",
                pluginId,
                capabilityId,
                "schema.jsonSchema");
        }
        else if (!TryParseJson(schema.JsonSchema, out var schemaRoot) || !IsSchemaRoot(schemaRoot))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidConfigurationSchema,
                "The configuration schema must be valid JSON with an object or boolean root.",
                pluginId,
                capabilityId,
                "schema.jsonSchema");
        }

        if (!string.IsNullOrWhiteSpace(schema.DefaultConfiguration) &&
            (!TryParseJson(schema.DefaultConfiguration, out var defaultRoot) ||
             defaultRoot.ValueKind != JsonValueKind.Object))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidConfigurationDefault,
                "The default configuration must be valid JSON with an object root.",
                pluginId,
                capabilityId,
                "schema.defaultConfiguration");
        }

        return new ConfigurationValidationResult(diagnostics);
    }

    private static bool IsSchemaRoot(JsonElement root) =>
        root.ValueKind is JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False;

    private static bool TryParseJson(string? json, out JsonElement root)
    {
        root = default;

        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static void Add(
        List<PluginDiagnostic> diagnostics,
        string code,
        string message,
        PluginId? pluginId,
        CapabilityId? capabilityId,
        string path)
    {
        diagnostics.Add(new PluginDiagnostic(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.ConfigurationValidation,
            message,
            pluginId,
            capabilityId,
            path));
    }
}
