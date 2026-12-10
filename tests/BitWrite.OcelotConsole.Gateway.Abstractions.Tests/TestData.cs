using System.Text.Json;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

internal static class TestData
{
    internal static readonly PluginId PluginId = PluginId.Create("com.example.runtime-plugin");
    internal static readonly GatewayIdentity Gateway = new("gateway-a", "Development", "1.0.0", "20.0.0");

    internal static RuntimePluginRegistrationContext CreateRegistrationContext(
        FakeRuntimeServiceRegistry? services = null,
        FakeRuntimeExtensionRegistry? extensions = null,
        FakeRuntimePluginCatalog? catalog = null,
        FakeRuntimeDiagnostics? diagnostics = null) =>
        new(
            Gateway,
            PluginId,
            RuntimeConfiguration.FromJson("""{"enabled":true}"""),
            catalog ?? new FakeRuntimePluginCatalog(),
            diagnostics ?? new FakeRuntimeDiagnostics(),
            services ?? new FakeRuntimeServiceRegistry(),
            extensions ?? new FakeRuntimeExtensionRegistry());

    internal static RuntimeLifecycleContext CreateLifecycleContext(
        FakeRuntimePluginCatalog? catalog = null,
        FakeRuntimeDiagnostics? diagnostics = null) =>
        new(
            Gateway,
            PluginId,
            RuntimeConfiguration.Empty,
            catalog ?? new FakeRuntimePluginCatalog(),
            diagnostics ?? new FakeRuntimeDiagnostics(),
            new FakeServiceProvider());

    internal static RuntimeHealthContext CreateHealthContext() =>
        new(Gateway, PluginId, new FakeServiceProvider());

    internal static PluginDiagnostic CreateDiagnostic(
        DiagnosticSeverity severity = DiagnosticSeverity.Error,
        DiagnosticStage stage = DiagnosticStage.Runtime) =>
        new(
            "plugin.runtime.test",
            severity,
            stage,
            "A test diagnostic.");

    internal static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
