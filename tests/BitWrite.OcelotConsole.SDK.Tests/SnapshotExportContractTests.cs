using System.Text.Json;
using BitWrite.OcelotConsole.SDK.Models.Responses;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.SDK.Tests;

/// <summary>
/// The SDK export model must represent the complete API export contract.
/// </summary>
public class SnapshotExportContractTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    [Fact]
    public void ExportResponse_DeserializesTheCompleteArtifactSet()
    {
        const string json = """
        {
          "version": 4,
          "hash": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
          "content": "{\"Routes\":[]}",
          "format": "json",
          "artifactHash": "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
          "artifacts": {
            "formatVersion": 1,
            "aggregateHash": "cccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc",
            "ocelotJson": { "fileName": "ocelot.json", "sha256": "1111", "byteLength": 13, "content": "{\"Routes\":[]}" },
            "extensionsJson": { "fileName": "bitwrite.extensions.json", "sha256": "2222", "byteLength": 20, "content": "{\"kind\":\"bitwrite.extensions\"}" },
            "manifestJson": { "fileName": "manifest.json", "sha256": "3333", "byteLength": 20, "content": "{\"kind\":\"bitwrite.manifest\"}" }
          }
        }
        """;

        var response = JsonSerializer.Deserialize<ExportSnapshotResponse>(json, Options);

        response.Should().NotBeNull();
        response!.Version.Should().Be(4);
        response.Hash.Should().Be(new string('a', 64));
        response.ArtifactHash.Should().Be(new string('c', 64));
        response.Artifacts.Should().NotBeNull();
        response.Artifacts!.FormatVersion.Should().Be(1);
        response.Artifacts.AggregateHash.Should().Be(new string('c', 64));
        response.Artifacts.OcelotJson.Content.Should().Be("""{"Routes":[]}""");
        response.Artifacts.ExtensionsJson.Content.Should().Be("""{"kind":"bitwrite.extensions"}""");
        response.Artifacts.ManifestJson.Content.Should().Be("""{"kind":"bitwrite.manifest"}""");
        response.Artifacts.ManifestJson.FileName.Should().Be("manifest.json");
    }

    [Fact]
    public void ExportResponse_ArtifactLessSnapshot_HasNullArtifacts()
    {
        const string json = """
        { "version": 1, "hash": "aa", "content": "{}", "format": "json", "artifactHash": null, "artifacts": null }
        """;

        var response = JsonSerializer.Deserialize<ExportSnapshotResponse>(json, Options);

        response!.Artifacts.Should().BeNull();
        response.ArtifactHash.Should().BeNull();
    }

    [Fact]
    public void SnapshotResponse_DeserializesArtifactHash()
    {
        const string json = """
        {
          "version": 1, "hash": "aa", "content": "{}", "status": "Ready", "createdBy": "operator",
          "createdAt": "2026-01-01T00:00:00Z", "publishedAt": null, "archivedAt": null,
          "artifactHash": "bb"
        }
        """;

        var response = JsonSerializer.Deserialize<SnapshotResponse>(json, Options);

        response!.ArtifactHash.Should().Be("bb");
    }
}
