using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeDiagnosticsTests
{
    [Fact]
    public void Report_StoresDiagnostic()
    {
        var diagnostics = new RuntimeDiagnostics();

        diagnostics.Report(TestData.CreateDiagnostic());

        diagnostics.Diagnostics.Should().ContainSingle();
    }

    [Fact]
    public void Report_Null_Throws()
    {
        var diagnostics = new RuntimeDiagnostics();

        var act = () => diagnostics.Report(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Diagnostics_ReturnsSnapshotThatCannotMutateSink()
    {
        var diagnostics = new RuntimeDiagnostics();
        diagnostics.Report(TestData.CreateDiagnostic());

        var snapshot = (PluginDiagnostic[])diagnostics.Diagnostics;
        Array.Clear(snapshot);

        diagnostics.Diagnostics.Should().ContainSingle();
    }

    [Fact]
    public void Report_FromManyThreads_PreservesEveryDiagnostic()
    {
        var diagnostics = new RuntimeDiagnostics();

        Parallel.For(0, 200, _ => diagnostics.Report(TestData.CreateDiagnostic()));

        diagnostics.Diagnostics.Should().HaveCount(200);
    }
}
