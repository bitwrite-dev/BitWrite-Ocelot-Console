using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationValueValidatorTests
{
    [Fact]
    public void ValidateConfiguration_AcceptsValidConfiguration()
    {
        var result = ValidateStrict("""{"limit":10,"period":"Minute"}""");

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void ValidateConfiguration_RejectsWrongTypeWithPath()
    {
        var result = ValidateStrict("""{"limit":"secret","period":"Minute"}""");

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationValue &&
            diagnostic.Path == "configuration/limit" &&
            diagnostic.Stage == DiagnosticStage.ConfigurationValidation);
        result.Diagnostics.Should().OnlyContain(diagnostic => !diagnostic.Message.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateConfiguration_RejectsMissingRequiredPropertiesWithPaths()
    {
        var result = ValidateStrict("{}");

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Select(diagnostic => diagnostic.Path)
            .Should().BeEquivalentTo("configuration/limit", "configuration/period");
    }

    [Fact]
    public void ValidateConfiguration_RejectsExtraPropertyWhenSchemaDisallowsIt()
    {
        var result = ValidateStrict("""{"limit":10,"period":"Minute","extra":true}""");

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Path == "configuration/extra" &&
            diagnostic.Message.Contains("additionalProperties", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateConfiguration_AllowsExtraPropertyWhenSchemaDoesNotDisallowIt()
    {
        var schema = TestData.CreateSchema() with
        {
            JsonSchema = """
                {
                  "type": "object",
                  "properties": {
                    "limit": { "type": "integer", "minimum": 1 }
                  }
                }
                """,
            DefaultConfiguration = """{"limit":100}"""
        };

        var result = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            ConfigurationDocument.FromJson("""{"limit":10,"extra":true}"""),
            ConfigurationScope.Route);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void ValidateConfiguration_RejectsNestedWrongTypeWithPointerPath()
    {
        var schema = CreateSchema("""
            {
              "type": "object",
              "properties": {
                "limits": {
                  "type": "object",
                  "properties": {
                    "perSecond": { "type": "integer", "minimum": 1 }
                  },
                  "required": ["perSecond"],
                  "additionalProperties": false
                }
              },
              "required": ["limits"],
              "additionalProperties": false
            }
            """);

        var result = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            ConfigurationDocument.FromJson("""{"limits":{"perSecond":"fast"}}"""),
            ConfigurationScope.Route);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Path == "configuration/limits/perSecond");
    }

    [Fact]
    public void ValidateConfiguration_ReportsSingleDiagnosticForReferencedSubschema()
    {
        var schema = CreateSchema("""
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "https://example.com/tests/ref-schema.json",
              "type": "object",
              "$defs": {
                "limit": { "type": "integer", "minimum": 1 }
              },
              "properties": {
                "limit": { "$ref": "#/$defs/limit" }
              }
            }
            """);

        var result = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            ConfigurationDocument.FromJson("""{"limit":0}"""),
            ConfigurationScope.Route);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Path == "configuration/limit" &&
            diagnostic.Message.Contains("minimum", StringComparison.Ordinal));
    }

    [Fact]
    public void ValidateConfiguration_AttachesPluginAndCapabilityIdentity()
    {
        var result = ConfigurationSchemaValidator.ValidateConfiguration(
            CreateSchema(TestData.CreateSchema().JsonSchema!),
            ConfigurationDocument.FromJson("""{"limit":0}"""),
            ConfigurationScope.Route,
            TestData.PluginId,
            TestData.CapabilityId);

        var diagnostic = result.Diagnostics.Should().ContainSingle().Subject;
        diagnostic.PluginId.Should().Be(TestData.PluginId);
        diagnostic.CapabilityId.Should().Be(TestData.CapabilityId);
        diagnostic.Path.Should().Be("configuration/limit");
    }

    [Fact]
    public void Validate_AllowsRepeatedValidationOfSchemaWithId()
    {
        var schema = CreateSchema(
            """
            {
              "$schema": "https://json-schema.org/draft/2020-12/schema",
              "$id": "https://example.com/tests/plugin-schema.json",
              "type": "object",
              "properties": { "limit": { "type": "integer" } }
            }
            """,
            """{"limit":1}""");

        var first = ConfigurationSchemaValidator.Validate(schema, ConfigurationScope.Route);
        var second = ConfigurationSchemaValidator.Validate(schema, ConfigurationScope.Route);

        first.IsValid.Should().BeTrue();
        second.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsSemanticallyInvalidSchema()
    {
        var schema = TestData.CreateSchema() with
        {
            JsonSchema = """{"type":"not-a-json-schema-type"}"""
        };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationSchema &&
            diagnostic.Path == "schema.jsonSchema");
    }

    [Fact]
    public void Validate_RejectsUnsupportedSchemaDialect()
    {
        var schema = TestData.CreateSchema() with
        {
            JsonSchema = """
                {
                  "$schema": "https://json-schema.org/draft-07/schema#",
                  "type": "object"
                }
                """
        };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationSchema);
    }

    [Fact]
    public void Validate_RejectsDefaultThatViolatesSchema()
    {
        var schema = CreateSchema(
            TestData.CreateSchema().JsonSchema!,
            """{"limit":0,"period":"Minute"}""");

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationDefault &&
            diagnostic.Path == "schema.defaultConfiguration/limit");
    }

    private static ConfigurationValidationResult ValidateStrict(string configuration) =>
        ConfigurationSchemaValidator.ValidateConfiguration(
            CreateSchema("""
                {
                  "type": "object",
                  "properties": {
                    "limit": { "type": "integer", "minimum": 1 },
                    "period": { "type": "string", "enum": ["Second", "Minute", "Hour", "Day"] }
                  },
                  "required": ["limit", "period"],
                  "additionalProperties": false
                }
                """),
            ConfigurationDocument.FromJson(configuration),
            ConfigurationScope.Route);

    private static ConfigurationSchema CreateSchema(string jsonSchema, string? defaultConfiguration = null) =>
        new()
        {
            Scope = ConfigurationScope.Route,
            SchemaVersion = "1.0.0",
            JsonSchema = jsonSchema,
            DefaultConfiguration = defaultConfiguration
        };
}
