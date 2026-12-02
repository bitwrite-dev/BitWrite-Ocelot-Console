using System.Reflection;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class PluginDiagnosticTests
{
    [Fact]
    public void Constructor_ExposesDiagnosticContext()
    {
        var pluginId = PluginId.Create("plugin-rate-limiting");
        var capabilityId = CapabilityId.Create("plugin-rate-limiting.request");

        var diagnostic = new PluginDiagnostic(
            PluginDiagnosticCodes.InvalidSemanticVersion,
            DiagnosticSeverity.Error,
            DiagnosticStage.ManifestValidation,
            "The manifest version is not valid.",
            pluginId,
            capabilityId,
            "manifest.version");

        diagnostic.Code.Should().Be(PluginDiagnosticCodes.InvalidSemanticVersion);
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
        diagnostic.Stage.Should().Be(DiagnosticStage.ManifestValidation);
        diagnostic.Message.Should().Be("The manifest version is not valid.");
        diagnostic.PluginId.Should().Be(pluginId);
        diagnostic.CapabilityId.Should().Be(capabilityId);
        diagnostic.Path.Should().Be("manifest.version");
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("plugin id")]
    [InlineData(".plugin")]
    [InlineData("plugin.")]
    public void Constructor_RejectsInvalidCode(string code)
    {
        var action = () => new PluginDiagnostic(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.ManifestValidation,
            "Message.");

        action.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_RejectsEmptyMessage(string message)
    {
        var action = () => new PluginDiagnostic(
            PluginDiagnosticCodes.InvalidPluginId,
            DiagnosticSeverity.Error,
            DiagnosticStage.ManifestValidation,
            message);

        action.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void PublicDiagnosticCodes_PassCodeValidation()
    {
        var codes = typeof(PluginDiagnosticCodes)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToArray();

        codes.Should().NotBeEmpty();

        foreach (var code in codes)
        {
            var diagnostic = new PluginDiagnostic(
                code,
                DiagnosticSeverity.Error,
                DiagnosticStage.ManifestValidation,
                "Message.");

            diagnostic.Code.Should().Be(code);
        }
    }

    [Fact]
    public void ToString_IncludesStageCodeAndMessage()
    {
        var diagnostic = new PluginDiagnostic(
            PluginDiagnosticCodes.InvalidPluginId,
            DiagnosticSeverity.Error,
            DiagnosticStage.ManifestValidation,
            "The Plugin ID is invalid.");

        diagnostic.ToString().Should().Be(
            "ManifestValidation: plugin.id.invalid: The Plugin ID is invalid.");
    }
}
