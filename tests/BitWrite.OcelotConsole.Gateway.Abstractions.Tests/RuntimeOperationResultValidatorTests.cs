using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeOperationResultValidatorTests
{
    [Fact]
    public void Validate_RejectsNullResult()
    {
        var result = RuntimeOperationResultValidator.Validate(null);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeOperationResult &&
                          diagnostic.Path == "operation");
    }

    [Fact]
    public void Validate_AcceptsNoOp()
    {
        var result = RuntimeOperationResultValidator.Validate(RuntimeOperationResult.NoOp);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AcceptsSuccessfulResultWithWarning()
    {
        var operation = RuntimeOperationResult.Success(
            TestData.CreateDiagnostic(DiagnosticSeverity.Warning));

        var result = RuntimeOperationResultValidator.Validate(operation);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_AcceptsFailureWithErrorDiagnostic()
    {
        var operation = RuntimeOperationResult.Failure(TestData.CreateDiagnostic());

        var result = RuntimeOperationResultValidator.Validate(operation);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsFailureWithoutErrorDiagnostic()
    {
        var operation = RuntimeOperationResult.Failure();

        var result = RuntimeOperationResultValidator.Validate(operation);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeOperationFailureDiagnostic &&
                          diagnostic.Path == "operation.diagnostics");
    }

    [Fact]
    public void Validate_RejectsFailureWithOnlyWarning()
    {
        var operation = RuntimeOperationResult.Failure(
            TestData.CreateDiagnostic(DiagnosticSeverity.Warning));

        var result = RuntimeOperationResultValidator.Validate(operation);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeOperationFailureDiagnostic);
    }

    [Fact]
    public void Validate_RejectsSuccessWithErrorDiagnostic()
    {
        var operation = RuntimeOperationResult.Success(TestData.CreateDiagnostic());

        var result = RuntimeOperationResultValidator.Validate(operation);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.RuntimeOperationSuccessWithErrors &&
                          diagnostic.Path == "operation.diagnostics");
    }

    [Fact]
    public void Validate_AttachesContextIdentityAndStage()
    {
        var operation = RuntimeOperationResult.Failure();

        var result = RuntimeOperationResultValidator.Validate(
            operation,
            TestData.PluginId,
            TestData.CapabilityId,
            DiagnosticStage.Activation);

        result.Diagnostics.Should().ContainSingle();
        var diagnostic = result.Diagnostics[0];
        diagnostic.PluginId.Should().Be(TestData.PluginId);
        diagnostic.CapabilityId.Should().Be(TestData.CapabilityId);
        diagnostic.Stage.Should().Be(DiagnosticStage.Activation);
        diagnostic.Severity.Should().Be(DiagnosticSeverity.Error);
    }

    [Fact]
    public void Validate_DoesNotThrowForNullDiagnosticEntry()
    {
        var operation = new RuntimeOperationResult(false, [null!]);

        var result = RuntimeOperationResultValidator.Validate(operation);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingRuntimeOperationFailureDiagnostic);
    }

    [Fact]
    public void ValidationResult_ExposesValidAndInvalidStates()
    {
        RuntimeValidationResult.Valid.IsValid.Should().BeTrue();
        RuntimeValidationResult.Valid.Diagnostics.Should().BeEmpty();

        var invalid = new RuntimeValidationResult([TestData.CreateDiagnostic()]);

        invalid.IsValid.Should().BeFalse();
    }
}
