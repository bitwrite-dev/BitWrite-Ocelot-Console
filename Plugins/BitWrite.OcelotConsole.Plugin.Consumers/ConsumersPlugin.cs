using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Consumers;

/// <summary>Official Gateway Plugin that resolves the Consumer identity for each incoming request.</summary>
public sealed class ConsumersPlugin : IRuntimePlugin
{
    /// <summary>The stable Plugin identity.</summary>
    public const string StablePluginId = "plugin-consumers";

    /// <summary>The Plugin Manifest.</summary>
    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = StablePluginId,
        Name = "Consumers",
        Version = "1.0.0-preview.1",
        PackageId = "BitWrite.OcelotConsole.Plugin.Consumers",
        Description = "Resolves a stable Consumer identity from a request header or authenticated claim.",
        Publisher = "BitWrite",
        Group = PluginGroup.Gateway,
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
        Provides = ["bitwrite.consumer.identity"],
    };

    /// <inheritdoc />
    public ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimePluginRegistrationContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        // Effective Plugin configuration is release-scoped and is supplied to
        // the middleware through RuntimePluginExecutionContext, not this
        // lifecycle registration context.
        context.Extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthorization,
            typeof(ConsumerResolutionMiddleware)));

        return ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
