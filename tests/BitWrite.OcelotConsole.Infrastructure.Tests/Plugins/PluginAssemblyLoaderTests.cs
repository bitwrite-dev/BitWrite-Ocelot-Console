using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;
using BitWrite.OcelotConsole.Plugin.RateLimiting;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public class PluginAssemblyLoaderTests
{
    [Fact]
    public void DiscoverFromAssembly_DiscoversRateLimitingPlugin()
    {
        var loader = new ConfigurationPluginAssemblyLoader();

        var discovery = loader.DiscoverFromAssembly(typeof(RateLimitingPlugin).Assembly.Location);

        var discovered = discovery.Plugins.Should().ContainSingle().Subject;
        discovered.Plugin.Should().NotBeNull();
        var manifest = discovered.Manifest!;
        manifest.Id.Should().Be(RateLimitingPlugin.PluginId);
        manifest.Name.Should().Be("Rate Limiting");
        manifest.Version.Should().Be("1.0.0");
        PluginCategoryResolver.Resolve(manifest).Should().Be(PluginCategory.Configuration);

        var capability = manifest.Capabilities.Should().ContainSingle().Subject;
        capability.Id.Should().Be(RateLimitingPlugin.CapabilityKey);
        capability.Type.Should().Be(CapabilityType.ConfigurationContribution);
        capability.Host.Should().Be(PluginHost.ControlPlane);
        capability.ConfigurationRequirement.Should().Be(ConfigurationRequirement.Optional);
        capability.SupportedConfigurationScopes.Should().Equal(ConfigurationScope.Route);
    }

    [Fact]
    public void RateLimitingSchema_ValidatesDefaultsAndRejectsUnknownProperties()
    {
        var plugin = new RateLimitingPlugin();
        var capability = plugin.ConfigurationCapabilities.Single();
        var schema = capability.GetSchema(ConfigurationScope.Route);
        var pluginId = PluginId.Create(RateLimitingPlugin.PluginId);

        schema.Should().NotBeNull();
        schema!.JsonSchema.Should().NotContain("clientIdHeader");
        schema.JsonSchema.Should().NotContain("whitelist");

        ConfigurationSchemaValidator.Validate(schema, ConfigurationScope.Route, pluginId, capability.Id)
            .IsValid.Should().BeTrue();

        ConfigurationSchemaValidator.ValidateConfiguration(
                schema,
                ConfigurationDocument.FromJson("""{"limit":9,"period":"Minute"}"""),
                ConfigurationScope.Route,
                pluginId,
                capability.Id)
            .IsValid.Should().BeTrue();

        var invalid = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            ConfigurationDocument.FromJson("""{"limit":9,"period":"Minute","clientIdHeader":"X"}"""),
            ConfigurationScope.Route,
            pluginId,
            capability.Id);

        invalid.IsValid.Should().BeFalse();
        invalid.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Path == "configuration/clientIdHeader");
    }

    [Fact]
    public async Task ContributeAsync_WithValidConfiguration_ContributesRateLimitOptions()
    {
        var result = await ContributeAsync("""{"limit":9,"period":"Minute"}""");

        result.Succeeded.Should().BeTrue();
        var contribution = result.Contributions.Should().ContainSingle().Subject;
        contribution.Key.Value.Should().Be(RateLimitingPlugin.ContributionKey);
        contribution.Value.GetProperty("limit").GetInt32().Should().Be(9);
        contribution.Value.GetProperty("period").GetString().Should().Be("Minute");
    }

    [Fact]
    public async Task ContributeAsync_WithoutConfiguration_ContributesNothing()
    {
        var result = await ContributeAsync(null);

        result.Succeeded.Should().BeTrue();
        result.Contributions.Should().BeEmpty();
    }

    [Fact]
    public async Task ContributeAsync_WithInvalidConfiguration_Fails()
    {
        var result = await ContributeAsync("\"not-an-object\"");

        result.Succeeded.Should().BeFalse();
        result.Diagnostics.Should().Contain(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [InlineData("""{"limit":0,"period":"Minute"}""", "configuration/limit")]
    [InlineData("""{"limit":10,"period":"Year"}""", "configuration/period")]
    [InlineData("""{"limit":10}""", "configuration/period")]
    [InlineData("null", "configuration")]
    public async Task ContributeAsync_WithInvalidSettings_Fails(string configuration, string path)
    {
        var result = await ContributeAsync(configuration);

        result.Succeeded.Should().BeFalse();
        result.Contributions.Should().BeEmpty();
        result.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationContributionValue &&
            diagnostic.Path == path);
    }

    private static async Task<ConfigurationContributionResult> ContributeAsync(string? configuration)
    {
        var plugin = new RateLimitingPlugin();
        var capability = plugin.ConfigurationCapabilities.Single();
        var context = new ConfigurationContributionContext(
            PluginId.Create(RateLimitingPlugin.PluginId),
            capability.Id,
            ConfigurationTarget.ForRoute("route-1"),
            ConfigurationDocument.FromJson(configuration));

        return await capability.ContributeAsync(context, CancellationToken.None);
    }
}
