using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using FluentAssertions;

namespace BitWrite.OcelotConsole.Domain.Tests.Aggregates;

/// <summary>
/// The three-artifact Snapshot release: canonical JSON, artifact digests, and
/// the explicitly defined aggregate hash.
/// </summary>
public class SnapshotArtifactsTests
{
    private const string Ocelot = """{"GlobalConfiguration":{"BaseUrl":"http://localhost"},"Routes":[]}""";
    private const string Extensions = """{"kind":"bitwrite.extensions","plan":{"contractVersion":1}}""";
    private const string Manifest = """{"kind":"bitwrite.manifest","plugins":[]}""";

    [Fact]
    public void CanonicalJson_SortsObjectKeys_AndRemovesWhitespace()
    {
        var canonical = CanonicalJson.Canonicalize(
            """{ "b": 1, "a": { "z": true, "y": null }, "c": [ 3, 1 ] }""");

        canonical.Should().Be("""{"a":{"y":null,"z":true},"b":1,"c":[3,1]}""");
    }

    [Fact]
    public void CanonicalJson_IsIdempotent()
    {
        var once = CanonicalJson.Canonicalize("""{ "b": { "d": 2, "c": 1 }, "a": [] }""");

        CanonicalJson.Canonicalize(once).Should().Be(once);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("{ truncated")]
    public void CanonicalJson_RejectsMissingOrInvalidJson(string json)
    {
        var act = () => CanonicalJson.Canonicalize(json);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ArtifactHash_IsTheSha256OfTheUtf8Content()
    {
        // Independently computed: printf '%s' '{"Routes":[]}' | sha256sum
        SnapshotArtifact.HashContent("""{"Routes":[]}""").Value.Should()
            .Be("6e4b2ef77697cbf071228737194b10387ffb0d72b0ec769c7f4fbd80c9b4cf21");
    }

    [Fact]
    public void ArtifactSet_AggregateHashIsStableForTheSameArtifacts()
    {
        var first = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);
        var second = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);

        first.AggregateHash.Should().Be(second.AggregateHash);
        first.VerifyAggregateHash().Should().BeTrue();
    }

    [Fact]
    public void ArtifactSet_AggregateHashChangesWhenAnyArtifactChanges()
    {
        var baseline = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);

        SnapshotArtifactSet.Create(1, Ocelot + " ", Extensions, Manifest).AggregateHash
            .Should().NotBe(baseline.AggregateHash);
        SnapshotArtifactSet.Create(1, Ocelot, Extensions + " ", Manifest).AggregateHash
            .Should().NotBe(baseline.AggregateHash);
        SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest + " ").AggregateHash
            .Should().NotBe(baseline.AggregateHash);
    }

    [Fact]
    public void SnapshotCreate_RejectsAnOcelotArtifactMismatch()
    {
        var artifacts = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);

        var act = () => Snapshot.Create(
            Ocelot + " ",
            ConfigurationHash.FromString(new string('a', 64)),
            SnapshotVersion.From(1),
            "admin",
            artifacts: artifacts);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("SNAPSHOT_ARTIFACT_OCELOT_MISMATCH");
    }

    [Fact]
    public void SnapshotReconstitute_RejectsAnOcelotArtifactMismatch()
    {
        var artifacts = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);

        var act = () => Snapshot.Reconstitute(
            Ocelot + " ",
            ConfigurationHash.FromString(new string('a', 64)),
            SnapshotVersion.From(1),
            SnapshotStatus.Ready,
            "admin",
            DateTimeOffset.UnixEpoch,
            artifacts: artifacts);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("SNAPSHOT_ARTIFACT_OCELOT_MISMATCH");
    }

    [Fact]
    public void SnapshotCreate_AcceptsMatchingOcelotArtifact()
    {
        var artifacts = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);

        var snapshot = Snapshot.Create(
            Ocelot,
            ConfigurationHash.FromString(new string('a', 64)),
            SnapshotVersion.From(1),
            "admin",
            artifacts: artifacts);

        snapshot.Artifacts.Should().BeSameAs(artifacts);
        snapshot.Content.Should().Be(artifacts.OcelotJson.Content);
    }

    [Fact]
    public void SnapshotCreate_WithoutArtifacts_KeepsExistingBehavior()
    {
        var snapshot = Snapshot.Create(
            Ocelot,
            ConfigurationHash.FromString(new string('a', 64)),
            SnapshotVersion.From(1),
            "admin");

        snapshot.Artifacts.Should().BeNull();
        snapshot.Content.Should().Be(Ocelot);
    }

    [Fact]
    public void ArtifactSet_VerifiesTheAggregateHashAgainstAnExpectedValue()
    {
        var artifacts = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);

        artifacts.VerifyAggregateHash(artifacts.AggregateHash).Should().BeTrue();
        artifacts.VerifyAggregateHash(
            BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.ConfigurationHash
                .FromString(new string('0', 64))).Should().BeFalse();
    }

    [Fact]
    public void ArtifactSet_RejectsIncompleteArtifacts()
    {
        var act = () => SnapshotArtifactSet.Create(1, Ocelot, Extensions, "   ");

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ArtifactSet_RejectsUnsupportedFormatVersion()
    {
        var act = () => SnapshotArtifactSet.Create(2, Ocelot, Extensions, Manifest);

        act.Should().Throw<DomainException>()
            .Which.ErrorCode.Should().Be("UNSUPPORTED_SNAPSHOT_FORMAT_VERSION");
    }

    [Fact]
    public void ArtifactSet_ExposesTheThreeArtifactsInCanonicalOrder()
    {
        var artifacts = SnapshotArtifactSet.Create(1, Ocelot, Extensions, Manifest);

        artifacts.Artifacts.Select(artifact => artifact.FileName).Should().Equal(
            "ocelot.json",
            "bitwrite.extensions.json",
            "manifest.json");
        artifacts.IsSupportedVersion.Should().BeTrue();
        artifacts.Get(SnapshotArtifactKind.ManifestJson).Content.Should().Be(Manifest);
    }
}
