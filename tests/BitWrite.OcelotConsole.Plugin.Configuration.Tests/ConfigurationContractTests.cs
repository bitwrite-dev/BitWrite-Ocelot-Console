using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationContractTests
{
    [Fact]
    public async Task ThirdPartyPlugin_CanImplementConfigurationContracts()
    {
        IConfigurationPlugin plugin = new SampleConfigurationPlugin();
        plugin.Manifest.Id.Should().Be(TestData.PluginId.Value);
        plugin.GetSchema(ConfigurationScope.Route).Should().NotBeNull();
        plugin.GetSchema(ConfigurationScope.Gateway).Should().BeNull();

        var result = await plugin.ContributeAsync(
            TestData.CreateContext(),
            CancellationToken.None);

        result.Succeeded.Should().BeTrue();
        result.Contributions.Should().ContainSingle();
        result.Contributions[0].Key.Value.Should().Be("rate-limiting");
    }

    [Fact]
    public void ValidationResult_ExposesValidAndInvalidStates()
    {
        ConfigurationValidationResult.Valid.IsValid.Should().BeTrue();
        ConfigurationValidationResult.Valid.Diagnostics.Should().BeEmpty();

        var invalid = new ConfigurationValidationResult(
            [TestData.CreateDiagnostic()]);

        invalid.IsValid.Should().BeFalse();
    }

    private sealed class SampleConfigurationPlugin : IConfigurationPlugin
    {
        public PluginManifest Manifest { get; } = new()
        {
            Id = TestData.PluginId.Value,
            Name = "Sample Configuration Plugin",
        };

        public ConfigurationSchema? GetSchema(ConfigurationScope scope) =>
            scope == ConfigurationScope.Route ? TestData.CreateSchema() : null;

        public ValueTask<ConfigurationContributionResult> ContributeAsync(
            ConfigurationContributionContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(ConfigurationContributionResult.Success(
                TestData.CreateContribution()));
    }
}
