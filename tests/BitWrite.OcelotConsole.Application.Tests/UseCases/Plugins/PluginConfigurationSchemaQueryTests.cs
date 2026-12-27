using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using Xunit;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public sealed class PluginConfigurationSchemaQueryTests
{
    [Fact]
    public async Task ReturnsValidatedGatewaySchemaForGatewayPlugin()
    {
        var schema = new ConfigurationSchema
        {
            Scope = ConfigurationScope.Gateway,
            SchemaVersion = "1.0",
            JsonSchema = """{"type":"object","properties":{"enabled":{"type":"boolean"}},"additionalProperties":false}""",
            DefaultConfiguration = """{"enabled":true}""",
            ConfigurationRequirement = ConfigurationRequirement.Optional,
        };
        var plugin = new Mock<IConfigurationPlugin>();
        plugin.SetupGet(item => item.Manifest).Returns(new PluginManifest
        {
            Id = "plugin-example",
            Group = PluginGroup.Gateway,
        });
        plugin.Setup(item => item.GetSchema(ConfigurationScope.Gateway)).Returns(schema);
        var catalog = new Mock<IConfigurationPluginCatalog>();
        catalog.Setup(item => item.Find("plugin-example")).Returns(plugin.Object);

        var result = await new GetPluginConfigurationSchemaQueryHandler(catalog.Object)
            .HandleAsync(new GetPluginConfigurationSchemaQuery("plugin-example", ConfigurationScope.Gateway));

        result.PluginId.Should().Be("plugin-example");
        result.Scope.Should().Be(nameof(ConfigurationScope.Gateway));
        result.SchemaVersion.Should().Be("1.0");
        result.DefaultConfiguration.Should().Be("""{"enabled":true}""");
        result.ConfigurationRequirement.Should().Be(nameof(ConfigurationRequirement.Optional));
        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public async Task RejectsServiceRouteScopeForGatewayPlugin()
    {
        var plugin = new Mock<IConfigurationPlugin>();
        plugin.SetupGet(item => item.Manifest).Returns(new PluginManifest
        {
            Id = "plugin-example",
            Group = PluginGroup.Gateway,
        });
        var catalog = new Mock<IConfigurationPluginCatalog>();
        catalog.Setup(item => item.Find("plugin-example")).Returns(plugin.Object);

        var act = () => new GetPluginConfigurationSchemaQueryHandler(catalog.Object)
            .HandleAsync(new GetPluginConfigurationSchemaQuery("plugin-example", ConfigurationScope.Route));

        var error = await act.Should().ThrowAsync<BitWrite.OcelotConsole.Domain.Exceptions.DomainException>();
        error.Which.ErrorCode.Should().Be("PLUGIN_CONFIGURATION_SCOPE_INVALID");
        plugin.Verify(item => item.GetSchema(It.IsAny<ConfigurationScope>()), Times.Never);
    }

    [Fact]
    public async Task ReportsInvalidSchemaInsteadOfPresentingItAsValid()
    {
        var plugin = new Mock<IConfigurationPlugin>();
        plugin.SetupGet(item => item.Manifest).Returns(new PluginManifest
        {
            Id = "plugin-example",
            Group = PluginGroup.Gateway,
        });
        plugin.Setup(item => item.GetSchema(ConfigurationScope.Gateway)).Returns(new ConfigurationSchema
        {
            Scope = ConfigurationScope.Gateway,
            SchemaVersion = "1.0",
            JsonSchema = "{ invalid json",
            ConfigurationRequirement = ConfigurationRequirement.Optional,
        });
        var catalog = new Mock<IConfigurationPluginCatalog>();
        catalog.Setup(item => item.Find("plugin-example")).Returns(plugin.Object);

        var result = await new GetPluginConfigurationSchemaQueryHandler(catalog.Object)
            .HandleAsync(new GetPluginConfigurationSchemaQuery("plugin-example", ConfigurationScope.Gateway));

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().NotBeEmpty();
    }
}
