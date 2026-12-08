using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class RuntimePluginServiceCollectionExtensionsTests
{
    [Fact]
    public void AddBitWritePlugin_RejectsNullServices()
    {
        var act = () => RuntimePluginServiceCollectionExtensions.AddBitWritePlugin<TestRuntimePlugin>(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void AddBitWritePlugin_ReturnsSameServiceCollectionInstance()
    {
        var services = new ServiceCollection();

        var result = services.AddBitWritePlugin<TestRuntimePlugin>();

        result.Should().BeSameAs(services);
    }

    [Fact]
    public void AddBitWritePlugin_RegistersPluginAndResolvableCatalog()
    {
        var services = new ServiceCollection();
        services.AddBitWritePlugin<TestRuntimePlugin>();

        using var provider = services.BuildServiceProvider();

        provider.GetServices<IRuntimePlugin>()
            .Should().ContainSingle()
            .Which.Should().BeOfType<TestRuntimePlugin>();

        var catalog = provider.GetRequiredService<IRuntimePluginCatalog>();
        catalog.Manifests.Should().ContainSingle()
            .Which.Id.Should().Be("com.example.test-plugin");
        catalog.TryGetCapability(
                PluginId.Create("com.example.test-plugin"),
                CapabilityId.Create("com.example.test-plugin.cap"),
                out var capability)
            .Should().BeTrue();
        capability.Should().NotBeNull();
    }

    [Fact]
    public void AddBitWriteGateway_RegistersEmptyCatalogWhenNoPluginsRegistered()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration);

        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<IRuntimePluginCatalog>();
        catalog.Manifests.Should().BeEmpty();
        catalog.Should().BeOfType<RuntimePluginCatalog>().Which.Packages.Should().BeEmpty();
    }

    [Fact]
    public void AddBitWriteGateway_CanChainExplicitPluginRegistration()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        var result = services
            .AddBitWriteGateway(configuration)
            .AddBitWritePlugin<TestRuntimePlugin>();

        result.Should().BeSameAs(services);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IRuntimePluginCatalog>()
            .Manifests.Should().ContainSingle()
            .Which.Id.Should().Be("com.example.test-plugin");
    }

    [Fact]
    public void AddBitWritePlugin_CatalogOrderIsIndependentOfRegistrationOrder()
    {
        var firstOrder = new ServiceCollection();
        firstOrder.AddBitWritePlugin<ZuluRuntimePlugin>();
        firstOrder.AddBitWritePlugin<AlphaRuntimePlugin>();

        var secondOrder = new ServiceCollection();
        secondOrder.AddBitWritePlugin<AlphaRuntimePlugin>();
        secondOrder.AddBitWritePlugin<ZuluRuntimePlugin>();

        var firstCatalog = ResolveCatalog(firstOrder);
        var secondCatalog = ResolveCatalog(secondOrder);

        string[] expected = ["com.example.alpha-plugin", "com.example.zulu-plugin"];
        firstCatalog.Manifests.Select(manifest => manifest.Id!).Should().Equal(expected);
        secondCatalog.Manifests.Select(manifest => manifest.Id!).Should().Equal(expected);
    }

    [Fact]
    public void AddBitWritePlugin_BeforeAddBitWriteGateway_StillContributesToCatalog()
    {
        // Plugin registrations that precede AddBitWriteGateway must not be lost
        // when the gateway later installs the shared catalog factory.
        var services = new ServiceCollection();
        services.AddBitWritePlugin<AlphaRuntimePlugin>();
        services.AddBitWritePlugin<ZuluRuntimePlugin>();
        var configuration = new ConfigurationBuilder().Build();
        services.AddBitWriteGateway(configuration);

        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<IRuntimePluginCatalog>();

        string[] expected = ["com.example.alpha-plugin", "com.example.zulu-plugin"];
        catalog.Manifests.Select(manifest => manifest.Id!).Should().Equal(expected);
    }

    [Fact]
    public void AddBitWriteGateway_RepeatedInvocations_ProduceCorrectCatalog()
    {
        // The catalog factory is installed with TryAdd, so repeated gateway
        // registration must neither duplicate nor replace it.
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        services.AddBitWriteGateway(configuration);
        services.AddBitWriteGateway(configuration);
        services.AddBitWritePlugin<TestRuntimePlugin>();
        services.AddBitWritePlugin<AlphaRuntimePlugin>();

        services.Count(descriptor =>
            descriptor.ServiceType == typeof(IRuntimePluginCatalog)).Should().Be(1);

        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<IRuntimePluginCatalog>();

        string[] expected = ["com.example.alpha-plugin", "com.example.test-plugin"];
        catalog.Manifests.Select(manifest => manifest.Id!).Should().Equal(expected);
    }

    [Fact]
    public void AddBitWriteGateway_ResolvingCatalogTwice_ReturnsSameInstance()
    {
        // The catalog is a singleton: the factory runs once, after all
        // registrations, and later resolutions reuse the same snapshot.
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        services.AddBitWriteGateway(configuration);
        services.AddBitWritePlugin<TestRuntimePlugin>();

        using var provider = services.BuildServiceProvider();

        var first = provider.GetRequiredService<IRuntimePluginCatalog>();
        var second = provider.GetRequiredService<IRuntimePluginCatalog>();

        second.Should().BeSameAs(first);
        first.Manifests.Should().ContainSingle()
            .Which.Id.Should().Be("com.example.test-plugin");
    }

    [Fact]
    public void AddBitWritePlugin_DuplicateRegistrationFailsWhenCatalogResolves()
    {
        var services = new ServiceCollection();
        services.AddBitWritePlugin<TestRuntimePlugin>();
        services.AddBitWritePlugin<TestRuntimePlugin>();

        using var provider = services.BuildServiceProvider();

        // DI must not hide the duplicate: both descriptors resolve, and the
        // catalog reports the conflict explicitly instead of silently keeping
        // one registration.
        provider.GetServices<IRuntimePlugin>().Should().HaveCount(2);

        var act = () => provider.GetRequiredService<IRuntimePluginCatalog>();

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.DuplicatePluginId &&
            diagnostic.Stage == DiagnosticStage.Registration);
        exception.Message.Should().Contain("com.example.test-plugin");
    }

    [Fact]
    public void AddBitWritePlugin_DoesNotDiscoverOtherAssemblies()
    {
        // Only explicitly registered types appear in the catalog; no ambient
        // assembly scanning occurs when the catalog is resolved.
        var services = new ServiceCollection();
        services.AddBitWritePlugin<TestRuntimePlugin>();

        using var provider = services.BuildServiceProvider();
        var catalog = provider.GetRequiredService<IRuntimePluginCatalog>();

        catalog.Manifests.Should().ContainSingle();
        catalog.Manifests.Should().NotContain(manifest => manifest.Id == "com.example.alpha-plugin");
        catalog.Manifests.Should().NotContain(manifest => manifest.Id == "com.example.zulu-plugin");
    }

    private static IRuntimePluginCatalog ResolveCatalog(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IRuntimePluginCatalog>();
    }

    private static PluginManifest CreateManifest(string pluginId) => new()
    {
        ManifestVersion = "1.0",
        Id = pluginId,
        Name = pluginId,
        Version = "1.0.0",
        Publisher = "BitWrite Tests",
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
        Capabilities =
        [
            new PluginCapabilityDescriptor
            {
                Id = $"{pluginId}.cap",
                Name = $"{pluginId}.cap",
                Type = CapabilityType.DelegatingHandler,
                Host = PluginHost.GatewayRuntime,
                ContractVersion = "1.0.0",
                ConfigurationRequirement = ConfigurationRequirement.None,
                ExecutionScope = ExecutionScope.Request,
            },
        ],
    };

    private static IReadOnlyList<IRuntimeCapability> CreateCapabilities(string pluginId) =>
        [new TestRuntimeCapability($"{pluginId}.cap")];

    private sealed class TestRuntimePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = CreateManifest("com.example.test-plugin");

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            CreateCapabilities("com.example.test-plugin");
    }

    private sealed class AlphaRuntimePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = CreateManifest("com.example.alpha-plugin");

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            CreateCapabilities("com.example.alpha-plugin");
    }

    private sealed class ZuluRuntimePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = CreateManifest("com.example.zulu-plugin");

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            CreateCapabilities("com.example.zulu-plugin");
    }

    private sealed class TestRuntimeCapability(string capabilityId) : IRuntimeCapability
    {
        public CapabilityId Id { get; } = CapabilityId.Create(capabilityId);

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
