using System.Net.Http;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

/// <summary>
/// A Delegating Handler contributed through the Runtime Plugin configuration
/// phase has no Ocelot registration and must never be accepted silently.
/// </summary>
public sealed class UnsupportedDelegatingHandlerContributionTests
{
    [Fact]
    public async Task ConfigureAsyncContribution_IsRejectedWithActionableDiagnostic()
    {
        using var host = CreateHost();

        Func<Task> act = () => host.StartAsync();

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.UnregisteredDelegatingHandlerContribution &&
            diagnostic.Message.Contains(nameof(LegacyHandler), StringComparison.Ordinal) &&
            diagnostic.Message.Contains("AddBitWriteGateway", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MixedRegistration_KeepsPreBuildHandlerAndRejectsConfigureAsyncHandler()
    {
        using var host = CreateHost(preBuildHandler: true);

        Func<Task> act = () => host.StartAsync();

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.UnregisteredDelegatingHandlerContribution &&
            diagnostic.Message.Contains(nameof(LegacyHandler), StringComparison.Ordinal));
        exception.Which.Diagnostics.Should().NotContain(diagnostic =>
            diagnostic.Message.Contains(nameof(PreBuildHandler), StringComparison.Ordinal));

        host.Services.GetRequiredService<RuntimeExtensionRegistry>()
            .DelegatingHandlers.Should().HaveCount(2);
    }

    [Fact]
    public async Task SameHandlerDeclaredThroughBothPaths_IsRejectedDeterministically()
    {
        using var host = CreateHost(preBuildHandlerType: typeof(LegacyHandler));

        Func<Task> act = () => host.StartAsync();

        var exception = await act.Should().ThrowAsync<RuntimePluginRegistrationException>();
        exception.Which.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.UnregisteredDelegatingHandlerContribution &&
            diagnostic.Message.Contains(nameof(LegacyHandler), StringComparison.Ordinal));
    }

    private static IHost CreateHost(
        bool preBuildHandler = false,
        Type? preBuildHandlerType = null)
    {
        var configuration = new ConfigurationBuilder().Build();

        return Host.CreateDefaultBuilder()
            .ConfigureWebHostDefaults(web =>
            {
                web.UseTestServer();

                web.ConfigureServices(services =>
                {
                    services.AddSingleton<IConfiguration>(configuration);

                    if (preBuildHandlerType is not null)
                    {
                        services.AddBitWriteGateway(
                            configuration,
                            RuntimeDelegatingHandlerRegistration.ForGlobal(preBuildHandlerType));
                    }
                    else if (preBuildHandler)
                    {
                        services.AddBitWriteGateway(
                            configuration,
                            RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(PreBuildHandler)));
                    }
                    else
                    {
                        services.AddBitWriteGateway(configuration);
                    }

                    services.AddBitWritePlugin<LegacyHandlerPlugin>();
                    services.AddLogging();
                });

                web.Configure(app => app.UseBitWriteRuntimePipeline());
            })
            .Build();
    }

    private sealed class PreBuildHandler : DelegatingHandler
    {
    }

    private sealed class LegacyHandler : DelegatingHandler
    {
    }

    public sealed class LegacyHandlerPlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = new()
        {
            ManifestVersion = "1.0",
            Id = "com.example.legacy-handler-plugin",
            Name = "Legacy handler plugin",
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
                    Id = "com.example.legacy-handler-plugin.cap",
                    Name = "Legacy handler capability",
                    Type = CapabilityType.DelegatingHandler,
                    Host = PluginHost.GatewayRuntime,
                    ContractVersion = "1.0.0",
                    ConfigurationRequirement = ConfigurationRequirement.None,
                    ExecutionScope = ExecutionScope.Request,
                },
            ],
        };

        public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
            [new LegacyHandlerCapability()];
    }

    private sealed class LegacyHandlerCapability : IRuntimeCapability
    {
        public CapabilityId Id { get; } =
            CapabilityId.Create("com.example.legacy-handler-plugin.cap");

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimeCapabilityRegistrationContext context,
            CancellationToken cancellationToken)
        {
            context.Extensions.AddDelegatingHandler(
                RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(LegacyHandler)));

            return ValueTask.FromResult(RuntimeOperationResult.NoOp);
        }
    }
}
