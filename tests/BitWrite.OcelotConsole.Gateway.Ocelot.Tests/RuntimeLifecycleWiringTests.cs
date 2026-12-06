using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class RuntimeLifecycleWiringTests
{
    [Fact]
    public void AddBitWriteGateway_InstallsLifecycleServicesOnce()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration);
        services.AddBitWriteGateway(configuration);
        services.AddBitWritePlugin<LifecycleRuntimePlugin>();

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<RuntimeDiagnostics>().Should()
            .BeSameAs(provider.GetRequiredService<IRuntimeDiagnostics>());
        provider.GetRequiredService<RuntimeServiceRegistry>().Should()
            .BeSameAs(provider.GetRequiredService<IRuntimeServiceRegistry>());
        provider.GetRequiredService<RuntimeExtensionRegistry>().Should()
            .BeSameAs(provider.GetRequiredService<IRuntimeExtensionRegistry>());
        provider.GetRequiredService<RuntimePluginLifecycle>().Should().NotBeNull();
    }

    [Fact]
    public void AddBitWriteGateway_RegistersExactlyOneLifecycleHostService()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration);
        services.AddBitWriteGateway(configuration);
        services.AddBitWritePlugin<LifecycleRuntimePlugin>();

        using var provider = services.BuildServiceProvider();

        provider.GetServices<IHostedService>()
            .OfType<RuntimePluginLifecycleHost>()
            .Should().ContainSingle();
    }

    [Fact]
    public async Task LifecycleHost_StartAndStop_RunThePluginLifecycle()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        services.AddBitWriteGateway(configuration);
        services.AddBitWritePlugin<LifecycleRuntimePlugin>();
        LifecycleRuntimePlugin.Capability.Log.Clear();

        using var provider = services.BuildServiceProvider();
        var host = provider.GetServices<IHostedService>()
            .OfType<RuntimePluginLifecycleHost>()
            .Single();

        await host.StartAsync(CancellationToken.None);
        try
        {
            LifecycleRuntimePlugin.Capability.Log.Should().Equal(
                "configure:com.example.lifecycle-plugin.cap",
                "start:com.example.lifecycle-plugin.cap");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }

        LifecycleRuntimePlugin.Capability.Log.Should().Equal(
            "configure:com.example.lifecycle-plugin.cap",
            "start:com.example.lifecycle-plugin.cap",
            "stop:com.example.lifecycle-plugin.cap");
    }

    [Fact]
    public async Task LifecycleHost_StartFailure_SurfacesStructuredDiagnostics()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();
        services.AddBitWriteGateway(configuration);
        services.AddBitWritePlugin<FailingLifecyclePlugin>();

        using var provider = services.BuildServiceProvider();
        var diagnostics = provider.GetRequiredService<IRuntimeDiagnostics>();
        var host = provider.GetServices<IHostedService>()
            .OfType<RuntimePluginLifecycleHost>()
            .Single();

        var act = async () => await host.StartAsync(CancellationToken.None);

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(
            diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.RuntimeStartupFailed &&
                diagnostic.Stage == DiagnosticStage.Activation);
        diagnostics.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.RuntimeStartupFailed);
    }

    [Fact]
    public void GatewayIdentity_FallsBackToNonEmptyDefaults()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder().Build();

        services.AddBitWriteGateway(configuration);

        using var provider = services.BuildServiceProvider();
        var identity = provider.GetRequiredService<GatewayIdentity>();

        identity.GatewayId.Should().NotBeNullOrWhiteSpace();
        identity.Environment.Should().NotBeNullOrWhiteSpace();
    }

    private sealed class LifecycleRuntimePlugin : IRuntimePlugin
    {
        public static LifecycleCapability Capability { get; } = new();

        public PluginManifest Manifest { get; } = new()
        {
            ManifestVersion = "1.0",
            Id = "com.example.lifecycle-plugin",
            Name = "com.example.lifecycle-plugin",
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
                    Id = "com.example.lifecycle-plugin.cap",
                    Name = "com.example.lifecycle-plugin.cap",
                    Type = CapabilityType.HostedService,
                    Host = PluginHost.GatewayRuntime,
                    ContractVersion = "1.0.0",
                    ConfigurationRequirement = ConfigurationRequirement.None,
                    ExecutionScope = ExecutionScope.Background,
                },
            ],
        };

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } = [Capability];
    }

    private sealed class LifecycleCapability : IRuntimeCapability, IRuntimeLifecycle
    {
        public List<string> Log { get; } = [];

        public CapabilityId Id { get; } = CapabilityId.Create("com.example.lifecycle-plugin.cap");

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken)
        {
            Log.Add("configure:com.example.lifecycle-plugin.cap");
            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken)
        {
            Log.Add("start:com.example.lifecycle-plugin.cap");
            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken)
        {
            Log.Add("stop:com.example.lifecycle-plugin.cap");
            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }
    }

    private sealed class FailingLifecyclePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = new()
        {
            ManifestVersion = "1.0",
            Id = "com.example.failing-plugin",
            Name = "com.example.failing-plugin",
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
                    Id = "com.example.failing-plugin.cap",
                    Name = "com.example.failing-plugin.cap",
                    Type = CapabilityType.HostedService,
                    Host = PluginHost.GatewayRuntime,
                    ContractVersion = "1.0.0",
                    ConfigurationRequirement = ConfigurationRequirement.None,
                    ExecutionScope = ExecutionScope.Background,
                },
            ],
        };

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            [new FailingCapability()];
    }

    private sealed class FailingCapability : IRuntimeCapability, IRuntimeLifecycle
    {
        public CapabilityId Id { get; } = CapabilityId.Create("com.example.failing-plugin.cap");

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);

        public ValueTask<RuntimeOperationResult> StartAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("the capability refuses to start");

        public ValueTask<RuntimeOperationResult> StopAsync(
            RuntimeLifecycleContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
