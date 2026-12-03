using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

internal static class TestData
{
    internal static readonly PluginId PluginId = PluginId.Create("com.example.sample-plugin");
    internal static readonly CapabilityId CapabilityId = CapabilityId.Create("com.example.sample-plugin.rate-limiting");

    internal static ConfigurationContributionContext CreateContext(
        ConfigurationTarget? target = null,
        ConfigurationDocument? configuration = null) =>
        new(
            PluginId,
            CapabilityId,
            target ?? ConfigurationTarget.ForRoute("orders"),
            configuration ?? ConfigurationDocument.Empty);

    internal static ConfigurationContribution CreateContribution(
        string key = "rate-limiting",
        string json = """{"limit":100}""",
        ConfigurationMergeBehavior mergeBehavior = ConfigurationMergeBehavior.Replace) =>
        new(
            ConfigurationContributionKey.Create(key),
            ParseJson(json),
            mergeBehavior);

    internal static ConfigurationSchema CreateSchema() => new()
    {
        Scope = ConfigurationScope.Route,
        SchemaVersion = "1.0.0",
        JsonSchema = """
            {
              "type": "object",
              "properties": {
                "limit": { "type": "integer", "minimum": 1 }
              }
            }
            """,
        DefaultConfiguration = """{"limit":100}""",
    };

    internal static PluginDiagnostic CreateDiagnostic(
        DiagnosticSeverity severity = DiagnosticSeverity.Error) =>
        new(
            "plugin.configuration.test",
            severity,
            DiagnosticStage.ConfigurationValidation,
            "A test diagnostic.");

    internal static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
