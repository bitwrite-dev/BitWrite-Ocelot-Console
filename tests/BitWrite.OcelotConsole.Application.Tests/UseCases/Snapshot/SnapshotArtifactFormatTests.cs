using System.Text.Json;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// PE-05.01 artifact format: the extensions artifact is a faithful projection of
/// the PE-04.06 plan, and the manifest locks exactly the planned Plugins.
/// </summary>
public class SnapshotArtifactFormatTests
{
    private const string OcelotJson = """
        {
          "GlobalConfiguration": { "BaseUrl": "http://localhost" },
          "Routes": [
            { "UpstreamPathTemplate": "/orders", "UpstreamHttpMethod": [ "Get" ], "DownstreamPathTemplate": "/orders", "DownstreamScheme": "http", "Key": "orders" }
          ]
        }
        """;

    [Fact]
    public void ExtensionsArtifact_ProjectsThePlanContract()
    {
        var json = PluginExecutionPlanSerializer.Serialize(Plan());

        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        root.GetProperty("kind").GetString().Should().Be("bitwrite.extensions");
        root.GetProperty("schemaVersion").GetString().Should().Be("1.0");

        var plan = root.GetProperty("plan");
        plan.GetProperty("contractVersion").GetInt32().Should().Be(1);
        plan.GetProperty("gatewayDeploymentId").GetString().Should().Be("gateway-deployment-1");
        plan.GetProperty("gatewayPlugins").GetArrayLength().Should().Be(1);
        plan.GetProperty("serviceRoutePlans").GetProperty("orders").GetProperty("plugins")
            .GetArrayLength().Should().Be(1);

        var entry = plan.GetProperty("gatewayPlugins")[0];
        entry.GetProperty("pluginId").GetString().Should().Be("plugin-gateway");
        entry.GetProperty("packageVersion").GetString().Should().Be("1.2.3");
        entry.GetProperty("contentDigest").GetString().Should().Be("sha256:gateway");
        // Configuration is embedded JSON, not a quoted string.
        entry.GetProperty("configuration").GetProperty("enabled").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public void ExtensionsArtifact_IsDeterministicRegardlessOfRouteInsertionOrder()
    {
        var first = PluginExecutionPlanSerializer.Serialize(Plan(routeOrder: ["orders", "users"]));
        var second = PluginExecutionPlanSerializer.Serialize(Plan(routeOrder: ["users", "orders"]));

        first.Should().Be(second);
        first.IndexOf("\"orders\"", StringComparison.Ordinal)
            .Should().BeLessThan(first.IndexOf("\"users\"", StringComparison.Ordinal));
    }

    [Fact]
    public void ExtensionsArtifact_EmptyPlanHasEmptySections()
    {
        var json = PluginExecutionPlanSerializer.Serialize(
            PluginExecutionPlan.Create(1, "gateway-deployment-1", [], []));

        using var document = JsonDocument.Parse(json);
        var plan = document.RootElement.GetProperty("plan");
        plan.GetProperty("gatewayPlugins").GetArrayLength().Should().Be(0);
        plan.GetProperty("serviceRoutePlans").EnumerateObject().Should().BeEmpty();
    }

    [Fact]
    public void Manifest_LocksOnlyPlannedPlugins_UniquelyByPluginId()
    {
        var entries = SnapshotManifestBuilder.LockPlugins(Plan());

        entries.Select(entry => entry.PluginId).Should().Equal(
            "plugin-gateway",
            "plugin-rate-limiting");
        entries.Should().OnlyContain(entry =>
            !string.IsNullOrWhiteSpace(entry.PackageVersion) &&
            !string.IsNullOrWhiteSpace(entry.ContentDigest));
    }

    [Fact]
    public void Manifest_RejectsConflictingPackageIdentityForOnePlugin()
    {
        var plan = PluginExecutionPlan.Create(
            1,
            "gateway-deployment-1",
            [Entry("plugin-a", "1.0.0", "sha256:one", """{}""")],
            [new ServiceRoutePluginPlan("orders", [Entry("plugin-a", "2.0.0", "sha256:two", """{}""")])]);

        var act = () => SnapshotManifestBuilder.LockPlugins(plan);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Manifest_RecordsArtifactDigests_AndProvenance()
    {
        var ocelot = new SnapshotArtifact(SnapshotArtifactKind.OcelotJson, OcelotJson);
        var extensions = new SnapshotArtifact(
            SnapshotArtifactKind.ExtensionsJson,
            PluginExecutionPlanSerializer.Serialize(Plan()));

        var manifest = SnapshotManifestBuilder.Build(
            Plan(),
            ocelot,
            extensions,
            new SnapshotManifestContext("rev-42", "operator", DateTimeOffset.UnixEpoch));

        using var document = JsonDocument.Parse(manifest);
        var root = document.RootElement;
        root.GetProperty("kind").GetString().Should().Be("bitwrite.manifest");
        root.GetProperty("sourceRevision").GetString().Should().Be("rev-42");
        root.GetProperty("createdBy").GetString().Should().Be("operator");

        var artifacts = root.GetProperty("artifacts").EnumerateArray().ToList();
        artifacts.Should().HaveCount(2);
        artifacts[0].GetProperty("fileName").GetString().Should().Be("ocelot.json");
        artifacts[0].GetProperty("sha256").GetString().Should().Be(ocelot.Hash.Value);
        artifacts[1].GetProperty("fileName").GetString().Should().Be("bitwrite.extensions.json");
        artifacts[1].GetProperty("sha256").GetString().Should().Be(extensions.Hash.Value);
        artifacts[1].GetProperty("byteLength").GetInt32().Should().Be(extensions.ByteLength);
    }

    [Fact]
    public void Factory_ProducesTheThreeArtifacts_WithAVerifiedAggregateHash()
    {
        var artifacts = SnapshotArtifactFactory.Create(OcelotJson, Plan());

        artifacts.FormatVersion.Should().Be(SnapshotArtifactSet.CurrentFormatVersion);
        artifacts.OcelotJson.Content.Should().Be(CanonicalOcelot());
        artifacts.OcelotJson.Content.Should().NotContain("bitwrite");
        artifacts.ExtensionsJson.Content.Should().Contain("bitwrite.extensions");
        artifacts.ManifestJson.Content.Should().Contain("bitwrite.manifest");
        artifacts.VerifyAggregateHash().Should().BeTrue();
    }

    [Fact]
    public void Factory_IsDeterministic()
    {
        var first = SnapshotArtifactFactory.Create(OcelotJson, Plan());
        var second = SnapshotArtifactFactory.Create(OcelotJson, Plan());

        first.AggregateHash.Should().Be(second.AggregateHash);
        first.ExtensionsJson.Content.Should().Be(second.ExtensionsJson.Content);
        first.ManifestJson.Content.Should().Be(second.ManifestJson.Content);
    }

    [Fact]
    public void Factory_DoesNotSerializeInstalledButInactivePlugins()
    {
        // The plan is the authority: only its entries can appear in any artifact.
        var artifacts = SnapshotArtifactFactory.Create(OcelotJson, Plan());

        artifacts.ExtensionsJson.Content.Should().NotContain("plugin-inactive");
        artifacts.ManifestJson.Content.Should().NotContain("plugin-inactive");
    }

    private static string CanonicalOcelot() =>
        BitWrite.OcelotConsole.Domain.Services.CanonicalJson.Canonicalize(OcelotJson);

    private static PluginExecutionPlan Plan(IReadOnlyList<string>? routeOrder = null)
    {
        var routes = (routeOrder ?? ["orders", "users"]).Select(routeKey =>
            new ServiceRoutePluginPlan(
                routeKey,
                routeKey == "orders"
                    ? [Entry("plugin-rate-limiting", "2.0.0", "sha256:rate", """{"limit":5}""")]
                    : []));

        return PluginExecutionPlan.Create(
            1,
            "gateway-deployment-1",
            [Entry("plugin-gateway", "1.2.3", "sha256:gateway", """{"enabled":true}""")],
            routes);
    }

    private static PluginExecutionEntry Entry(
        string pluginId,
        string version,
        string digest,
        string configuration) =>
        new(
            PluginId.Create(pluginId),
            SemanticVersion.Parse(version),
            digest,
            RuntimeConfiguration.FromJson(configuration));
}
