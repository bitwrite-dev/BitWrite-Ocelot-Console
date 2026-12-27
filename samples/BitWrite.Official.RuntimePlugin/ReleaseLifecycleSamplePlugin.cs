using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using Microsoft.AspNetCore.Http;

namespace BitWrite.Official.RuntimePlugin;

/// <summary>
/// A small independently packaged Gateway Plugin used to verify that a published
/// Snapshot can add executable behavior without rebuilding the Gateway Host.
/// </summary>
public sealed class ReleaseLifecycleSamplePlugin : IRuntimePlugin, IRuntimeLifecycle
{
    private bool _started;

    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = "com.bitwrite.release-lifecycle-sample",
        Name = "BitWrite Release Lifecycle Sample",
        Description = "A minimal Gateway Plugin used to verify package activation through the existing Release lifecycle.",
        Version = "1.0.0-preview.1",
        Publisher = "BitWrite",
        PackageId = "BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample",
        Group = PluginGroup.Gateway,
        Provides = ["bitwrite.release-lifecycle.sample"],
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
    };

    public ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimePluginRegistrationContext context,
        CancellationToken cancellationToken)
    {
        context.Extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreErrorResponder,
            typeof(ReleaseLifecycleSampleMiddleware)));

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

    /// <summary>Reports whether this sample Plugin completed its start phase.</summary>
    public bool IsStarted => _started;
}

/// <summary>Adds a response marker proving that the package's Middleware executed.</summary>
public sealed class ReleaseLifecycleSampleMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        context.Response.Headers["X-BitWrite-Release-Lifecycle-Sample"] = "active";
        await next(context);
    }
}
