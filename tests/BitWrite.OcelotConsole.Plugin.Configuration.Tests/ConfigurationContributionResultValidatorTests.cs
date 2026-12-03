using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationContributionResultValidatorTests
{
    [Fact]
    public void Validate_RejectsNullResult()
    {
        var result = ConfigurationContributionResultValidator.Validate(null);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingConfigurationContributionResult &&
                          diagnostic.Path == "contribution");
    }

    [Fact]
    public void Validate_AcceptsNoOp()
    {
        var result = ConfigurationContributionResultValidator.Validate(ConfigurationContributionResult.NoOp);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AcceptsSuccessfulContribution()
    {
        var contributionResult = ConfigurationContributionResult.Success(TestData.CreateContribution());

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AcceptsSuccessfulResultWithWarning()
    {
        var contributionResult = new ConfigurationContributionResult(
            true,
            diagnostics: [TestData.CreateDiagnostic(DiagnosticSeverity.Warning)]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AcceptsFailureWithErrorDiagnostic()
    {
        var contributionResult = ConfigurationContributionResult.Failure(TestData.CreateDiagnostic());

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsFailureWithoutErrorDiagnostic()
    {
        var contributionResult = ConfigurationContributionResult.Failure();

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingContributionFailureDiagnostic &&
                          diagnostic.Path == "contribution.diagnostics");
    }

    [Fact]
    public void Validate_RejectsFailureWithOnlyWarning()
    {
        var contributionResult = ConfigurationContributionResult.Failure(
            TestData.CreateDiagnostic(DiagnosticSeverity.Warning));

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingContributionFailureDiagnostic);
    }

    [Fact]
    public void Validate_RejectsSuccessWithErrorDiagnostic()
    {
        var contributionResult = new ConfigurationContributionResult(
            true,
            diagnostics: [TestData.CreateDiagnostic()]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.ContributionSuccessWithErrors &&
                          diagnostic.Path == "contribution.diagnostics");
    }

    [Fact]
    public void Validate_RejectsFailureWithContributions()
    {
        var contributionResult = new ConfigurationContributionResult(
            false,
            [TestData.CreateContribution()],
            [TestData.CreateDiagnostic()]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.ContributionFailureWithContributions &&
                          diagnostic.Path == "contribution.contributions");
    }

    [Fact]
    public void Validate_RejectsNullContribution()
    {
        var contributionResult = new ConfigurationContributionResult(true, [null!]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingConfigurationContribution &&
                          diagnostic.Path == "contribution.contributions[0]");
    }

    [Fact]
    public void Validate_RejectsNullContributionKey()
    {
        var contribution = new ConfigurationContribution(null!, TestData.ParseJson("""{"limit":100}"""));
        var contributionResult = new ConfigurationContributionResult(true, [contribution]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationContributionKey &&
                          diagnostic.Path == "contribution.contributions[0].key");
    }

    [Fact]
    public void Validate_RejectsUndefinedContributionValue()
    {
        var contribution = new ConfigurationContribution(
            ConfigurationContributionKey.Create("rate-limiting"),
            default);
        var contributionResult = new ConfigurationContributionResult(true, [contribution]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationContributionValue &&
                          diagnostic.Path == "contribution.contributions[0].value");
    }

    [Fact]
    public void Validate_RejectsUnsupportedMergeBehavior()
    {
        var contribution = TestData.CreateContribution(
            mergeBehavior: (ConfigurationMergeBehavior)999);
        var contributionResult = new ConfigurationContributionResult(true, [contribution]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationMergeBehavior &&
                          diagnostic.Path == "contribution.contributions[0].mergeBehavior");
    }

    [Fact]
    public void Validate_RejectsDuplicateContributionKeys()
    {
        var contributionResult = new ConfigurationContributionResult(
            true,
            [TestData.CreateContribution(), TestData.CreateContribution()]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateConfigurationContribution &&
                          diagnostic.Path == "contribution.contributions[1].key");
    }

    [Fact]
    public void Validate_AllowsDistinctContributionKeys()
    {
        var contributionResult = new ConfigurationContributionResult(
            true,
            [TestData.CreateContribution("rate-limiting"), TestData.CreateContribution("caching")]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AttachesContextIdentityToDiagnostics()
    {
        var contributionResult = ConfigurationContributionResult.Failure();

        var result = ConfigurationContributionResultValidator.Validate(
            contributionResult,
            TestData.CreateContext());

        result.Diagnostics.Should().ContainSingle();
        var diagnostic = result.Diagnostics[0];
        diagnostic.PluginId.Should().Be(TestData.PluginId);
        diagnostic.CapabilityId.Should().Be(TestData.CapabilityId);
        diagnostic.Stage.Should().Be(DiagnosticStage.ConfigurationValidation);
    }

    [Fact]
    public void Validate_DoesNotThrowForNullDiagnosticEntry()
    {
        var contributionResult = new ConfigurationContributionResult(false, diagnostics: [null!]);

        var result = ConfigurationContributionResultValidator.Validate(contributionResult);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingContributionFailureDiagnostic);
    }
}
