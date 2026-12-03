using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationSchemaValidatorTests
{
    [Fact]
    public void Validate_ReturnsValidForCompleteSchema()
    {
        var result = ConfigurationSchemaValidator.Validate(
            TestData.CreateSchema(),
            ConfigurationScope.Route,
            TestData.PluginId,
            TestData.CapabilityId);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Validate_RejectsNullSchema()
    {
        var result = ConfigurationSchemaValidator.Validate(null);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingConfigurationSchema &&
                          diagnostic.Path == "schema");
    }

    [Fact]
    public void Validate_RejectsUnspecifiedScope()
    {
        var schema = TestData.CreateSchema() with { Scope = ConfigurationScope.Unspecified };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationSchemaScope &&
                          diagnostic.Path == "schema.scope");
    }

    [Fact]
    public void Validate_RejectsUndefinedScope()
    {
        var schema = TestData.CreateSchema() with { Scope = (ConfigurationScope)999 };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationSchemaScope);
    }

    [Fact]
    public void Validate_RejectsScopeMismatch()
    {
        var result = ConfigurationSchemaValidator.Validate(
            TestData.CreateSchema(),
            ConfigurationScope.Gateway);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.ConfigurationSchemaScopeMismatch &&
                          diagnostic.Path == "schema.scope");
    }

    [Fact]
    public void Validate_RejectsMissingSchemaVersion()
    {
        var schema = TestData.CreateSchema() with { SchemaVersion = " " };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingConfigurationSchemaVersion &&
                          diagnostic.Path == "schema.version");
    }

    [Fact]
    public void Validate_RejectsMissingJsonSchema()
    {
        var schema = TestData.CreateSchema() with { JsonSchema = null };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingConfigurationSchema &&
                          diagnostic.Path == "schema.jsonSchema");
    }

    [Theory]
    [InlineData("{]")]
    [InlineData("[]")]
    [InlineData("\"schema\"")]
    [InlineData("123")]
    public void Validate_RejectsInvalidJsonSchema(string jsonSchema)
    {
        var schema = TestData.CreateSchema() with { JsonSchema = jsonSchema };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationSchema &&
                          diagnostic.Path == "schema.jsonSchema");
    }

    [Fact]
    public void Validate_AcceptsBooleanJsonSchema()
    {
        var schema = TestData.CreateSchema() with { JsonSchema = "true" };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.IsValid.Should().BeTrue();
    }

    [Theory]
    [InlineData("{]")]
    [InlineData("[]")]
    [InlineData("\"value\"")]
    public void Validate_RejectsInvalidDefaultConfiguration(string defaultConfiguration)
    {
        var schema = TestData.CreateSchema() with { DefaultConfiguration = defaultConfiguration };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationDefault &&
                          diagnostic.Path == "schema.defaultConfiguration");
    }

    [Fact]
    public void Validate_AllowsDefaultConfigurationToBeOmitted()
    {
        var schema = TestData.CreateSchema() with { DefaultConfiguration = null };

        var result = ConfigurationSchemaValidator.Validate(schema);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AttachesPluginCapabilityAndStageToDiagnostics()
    {
        var schema = TestData.CreateSchema() with { SchemaVersion = null };

        var result = ConfigurationSchemaValidator.Validate(
            schema,
            pluginId: TestData.PluginId,
            capabilityId: TestData.CapabilityId);

        result.Diagnostics.Should().ContainSingle();
        var diagnostic = result.Diagnostics[0];
        diagnostic.PluginId.Should().Be(TestData.PluginId);
        diagnostic.CapabilityId.Should().Be(TestData.CapabilityId);
        diagnostic.Stage.Should().Be(DiagnosticStage.ConfigurationValidation);
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
    }
}
