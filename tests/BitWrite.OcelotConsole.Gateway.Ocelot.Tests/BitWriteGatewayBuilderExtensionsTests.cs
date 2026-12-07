using System.Net.Http;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class BitWriteGatewayBuilderExtensionsTests
{
    [Fact]
    public void AddBitWriteGateway_ExistingCaller_StillRegistersSingleBuilderAndRegistry()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration);

        using var provider = services.BuildServiceProvider();

        services.Count(descriptor => descriptor.ServiceType == typeof(RuntimeExtensionRegistry))
            .Should().Be(1);
        services.Count(descriptor => descriptor.ServiceType == typeof(OcelotBuilderReference))
            .Should().Be(1);
        provider.GetRequiredService<RuntimeExtensionRegistry>()
            .Should().BeSameAs(provider.GetRequiredService<IRuntimeExtensionRegistry>());
    }

    [Fact]
    public void AddBitWriteGateway_WithGlobalHandler_RegistersOcelotGlobalDescriptorsAndRegistryEntry()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        var declaration = RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(GlobalRecordingHandler),
            order: 5);

        services.AddBitWriteGateway(configuration, declaration);

        using var provider = services.BuildServiceProvider();

        services.Should().Contain(descriptor =>
            descriptor.ServiceType == typeof(GlobalRecordingHandler) &&
            descriptor.Lifetime == ServiceLifetime.Transient);
        services.Should().Contain(descriptor =>
            descriptor.ServiceType.Name == "GlobalDelegatingHandler");

        var registry = provider.GetRequiredService<RuntimeExtensionRegistry>();
        registry.DelegatingHandlers.Should().ContainSingle()
            .Which.Should().BeSameAs(declaration);
    }

    [Fact]
    public void AddBitWriteGateway_WithRouteHandler_RegistersOcelotRouteDescriptorAndRegistryEntry()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        var declaration = RuntimeDelegatingHandlerRegistration.ForRoute(
            typeof(RouteRecordingHandler),
            "orders",
            order: 5);

        services.AddBitWriteGateway(configuration, declaration);

        using var provider = services.BuildServiceProvider();

        services.Should().Contain(descriptor =>
            descriptor.ServiceType == typeof(DelegatingHandler) &&
            descriptor.ImplementationType == typeof(RouteRecordingHandler));

        provider.GetRequiredService<RuntimeExtensionRegistry>()
            .DelegatingHandlers.Should().ContainSingle()
            .Which.Should().BeSameAs(declaration);
    }

    [Fact]
    public void AddBitWriteGateway_DuplicateTypeNameDeclarations_AreRejected()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        Action act = () => services.AddBitWriteGateway(
            configuration,
            RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(AmbiguousFirst.DuplicateHandler)),
            RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(AmbiguousSecond.DuplicateHandler)));

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.DuplicateDelegatingHandlerName);
    }

    [Fact]
    public void AddBitWriteGateway_RepeatedCallWithSameHandler_DoesNotRegisterTwice()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        var declaration = RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(GlobalRecordingHandler));

        services.AddBitWriteGateway(configuration, declaration);

        Action act = () => services.AddBitWriteGateway(configuration, declaration);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.DuplicateDelegatingHandlerName);

        services.Count(descriptor =>
            descriptor.ServiceType == typeof(GlobalRecordingHandler)).Should().Be(1);
        services.Count(descriptor => descriptor.ServiceType == typeof(RuntimeExtensionRegistry))
            .Should().Be(1);
    }

    [Fact]
    public void AddBitWriteGateway_RepeatedCall_ReusesSingleBuilder()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration, RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(GlobalRecordingHandler)));
        services.AddBitWriteGateway(configuration, RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(SecondGlobalRecordingHandler)));

        services.Count(descriptor => descriptor.ServiceType == typeof(OcelotBuilderReference))
            .Should().Be(1);
        services.Count(descriptor => descriptor.ServiceType == typeof(RuntimeExtensionRegistry))
            .Should().Be(1);
    }

    [Fact]
    public void AddBitWriteGateway_DifferentConfigurationInstance_IsRejected()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        var otherConfiguration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration);

        Action act = () => services.AddBitWriteGateway(otherConfiguration);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddBitWriteGateway_PluginRegisteredBefore_UsesSingleSharedRegistry()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWritePlugin<RegistrationOrderPlugin>();
        services.AddBitWriteGateway(configuration, RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(GlobalRecordingHandler)));

        AssertSingleSharedRegistry(services);
    }

    [Fact]
    public void AddBitWriteGateway_PluginRegisteredAfter_UsesSingleSharedRegistry()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration, RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(GlobalRecordingHandler)));
        services.AddBitWritePlugin<RegistrationOrderPlugin>();

        AssertSingleSharedRegistry(services);
    }

    [Fact]
    public void AddBitWriteGateway_NullDeclaration_IsRejected()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        Action act = () => services.AddBitWriteGateway(
            configuration,
            (RuntimeDelegatingHandlerRegistration)null!);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.InvalidDelegatingHandler);
    }

    private static void AssertSingleSharedRegistry(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();

        services.Count(descriptor => descriptor.ServiceType == typeof(RuntimeExtensionRegistry))
            .Should().Be(1);

        var registry = provider.GetRequiredService<RuntimeExtensionRegistry>();
        registry.Should().BeSameAs(provider.GetRequiredService<IRuntimeExtensionRegistry>());
        registry.DelegatingHandlers.Should().ContainSingle();
        provider.GetRequiredService<RuntimePluginLifecycle>().Should().NotBeNull();
    }

    private sealed class GlobalRecordingHandler : DelegatingHandler
    {
    }

    private sealed class SecondGlobalRecordingHandler : DelegatingHandler
    {
    }

    private sealed class RouteRecordingHandler : DelegatingHandler
    {
    }

    private static class AmbiguousFirst
    {
        internal sealed class DuplicateHandler : DelegatingHandler
        {
        }
    }

    private static class AmbiguousSecond
    {
        internal sealed class DuplicateHandler : DelegatingHandler
        {
        }
    }

    private sealed class RegistrationOrderPlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = new()
        {
            ManifestVersion = "1.0",
            Id = "com.example.registration-order-plugin",
            Name = "Registration order plugin",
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
                    Id = "com.example.registration-order-plugin.cap",
                    Name = "Registration order capability",
                    Type = CapabilityType.HostedService,
                    Host = PluginHost.GatewayRuntime,
                    ContractVersion = "1.0.0",
                    ConfigurationRequirement = ConfigurationRequirement.None,
                    ExecutionScope = ExecutionScope.Background,
                },
            ],
        };

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            [new RegistrationOrderCapability()];
    }

    private sealed class RegistrationOrderCapability : IRuntimeCapability
    {
        public CapabilityId Id { get; } =
            CapabilityId.Create("com.example.registration-order-plugin.cap");

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
