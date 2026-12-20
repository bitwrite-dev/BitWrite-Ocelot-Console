using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Application.Tests.Runtime;

public class GatewayInventoryProjectionTests
{
    [Fact]
    public void TryCreate_PreservesIndependentDimensionsAndExactReleaseIdentity()
    {
        const string json = """
            {
              "collectedAtUtc": "2026-01-01T00:00:00+00:00",
              "outcome": "Partial",
              "environmentId": "production",
              "publicationId": "4a2732a8-dceb-4da3-878a-f3e8290a06ca",
              "snapshotId": "6a2732a8-dceb-4da3-878a-f3e8290a06ca",
              "snapshotVersion": "2",
              "diagnostics": [],
              "plugins": [
                {
                  "pluginId": "com.example.plugin",
                  "version": "1.0.0",
                  "packageId": "com.example.plugin.package",
                  "packageVersion": "1.0.0",
                  "packageDigest": "sha256:abc",
                  "digestEvidence": "Declared",
                  "installation": "Unknown",
                  "registration": "Registered",
                  "compatibility": "NotEvaluated",
                  "initialization": "Initialized",
                  "health": "Healthy",
                  "diagnostics": [],
                  "active": "Active",
                  "activeRouteKeys": ["orders"]
                }
              ]
            }
            """;

        GatewayInventoryProjection.TryCreate(json, out var projectionJson)
            .Should()
            .BeTrue();

        GatewayInventoryProjection.TryParse(projectionJson, out var projection)
            .Should()
            .BeTrue();
        projection!.EnvironmentId.Should().Be("production");
        projection.PublicationId.Should().Be("4a2732a8-dceb-4da3-878a-f3e8290a06ca");
        projection.SnapshotId.Should().Be("6a2732a8-dceb-4da3-878a-f3e8290a06ca");
        projection.Plugins.Should().ContainSingle();
        var plugin = projection.Plugins[0];
        plugin.PackagePresence.Should().Be("Unknown");
        plugin.Registration.Should().Be("Registered");
        plugin.Initialization.Should().Be("Initialized");
        plugin.Compatibility.Should().Be("NotEvaluated");
        plugin.Health.Should().Be("Healthy");
        plugin.Active.Should().Be("Active");
        plugin.ActiveRouteKeys.Should().Equal("orders");
    }
}
