using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationContractTests
{
    [Fact]
    public async Task ThirdPartyPlugin_CanImplementConfigurationContracts()
    {
        IConfigurationPlugin plugin = new SampleConfigurationPlugin();
        plugin.Manifest.Id.Should().Be(TestData.PluginId.Value);
        plugin.ConfigurationCapabilities.Should().ContainSingle();

        var capability = plugin.ConfigurationCapabilities[0];
        capability.Id.Should().Be(TestData.CapabilityId);
        capability.GetSchema(ConfigurationScope.Route).Should().NotBeNull();
        capability.GetSchema(ConfigurationScope.Gateway).Should().BeNull();

        var result = await capability.ContributeAsync(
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

        public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; } =
            [new SampleConfigurationCapability()];
    }

    private sealed class SampleConfigurationCapability : IConfigurationCapability
    {
        public CapabilityId Id => TestData.CapabilityId;

        public ConfigurationSchema? GetSchema(ConfigurationScope scope) =>
            scope == ConfigurationScope.Route ? TestData.CreateSchema() : null;

        public ValueTask<ConfigurationContributionResult> ContributeAsync(
            ConfigurationContributionContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(ConfigurationContributionResult.Success(
                TestData.CreateContribution()));
    }
}
