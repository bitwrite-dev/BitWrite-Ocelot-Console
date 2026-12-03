using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace ThirdParty.Plugin.Abstractions.Sample;

public static class SamplePluginDescriptor
{
    public static PluginId Id { get; } = PluginId.Create("com.example.sample-plugin");

    public static SemanticVersion Version { get; } = SemanticVersion.Parse("1.0.0-preview.1");

    public static PluginHost Host { get; } = PluginHost.GatewayRuntime;

    public static ConfigurationScope Scope { get; } = ConfigurationScope.Route;

    public static ExecutionScope Lifetime { get; } = ExecutionScope.Request;

    public static CapabilityType Type { get; } = CapabilityType.Middleware;

    public static CapabilityId CapabilityId { get; } = CapabilityId.Create("com.example.sample-plugin.request-header");

    public static PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = PluginManifestSchemaVersion.Current.ToString(),
        Id = Id.Value,
        Name = "Third-party sample Plugin",
        Version = Version.ToString(),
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
                Id = CapabilityId.Value,
                Name = "Request header",
                Description = "Adds a sample request header.",
                Type = Type,
                Host = Host,
                ContractVersion = "1.0.0",
                ConfigurationRequirement = ConfigurationRequirement.Optional,
                SupportedConfigurationScopes = [Scope],
                ExecutionScope = Lifetime,
            },
        ],
    };

    public static PluginManifestValidationResult ManifestValidation { get; } =
        PluginManifestValidator.Validate(Manifest);

    public static PluginDiagnostic Diagnostic { get; } = new(
        "sample.configuration.warning",
        DiagnosticSeverity.Warning,
        DiagnosticStage.ConfigurationValidation,
        "The sample configuration should be reviewed.");
}
