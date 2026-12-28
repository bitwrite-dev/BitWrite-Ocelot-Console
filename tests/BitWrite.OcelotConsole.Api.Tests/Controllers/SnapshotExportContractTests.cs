using BitWrite.OcelotConsole.Api.DTOs;
using BitWrite.OcelotConsole.Api.Mapping;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using FluentAssertions;
using Xunit;
using ApiSnapshotResponse = BitWrite.OcelotConsole.Api.DTOs.SnapshotResponse;
using AppExportSnapshotResponse = BitWrite.OcelotConsole.Application.UseCases.Snapshot.ExportSnapshotResponse;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

/// <summary>
/// The export is the complete immutable release; the ordinary snapshot
/// response stays lightweight.
/// </summary>
public class SnapshotExportContractTests
{
    [Fact]
    public void ExportMapping_IncludesAllThreeArtifactContents()
    {
        var artifacts = Artifacts();
        var hash = ConfigurationHash.FromString(new string('a', 64));
        var result = new AppExportSnapshotResponse(
            SnapshotVersion.From(4),
            hash,
            """{"Routes":[]}""",
            "json",
            artifacts);

        var mapped = SnapshotExportMapper.Map(result);

        mapped.Version.Should().Be(4);
        // Snapshot.Hash keeps its existing Ocelot-content meaning.
        mapped.Hash.Should().Be(hash.Value);
        mapped.Content.Should().Be("""{"Routes":[]}""");
        mapped.Format.Should().Be("json");
        mapped.ArtifactHash.Should().Be(artifacts.AggregateHash.Value);

        mapped.Artifacts.Should().NotBeNull();
        mapped.Artifacts!.FormatVersion.Should().Be(artifacts.FormatVersion);
        mapped.Artifacts.AggregateHash.Should().Be(artifacts.AggregateHash.Value);
        mapped.Artifacts.OcelotJson.Content.Should().Be(artifacts.OcelotJson.Content);
        mapped.Artifacts.ExtensionsJson.Content.Should().Be(artifacts.ExtensionsJson.Content);
        mapped.Artifacts.ManifestJson.Content.Should().Be(artifacts.ManifestJson.Content);
        mapped.Artifacts.OcelotJson.FileName.Should().Be("ocelot.json");
        mapped.Artifacts.ExtensionsJson.FileName.Should().Be("bitwrite.extensions.json");
        mapped.Artifacts.ManifestJson.FileName.Should().Be("manifest.json");
        mapped.Artifacts.ManifestJson.Sha256.Should().Be(artifacts.ManifestJson.Hash.Value);
    }

    [Fact]
    public void PreviewArtifactMapping_IncludesAllThreeArtifactContents()
    {
        var artifacts = Artifacts();

        var mapped = SnapshotExportMapper.MapArtifacts(artifacts);

        mapped.Should().NotBeNull();
        mapped!.OcelotJson.Content.Should().Be(artifacts.OcelotJson.Content);
        mapped.ExtensionsJson.Content.Should().Be(artifacts.ExtensionsJson.Content);
        mapped.ManifestJson.Content.Should().Be(artifacts.ManifestJson.Content);
        mapped.AggregateHash.Should().Be(artifacts.AggregateHash.Value);
    }

    [Fact]
    public void PreviewArtifactMapping_ArtifactLessPreviewReturnsNull()
    {
        SnapshotExportMapper.MapArtifacts(null).Should().BeNull();
    }

    [Fact]
    public void ExportMapping_ArtifactLessSnapshot_HasNullArtifacts()
    {
        var result = new AppExportSnapshotResponse(
            SnapshotVersion.From(1),
            ConfigurationHash.FromString(new string('b', 64)),
            "{}",
            "json",
            Artifacts: null);

        var mapped = SnapshotExportMapper.Map(result);

        mapped.Artifacts.Should().BeNull();
        mapped.ArtifactHash.Should().BeNull();
        mapped.Hash.Should().Be(new string('b', 64));
    }

    [Fact]
    public void OrdinarySnapshotResponse_RemainsLightweight()
    {
        typeof(ApiSnapshotResponse).GetProperty("Artifacts").Should().BeNull();
        typeof(ApiSnapshotResponse).GetProperty("ArtifactHash").Should().NotBeNull();
    }

    private static SnapshotArtifactSet Artifacts() =>
        SnapshotArtifactFactory.Create(
            """{"GlobalConfiguration":{},"Routes":[]}""",
            PluginExecutionPlan.Create(
                PluginExecutionPlan.CurrentContractVersion,
                "gateway-deployment-1",
                [],
                [new ServiceRoutePluginPlan("orders", [])]));
}
