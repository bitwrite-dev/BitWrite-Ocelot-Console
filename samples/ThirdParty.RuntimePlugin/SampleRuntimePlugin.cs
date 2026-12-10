using System.Net.Http;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace ThirdParty.RuntimePlugin;

public sealed class SampleRuntimePlugin :
    IRuntimePlugin,
    IRuntimeLifecycle,
    IRuntimeHealthContributor
{
    private bool _started;

    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = "com.example.runtime-plugin",
        Name = "Example Runtime Plugin",
        Version = "1.0.0",
        Publisher = "Example",
        Group = PluginGroup.ServiceRoute,
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
        Provides = ["example.runtime.state"],
    };

    public ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimePluginRegistrationContext context,
        CancellationToken cancellationToken)
    {
        context.Services.AddSingleton<RuntimeState>();
        context.Extensions.AddDelegatingHandler(
            RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(ExampleDelegatingHandler), order: 100));

        return ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }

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
                "The runtime plugin has not started."));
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
