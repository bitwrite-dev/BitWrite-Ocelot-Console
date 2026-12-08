using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class CapabilityDependencyValidatorTests
{
    private const string ConsumerPluginId = "com.example.consumer";
    private const string ConsumerCapabilityId = "com.example.consumer.rate-limiting";
    private const string ProviderPluginId = "com.example.provider";
    private const string ProviderCapabilityId = "com.example.provider.consumer-context";
    private const string AuditPluginId = "com.example.audit";
    private const string AuditCapabilityId = "com.example.audit.logging";

    [Fact]
    public void Validate_OrdersProvidersBeforeConsumers()
    {
        var consumer = CreateManifest(
            ConsumerPluginId,
            CreateCapability(
                ConsumerCapabilityId,
                dependencies: [CreateDependency(ProviderPluginId, ProviderCapabilityId, "1.0.0")]));
        var provider = CreateManifest(
            ProviderPluginId,
            CreateCapability(ProviderCapabilityId, "1.2.0"));

        var result = CapabilityDependencyValidator.Validate([consumer, provider]);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
        result.OrderedCapabilities.Select(capability => capability.CapabilityId.Value)
            .Should()
            .Equal(ProviderCapabilityId, ConsumerCapabilityId);
    }

    [Fact]
    public void Validate_OrdersIndependentCapabilitiesByStableIdentity()
    {
        var later = CreateManifest(
            "com.example.zeta",
            CreateCapability("com.example.zeta.later"));
        var earlier = CreateManifest(
            "com.example.alpha",
            CreateCapability("com.example.alpha.earlier"));

        var result = CapabilityDependencyValidator.Validate([later, earlier]);

        result.IsValid.Should().BeTrue();
        result.OrderedCapabilities.Select(capability => capability.PluginId.Value)
            .Should()
            .Equal("com.example.alpha", "com.example.zeta");
    }

    [Fact]
    public void Validate_RespectsBeforeAndAfterOrdering()
    {
        const string FirstCapabilityId = "com.example.ordering.first";
        const string ConsumerCapabilityId = "com.example.ordering.consumer";
        const string LastCapabilityId = "com.example.ordering.last";

        var manifest = CreateManifest(
            "com.example.ordering",
            CreateCapability(ConsumerCapabilityId),
            CreateCapability(FirstCapabilityId),
            CreateCapability(LastCapabilityId));

        manifest.Capabilities![0].Ordering = new CapabilityOrdering
        {
            Before = [CreateReference("com.example.ordering", LastCapabilityId)],
            After = [CreateReference("com.example.ordering", FirstCapabilityId)],
        };

        var result = CapabilityDependencyValidator.Validate([manifest]);

        result.IsValid.Should().BeTrue();
        result.OrderedCapabilities.Select(capability => capability.CapabilityId.Value)
            .Should()
            .Equal(FirstCapabilityId, ConsumerCapabilityId, LastCapabilityId);
    }

    [Fact]
    public void Validate_ReportsMissingRequiredDependency()
    {
        var manifest = CreateManifest(
            ConsumerPluginId,
            CreateCapability(
                ConsumerCapabilityId,
                dependencies: [CreateDependency(ProviderPluginId, ProviderCapabilityId)]));

        var result = CapabilityDependencyValidator.Validate([manifest]);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingCapabilityDependency &&
                          diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Validate_ReportsOptionalMissingDependencyAsWarning()
    {
        var manifest = CreateManifest(
            ConsumerPluginId,
            CreateCapability(
                ConsumerCapabilityId,
                dependencies:
                [
                    CreateDependency(
                        ProviderPluginId,
                        ProviderCapabilityId,
                        isOptional: true),
                ]));

        var result = CapabilityDependencyValidator.Validate([manifest]);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.OptionalCapabilityDependencyMissing &&
                          diagnostic.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void Validate_ReportsProviderContractVersionMismatch()
    {
        var consumer = CreateManifest(
            ConsumerPluginId,
            CreateCapability(
                ConsumerCapabilityId,
                dependencies: [CreateDependency(ProviderPluginId, ProviderCapabilityId, "2.0.0")]));
        var provider = CreateManifest(
            ProviderPluginId,
            CreateCapability(ProviderCapabilityId, "1.9.0"));

        var result = CapabilityDependencyValidator.Validate([consumer, provider]);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.CapabilityDependencyVersionMismatch);
    }

    [Fact]
    public void Validate_ReportsOptionalDependencyVersionMismatchAsError()
    {
        var consumer = CreateManifest(
            ConsumerPluginId,
            CreateCapability(
                ConsumerCapabilityId,
                dependencies: [CreateDependency(ProviderPluginId, ProviderCapabilityId, "2.0.0", isOptional: true)]));
        var provider = CreateManifest(
            ProviderPluginId,
            CreateCapability(ProviderCapabilityId, "1.9.0"));

        var result = CapabilityDependencyValidator.Validate([consumer, provider]);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.CapabilityDependencyVersionMismatch &&
                          diagnostic.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void Validate_ReportsDuplicateCapabilityProvider()
    {
        var first = CreateManifest(
            ProviderPluginId,
            CreateCapability(ProviderCapabilityId));
        var second = CreateManifest(
            ProviderPluginId,
            CreateCapability(ProviderCapabilityId));

        var result = CapabilityDependencyValidator.Validate([first, second]);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateCapabilityProvider);
        result.OrderedCapabilities.Should().ContainSingle();
    }

    [Fact]
    public void Validate_ReportsDependencyCycleWithPath()
    {
        var first = CreateManifest(
            "com.example.first",
            CreateCapability(
                "com.example.first.capability",
                dependencies:
                [
                    CreateDependency(
                        "com.example.second",
                        "com.example.second.capability"),
                ]));
        var second = CreateManifest(
            "com.example.second",
            CreateCapability(
                "com.example.second.capability",
                dependencies:
                [
                    CreateDependency(
                        "com.example.first",
                        "com.example.first.capability"),
                ]));

        var result = CapabilityDependencyValidator.Validate([first, second]);

        result.IsValid.Should().BeFalse();
        var cycle = result.Diagnostics.Single(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.CapabilityCompositionCycle);

        cycle.Message.Should().Contain(
            "com.example.first/com.example.first.capability -> " +
            "com.example.second/com.example.second.capability -> " +
            "com.example.first/com.example.first.capability");
    }

    [Fact]
    public void Validate_ReportsOrderingCycle()
    {
        var first = CreateManifest(
            "com.example.first",
            CreateCapability("com.example.first.capability"));
        var second = CreateManifest(
            "com.example.second",
            CreateCapability("com.example.second.capability"));

        first.Capabilities![0].Ordering = new CapabilityOrdering
        {
            Before = [CreateReference("com.example.second", "com.example.second.capability")],
        };
        second.Capabilities![0].Ordering = new CapabilityOrdering
        {
            Before = [CreateReference("com.example.first", "com.example.first.capability")],
        };

        var result = CapabilityDependencyValidator.Validate([first, second]);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.CapabilityCompositionCycle);
    }

    [Fact]
    public void Validate_ReportsMissingOrderingTargetAsWarning()
    {
        var manifest = CreateManifest(
            ConsumerPluginId,
            CreateCapability(
                ConsumerCapabilityId,
                ordering: new CapabilityOrdering
                {
                    After =
                    [
                        CreateReference(
                            AuditPluginId,
                            AuditCapabilityId),
                    ],
                }));

        var result = CapabilityDependencyValidator.Validate([manifest]);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingCapabilityOrderingTarget &&
                          diagnostic.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void Validate_IncludesManifestDiagnostics()
    {
        var manifest = CreateManifest(
            ConsumerPluginId,
            CreateCapability(ConsumerCapabilityId));
        manifest.Name = null;

        var result = CapabilityDependencyValidator.Validate([manifest]);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingPluginName);
    }

    private static PluginManifest CreateManifest(
        string pluginId,
        params PluginCapabilityDescriptor[] capabilities) => new()
        {
            ManifestVersion = "1.0",
            Id = pluginId,
            Name = "Sample Plugin",
            Version = "1.0.0",
            Publisher = "Example",
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["18.0.0"],
            },
            Capabilities = capabilities,
        };

    private static PluginCapabilityDescriptor CreateCapability(
        string capabilityId,
        string contractVersion = "1.0.0",
        IReadOnlyList<CapabilityDependency>? dependencies = null,
        CapabilityOrdering? ordering = null) => new()
        {
            Id = capabilityId,
            Name = capabilityId,
            Type = CapabilityType.Middleware,
            Host = PluginHost.GatewayRuntime,
            ContractVersion = contractVersion,
            ConfigurationRequirement = ConfigurationRequirement.None,
            SupportedConfigurationScopes = [],
            ExecutionScope = ExecutionScope.Request,
            Dependencies = dependencies,
            Ordering = ordering,
        };

    private static CapabilityDependency CreateDependency(
        string pluginId,
        string capabilityId,
        string? minimumContractVersion = null,
        bool isOptional = false) => new()
        {
            Capability = CreateReference(pluginId, capabilityId),
            MinimumContractVersion = minimumContractVersion,
            IsOptional = isOptional,
        };

    private static CapabilityReference CreateReference(string pluginId, string capabilityId) => new()
    {
        PluginId = pluginId,
        CapabilityId = capabilityId,
    };
}
