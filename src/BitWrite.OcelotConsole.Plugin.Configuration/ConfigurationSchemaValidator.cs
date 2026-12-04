using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using Json.Schema;
using JsonSchemaDocument = Json.Schema.JsonSchema;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// Validates Configuration Plugin schema, defaults, and configuration values.
/// </summary>
/// <remarks>
/// <para>
/// Supported dialect: JSON Schema draft 2020-12. The implementation uses
/// <c>JsonSchema.Net</c> with <c>System.Text.Json</c>. When a schema omits
/// <c>$schema</c>, draft 2020-12 is assumed.
/// </para>
/// <para>
/// Unknown properties follow JSON Schema semantics: they are allowed unless the
/// schema rejects them with <c>additionalProperties: false</c> or another
/// constraint. Validation messages identify the failing keyword and instance
/// path without echoing configuration values.
/// </para>
/// </remarks>
public static class ConfigurationSchemaValidator
{
    private const string SchemaPath = "schema";
    private const string SchemaJsonPath = "schema.jsonSchema";
    private const string SchemaDefaultPath = "schema.defaultConfiguration";

    private static readonly JsonElement EmptyConfiguration = CreateEmptyConfiguration();
    private static readonly HashSet<string> KnownKeywords = new(StringComparer.Ordinal)
    {
        "$dynamicRef", "$ref", "additionalProperties", "allOf", "anyOf", "const", "contains",
        "dependentRequired", "dependentSchemas", "else", "enum", "exclusiveMaximum",
        "exclusiveMinimum", "format", "if", "items", "maxContains", "maxItems", "maxLength",
        "maxProperties", "maximum", "minContains", "minItems", "minLength", "minProperties",
        "minimum", "multipleOf", "not", "oneOf", "pattern", "patternProperties",
        "prefixItems", "properties", "propertyNames", "required", "then", "type",
        "unevaluatedItems", "unevaluatedProperties", "uniqueItems"
    };
    private static readonly EvaluationOptions EvaluationOptions = new()
    {
        OutputFormat = OutputFormat.List
    };

    /// <summary>
    /// Validates a configuration schema and its default configuration.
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
                SchemaPath);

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
                SchemaJsonPath);

            return new ConfigurationValidationResult(diagnostics);
        }

        if (!TryBuildSchema(schema.JsonSchema, out var jsonSchema, out var schemaError))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidConfigurationSchema,
                schemaError,
                pluginId,
                capabilityId,
                SchemaJsonPath);

            return new ConfigurationValidationResult(diagnostics);
        }

        if (string.IsNullOrWhiteSpace(schema.DefaultConfiguration))
        {
            return new ConfigurationValidationResult(diagnostics);
        }

        if (!TryParseObject(schema.DefaultConfiguration, out var defaultRoot))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidConfigurationDefault,
                "The default configuration must be valid JSON with an object root.",
                pluginId,
                capabilityId,
                SchemaDefaultPath);

            return new ConfigurationValidationResult(diagnostics);
        }

        if (!TryEvaluate(jsonSchema, defaultRoot, out var defaultResult))
        {
            Add(
                diagnostics,
                PluginDiagnosticCodes.InvalidConfigurationSchema,
                "The configuration schema could not be evaluated.",
                pluginId,
                capabilityId,
                SchemaJsonPath);

            return new ConfigurationValidationResult(diagnostics);
        }

        if (!defaultResult.IsValid)
        {
            diagnostics.AddRange(CreateEvaluationDiagnostics(
                defaultResult,
                PluginDiagnosticCodes.InvalidConfigurationDefault,
                SchemaDefaultPath,
                "Default configuration",
                pluginId,
                capabilityId));
        }

        return new ConfigurationValidationResult(diagnostics);
    }

    /// <summary>
    /// Validates an effective configuration value against a schema.
    /// </summary>
    /// <param name="schema">The schema to validate against.</param>
    /// <param name="configuration">The effective configuration, or <see langword="null"/> or empty for <c>{}</c>.</param>
    /// <param name="expectedScope">The scope the host requested, when known.</param>
    /// <param name="pluginId">The Plugin identity when known.</param>
    /// <param name="capabilityId">The Capability identity when known.</param>
    /// <param name="configurationPath">The diagnostic path prefix for the configuration document.</param>
    /// <returns>The validation result.</returns>
    public static ConfigurationValidationResult ValidateConfiguration(
        ConfigurationSchema? schema,
        ConfigurationDocument? configuration,
        ConfigurationScope? expectedScope = null,
        PluginId? pluginId = null,
        CapabilityId? capabilityId = null,
        string configurationPath = "configuration")
    {
        var schemaResult = Validate(schema, expectedScope, pluginId, capabilityId);
        if (!schemaResult.IsValid || schema is null)
        {
            return schemaResult;
        }

        if (!TryBuildSchema(schema.JsonSchema!, out var jsonSchema, out _))
        {
            return schemaResult;
        }

        var instance = configuration?.Root ?? EmptyConfiguration;
        if (!TryEvaluate(jsonSchema, instance, out var evaluation))
        {
            return new ConfigurationValidationResult(new[]
            {
                CreateDiagnostic(
                    PluginDiagnosticCodes.InvalidConfigurationSchema,
                    "The configuration schema could not be evaluated.",
                    pluginId,
                    capabilityId,
                    SchemaJsonPath)
            });
        }

        if (evaluation.IsValid)
        {
            return ConfigurationValidationResult.Valid;
        }

        return new ConfigurationValidationResult(CreateEvaluationDiagnostics(
            evaluation,
            PluginDiagnosticCodes.InvalidConfigurationValue,
            configurationPath,
            "Configuration",
            pluginId,
            capabilityId));
    }

    private static IReadOnlyList<PluginDiagnostic> CreateEvaluationDiagnostics(
        EvaluationResults results,
        string code,
        string pathPrefix,
        string subject,
        PluginId? pluginId,
        CapabilityId? capabilityId)
    {
        var diagnostics = new List<PluginDiagnostic>();
        Collect(results, code, pathPrefix, subject, pluginId, capabilityId, diagnostics);

        if (diagnostics.Count == 0 && !results.IsValid && FindFirstError(results) is { } firstError)
        {
            AddEvaluationDiagnostic(
                firstError.Pointer,
                firstError.Keyword,
                code,
                pathPrefix,
                subject,
                pluginId,
                capabilityId,
                diagnostics);
        }

        return diagnostics
            .Distinct()
            .OrderBy(diagnostic => diagnostic.Path, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.Message, StringComparer.Ordinal)
            .ToArray();
    }

    private static void Collect(
        EvaluationResults result,
        string code,
        string pathPrefix,
        string subject,
        PluginId? pluginId,
        CapabilityId? capabilityId,
        List<PluginDiagnostic> diagnostics)
    {
        if (result.Details is { Count: > 0 })
        {
            foreach (var detail in result.Details)
            {
                Collect(detail, code, pathPrefix, subject, pluginId, capabilityId, diagnostics);
            }
        }

        if (result.Errors is { Count: > 0 })
        {
            foreach (var error in result.Errors)
            {
                var hasExplicitKeyword = !string.IsNullOrEmpty(error.Key);
                var keyword = hasExplicitKeyword
                    ? error.Key
                    : GetKeywordFromSchemaLocation(result.SchemaLocation);

                if (keyword is null || (hasExplicitKeyword && IsApplicatorKeyword(keyword)))
                {
                    continue;
                }

                AddEvaluationDiagnostics(
                    result,
                    keyword,
                    code,
                    pathPrefix,
                    subject,
                    pluginId,
                    capabilityId,
                    diagnostics);
            }

            return;
        }

        if (!result.IsValid && result.Details is not { Count: > 0 })
        {
            var keyword = GetKeywordFromSchemaLocation(result.SchemaLocation);
            if (keyword is null)
            {
                return;
            }

            AddEvaluationDiagnostic(
                result.InstanceLocation.ToString(),
                keyword,
                code,
                pathPrefix,
                subject,
                pluginId,
                capabilityId,
                diagnostics);
        }
    }

    private static void AddEvaluationDiagnostics(
        EvaluationResults result,
        string keyword,
        string code,
        string pathPrefix,
        string subject,
        PluginId? pluginId,
        CapabilityId? capabilityId,
        List<PluginDiagnostic> diagnostics)
    {
        if (string.Equals(keyword, "required", StringComparison.Ordinal))
        {
            var requiredMessage = result.Errors is not null &&
                result.Errors.TryGetValue("required", out var message)
                ? message
                : null;
            var missing = ExtractQuotedNames(requiredMessage);
            if (missing.Count > 0)
            {
                foreach (var propertyName in missing)
                {
                    diagnostics.Add(CreateDiagnostic(
                        code,
                        $"{subject} is missing required property '{propertyName}'.",
                        pluginId,
                        capabilityId,
                        AppendPointer(pathPrefix, propertyName)));
                }

                return;
            }
        }

        AddEvaluationDiagnostic(
            result.InstanceLocation.ToString(),
            keyword,
            code,
            pathPrefix,
            subject,
            pluginId,
            capabilityId,
            diagnostics);
    }

    private static void AddEvaluationDiagnostic(
        string instancePointer,
        string keyword,
        string code,
        string pathPrefix,
        string subject,
        PluginId? pluginId,
        CapabilityId? capabilityId,
        List<PluginDiagnostic> diagnostics)
    {
        var path = string.IsNullOrEmpty(instancePointer)
            ? pathPrefix
            : pathPrefix + instancePointer;

        var message = string.Equals(keyword, "additionalProperties", StringComparison.Ordinal)
            ? $"{subject} at '{path}' is not allowed by the schema (additionalProperties)."
            : string.IsNullOrEmpty(instancePointer)
                ? $"{subject} does not satisfy the '{keyword}' constraint."
                : $"{subject} at '{path}' does not satisfy the '{keyword}' constraint.";

        diagnostics.Add(CreateDiagnostic(code, message, pluginId, capabilityId, path));
    }

    private static PluginDiagnostic CreateDiagnostic(
        string code,
        string message,
        PluginId? pluginId,
        CapabilityId? capabilityId,
        string path) =>
        new(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.ConfigurationValidation,
            message,
            pluginId,
            capabilityId,
            path);

    private static bool TryEvaluate(
        JsonSchemaDocument schema,
        JsonElement instance,
        out EvaluationResults results)
    {
        try
        {
            results = schema.Evaluate(instance, EvaluationOptions);
            return true;
        }
        catch (Exception exception) when (exception is JsonSchemaException or JsonException or
            ArgumentException or InvalidOperationException)
        {
            results = null!;
            return false;
        }
    }

    private static bool TryBuildSchema(
        string json,
        out JsonSchemaDocument schema,
        out string error)
    {
        schema = null!;
        error = string.Empty;

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;

            if (!IsSchemaRoot(root))
            {
                error = "The configuration schema must be valid JSON with an object or boolean root.";
                return false;
            }

            schema = JsonSchemaDocument.FromText(
                json,
                new BuildOptions { SchemaRegistry = new SchemaRegistry() });

            var metaSchemaResult = MetaSchemas.Draft202012.Evaluate(root, EvaluationOptions);
            if (!metaSchemaResult.IsValid)
            {
                error = "The configuration schema does not conform to JSON Schema draft 2020-12.";
                return false;
            }

            return true;
        }
        catch (JsonException)
        {
            error = "The configuration schema must be valid JSON with an object or boolean root.";
            return false;
        }
        catch (JsonSchemaException exception)
        {
            error = $"The configuration schema is not valid: {exception.Message}";
            return false;
        }
        catch (ArgumentException exception)
        {
            error = $"The configuration schema is not valid: {exception.Message}";
            return false;
        }
    }

    private static bool TryParseObject(string json, out JsonElement root)
    {
        root = default;

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            root = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsSchemaRoot(JsonElement root) =>
        root.ValueKind is JsonValueKind.Object or JsonValueKind.True or JsonValueKind.False;

    private static bool IsApplicatorKeyword(string keyword) =>
        keyword is "properties" or "patternProperties" or "additionalProperties" or
            "items" or "prefixItems" or "contains" or "allOf" or "anyOf" or "oneOf" or
            "not" or "if" or "then" or "else" or "dependentSchemas" or "propertyNames" or
            "unevaluatedProperties" or "unevaluatedItems";

    private static IReadOnlyList<string> ExtractQuotedNames(string? message)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return Array.Empty<string>();
        }

        var names = new List<string>();
        var start = -1;

        for (var index = 0; index < message.Length; index++)
        {
            if (message[index] != '"')
            {
                continue;
            }

            if (start < 0)
            {
                start = index + 1;
                continue;
            }

            names.Add(message[start..index]);
            start = -1;
        }

        return names;
    }

    private static (string Pointer, string Keyword)? FindFirstError(EvaluationResults result)
    {
        if (result.Errors is { Count: > 0 })
        {
            var error = result.Errors.First();
            var keyword = string.IsNullOrEmpty(error.Key)
                ? GetKeywordFromSchemaLocation(result.SchemaLocation) ?? "schema"
                : error.Key;

            return (result.InstanceLocation.ToString(), keyword);
        }

        if (result.Details is not null)
        {
            foreach (var detail in result.Details)
            {
                if (FindFirstError(detail) is { } found)
                {
                    return found;
                }
            }
        }

        return !result.IsValid
            ? (result.InstanceLocation.ToString(), GetKeywordFromSchemaLocation(result.SchemaLocation) ?? "schema")
            : null;
    }

    private static string? GetKeywordFromSchemaLocation(Uri schemaLocation)
    {
        var fragment = schemaLocation.Fragment;
        if (string.IsNullOrEmpty(fragment))
        {
            return null;
        }

        var segments = fragment.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries);
        return segments.Length > 0 && KnownKeywords.Contains(segments[^1])
            ? segments[^1]
            : null;
    }

    private static string AppendPointer(string pathPrefix, string propertyName) =>
        $"{pathPrefix}/{propertyName.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal)}";

    private static JsonElement CreateEmptyConfiguration()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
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
