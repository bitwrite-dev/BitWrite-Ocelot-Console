using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Xunit;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using PluginId = BitWrite.OcelotConsole.Plugin.Abstractions.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// PE-05.05: a retrieved release is verified before the Gateway activates it.
/// </summary>
public class GatewayReleaseVerifierTests
{
    private const string OcelotJson = """{"GlobalConfiguration":{},"Routes":[]}""";

    [Fact]
    public void Verify_ValidRelease_ReturnsThePlan()
    {
        var plan = Plan("plugin-a", "1.0.0", "sha256:abc");

        var result = CreateVerifier(plan, "1.0.0", "sha256:abc").Verify(ArtifactsWith(plan));

        result.IsValid.Should().BeTrue(string.Join("; ", result.Diagnostics));
        result.Plan.Should().NotBeNull();
        result.Plan!.GatewayPlugins.Should().ContainSingle();
    }

    [Fact]
    public void Verify_IncompleteArtifactSet_IsRejected()
    {
        var result = new GatewayReleaseVerifier().Verify(new GatewayReleaseArtifacts
        {
            OcelotJson = OcelotJson,
            ExtensionsJson = "",
            ManifestJson = "",
        });

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Contains("SNAPSHOT_ARTIFACT_INCOMPLETE"));
    }

    [Fact]
    public void Verify_TamperedExtensions_IsRejected()
    {
        var plan = Plan("plugin-a", "1.0.0", "sha256:abc");
        var valid = ArtifactsWith(plan);
        var tampered = valid with { ExtensionsJson = valid.ExtensionsJson + " " };

        var result = CreateVerifier(plan, "1.0.0", "sha256:abc")
            .Verify(tampered);

        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Verify_PluginMissingFromInventory_IsRejected()
    {
        var plan = Plan("plugin-a", "1.0.0", "sha256:abc");

        var result = CreateVerifier(plan, registerInventory: false).Verify(ArtifactsWith(plan));

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Contains("PLUGIN_NOT_AVAILABLE"));
    }

    [Fact]
    public void Verify_PluginVersionMismatch_IsRejected()
    {
        var plan = Plan("plugin-a", "2.0.0", "sha256:abc");

        var result = CreateVerifier(plan, "1.0.0", "sha256:abc").Verify(ArtifactsWith(plan));

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Contains("PLUGIN_VERSION_MISMATCH"));
    }

    [Fact]
    public void Verify_PluginDigestMismatch_IsRejected()
    {
        var plan = Plan("plugin-a", "1.0.0", "sha256:abc");

        var result = CreateVerifier(plan, "1.0.0", "sha256:other").Verify(ArtifactsWith(plan));

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().Contain(d => d.Contains("PLUGIN_DIGEST_MISMATCH"));
    }

    [Fact]
    public void Deserialize_RoundTripsTheSerializedPlan()
    {
        var plan = Plan("plugin-a", "1.0.0", "sha256:abc");

        var restored = PluginExecutionPlanSerializer.Deserialize(
            PluginExecutionPlanSerializer.Serialize(plan));

        restored.ContractVersion.Should().Be(plan.ContractVersion);
        restored.GatewayDeploymentId.Should().Be(plan.GatewayDeploymentId);
        restored.GatewayPlugins.Should().HaveCount(plan.GatewayPlugins.Length);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"kind":"other","plan":{}}""")]
    [InlineData("""{"kind":"bitwrite.extensions","plan":{"contractVersion":99,"gatewayDeploymentId":"g"}}""")]
    public void Deserialize_InvalidArtifact_IsRejected(string json)
    {
        var act = () => PluginExecutionPlanSerializer.Deserialize(json);

        act.Should().Throw<ArgumentException>();
    }

    private static GatewayReleaseVerifier CreateVerifier(
        PluginExecutionPlan plan,
        string? version = null,
        string? digest = null,
        bool registerInventory = true)
    {
        if (!registerInventory)
        {
            return new GatewayReleaseVerifier(RuntimePluginCatalog.Create([]));
        }

        var manifests = plan.GatewayPlugins
            .Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins))
            .GroupBy(entry => entry.PluginId.Value)
            .Select(group =>
            {
                var entry = group.First();
                return new TestRuntimePlugin(new PluginManifest
                {
                    ManifestVersion = "1.0",
                    Id = entry.PluginId.Value,
                    Name = entry.PluginId.Value,
                    Version = version ?? entry.PackageVersion.ToString(),
                    Publisher = "BitWrite Tests",
                    PackageDigest = digest ?? entry.ContentDigest,
                    Group = PluginGroup.ServiceRoute,
                    Compatibility = new PluginCompatibility
                    {
                        MinimumBitWriteVersion = "1.0.0",
                        SupportedTargetFrameworks = ["net10.0"],
                        SupportedOcelotVersions = ["20.0.0"],
                    },
                });
            })
            .ToArray();

        return new GatewayReleaseVerifier(RuntimePluginCatalog.Create(manifests));
    }

    private static GatewayReleaseArtifacts ArtifactsWith(PluginExecutionPlan plan)
    {
        var artifacts = SnapshotArtifactFactory.Create(
            OcelotJson,
            plan,
            new SnapshotManifestContext("1", "admin"));
        return new GatewayReleaseArtifacts
        {
            OcelotJson = artifacts.OcelotJson.Content,
            ExtensionsJson = artifacts.ExtensionsJson.Content,
            ManifestJson = artifacts.ManifestJson.Content,
            AggregateHash = artifacts.AggregateHash.Value,
        };
    }

    private static PluginExecutionPlan Plan(string pluginId, string version, string digest) =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create(pluginId),
                    SemanticVersion.Parse(version),
                    digest,
                    RuntimeConfiguration.Empty),
            ],
            []);

    private sealed class TestRuntimePlugin(PluginManifest manifest) : IRuntimePlugin
    {
        public PluginManifest Manifest { get; } = manifest;

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
