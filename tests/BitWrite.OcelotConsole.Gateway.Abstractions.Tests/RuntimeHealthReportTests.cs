namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeHealthReportTests
{
    [Fact]
    public void Constructor_StoresReport()
    {
        var data = new Dictionary<string, string> { ["queueDepth"] = "0" };

        var report = new RuntimeHealthReport(
            RuntimeHealthStatus.Degraded,
            "Queue is slow.",
            data);

        report.Status.Should().Be(RuntimeHealthStatus.Degraded);
        report.Description.Should().Be("Queue is slow.");
        report.Data.Should().ContainKey("queueDepth");
        report.Data["queueDepth"].Should().Be("0");
    }

    [Fact]
    public void Constructor_CopiesData()
    {
        var data = new Dictionary<string, string> { ["state"] = "ready" };
        var report = new RuntimeHealthReport(RuntimeHealthStatus.Healthy, data: data);

        data["state"] = "changed";

        report.Data["state"].Should().Be("ready");
    }

    [Fact]
    public void Constructor_RejectsUndefinedStatus()
    {
        Action act = () => new RuntimeHealthReport((RuntimeHealthStatus)999);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void StaticReports_ExposeExpectedStatuses()
    {
        RuntimeHealthReport.Healthy.Status.Should().Be(RuntimeHealthStatus.Healthy);
        RuntimeHealthReport.Degraded.Status.Should().Be(RuntimeHealthStatus.Degraded);
        RuntimeHealthReport.Unhealthy.Status.Should().Be(RuntimeHealthStatus.Unhealthy);
    }
}
