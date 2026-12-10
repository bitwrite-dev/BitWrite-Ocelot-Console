using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace ThirdParty.Plugin.Abstractions.Sample;

public static class SamplePluginDescriptor
{
    public static PluginId Id { get; } = PluginId.Create("com.example.sample-plugin");

    public static SemanticVersion Version { get; } = SemanticVersion.Parse("1.0.0-preview.1");

    public static PluginGroup Group { get; } = PluginGroup.ServiceRoute;

    public static ConfigurationScope Scope { get; } = ConfigurationScope.Route;

    public static PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = PluginManifestSchemaVersion.Current.ToString(),
        Id = Id.Value,
        Name = "Third-party sample Plugin",
        Version = Version.ToString(),
        Publisher = "Example",
        Group = Group,
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["20.0.0"],
        },
        Provides = ["example.request.header"],
        Requires = ["example.request.context"],
    };

    public static PluginManifestValidationResult ManifestValidation { get; } =
        PluginManifestValidator.Validate(Manifest);

    public static PluginDiagnostic Diagnostic { get; } = new(
        "sample.configuration.warning",
        DiagnosticSeverity.Warning,
        DiagnosticStage.ConfigurationValidation,
        "The sample configuration should be reviewed.");
}
