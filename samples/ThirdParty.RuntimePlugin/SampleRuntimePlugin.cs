using System.Net.Http;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace ThirdParty.RuntimePlugin;

public sealed class SampleRuntimePlugin : IRuntimePlugin
{
    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = "com.example.runtime-plugin",
        Name = "Example Runtime Plugin",
        Version = "1.0.0",
        Publisher = "Example",
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["18.0.0"],
        },
        Capabilities =
        [
            new PluginCapabilityDescriptor
            {
                Id = "com.example.runtime-plugin.handler",
                Name = "Example downstream handler",
                Type = CapabilityType.DelegatingHandler,
                Host = PluginHost.GatewayRuntime,
                ContractVersion = "1.0.0",
                ConfigurationRequirement = ConfigurationRequirement.Optional,
                ExecutionScope = ExecutionScope.Request,
            },
            new PluginCapabilityDescriptor
            {
                Id = "com.example.runtime-plugin.lifecycle",
                Name = "Example lifecycle and health",
                Type = CapabilityType.HostedService,
                Host = PluginHost.GatewayRuntime,
                ContractVersion = "1.0.0",
                ConfigurationRequirement = ConfigurationRequirement.None,
                ExecutionScope = ExecutionScope.Background,
            },
        ],
    };

    public IReadOnlyList<IRuntimeCapability> RuntimeCapabilities { get; } =
        [new ExampleHandlerCapability(), new ExampleLifecycleCapability()];
}

internal sealed class ExampleHandlerCapability : IRuntimeCapability
{
    public CapabilityId Id { get; } =
        CapabilityId.Create("com.example.runtime-plugin.handler");

    public ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimeCapabilityRegistrationContext context,
        CancellationToken cancellationToken)
    {
        context.Services.AddSingleton<RuntimeState>();
        context.Extensions.AddDelegatingHandler(
            RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(ExampleDelegatingHandler), order: 100));

        return ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}

internal sealed class ExampleLifecycleCapability :
    IRuntimeCapability,
    IRuntimeLifecycle,
    IRuntimeHealthContributor
{
    private bool _started;

    public CapabilityId Id { get; } =
        CapabilityId.Create("com.example.runtime-plugin.lifecycle");

    public ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimeCapabilityRegistrationContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(RuntimeOperationResult.NoOp);

    public ValueTask<RuntimeOperationResult> StartAsync(
        RuntimeLifecycleContext context,
        CancellationToken cancellationToken)
    {
        _started = true;
        return ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }

    public ValueTask<RuntimeOperationResult> StopAsync(
        RuntimeLifecycleContext context,
        CancellationToken cancellationToken)
    {
        _started = false;
        return ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }

    public ValueTask<RuntimeHealthReport> GetHealthAsync(
        RuntimeHealthContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(_started
            ? RuntimeHealthReport.Healthy
            : new RuntimeHealthReport(
                RuntimeHealthStatus.Degraded,
                "The lifecycle capability has not started."));
}

internal sealed class RuntimeState
{
    public bool IsReady { get; set; }
}

internal sealed class ExampleDelegatingHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        base.SendAsync(request, cancellationToken);
}
