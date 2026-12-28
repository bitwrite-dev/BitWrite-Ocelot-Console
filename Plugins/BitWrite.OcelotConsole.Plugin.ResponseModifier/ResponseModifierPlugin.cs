using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier;

/// <summary>Proof-of-concept ServiceRoute Plugin that modifies the downstream response.</summary>
public sealed class ResponseModifierPlugin : IRuntimePlugin
{
    /// <summary>The stable Plugin identity.</summary>
    public const string StablePluginId = "plugin-response-modifier";

    /// <inheritdoc />
    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = StablePluginId,
        Name = "Response Modifier",
        Version = "1.0.0-preview.1",
        PackageId = "BitWrite.OcelotConsole.Plugin.ResponseModifier",
        Description = "Demonstrates post-downstream response status and header modification.",
        Publisher = "BitWrite",
        Group = PluginGroup.ServiceRoute,
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
        Provides = ["bitwrite.response-modification"],
    };

    /// <inheritdoc />
    public ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimePluginRegistrationContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        context.Extensions.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreQueryStringBuilder,
            typeof(ResponseModifierMiddleware)));

        return ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
