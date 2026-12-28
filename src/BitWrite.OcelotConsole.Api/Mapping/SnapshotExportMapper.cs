using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using ApiDtos = BitWrite.OcelotConsole.Api.DTOs;
using AppSnapshot = BitWrite.OcelotConsole.Application.UseCases.Snapshot;

namespace BitWrite.OcelotConsole.Api.Mapping;

/// <summary>
/// Maps the Application export result onto the API export contract.
/// </summary>
/// <remarks>
/// Exists so the mapping can be verified directly: dropping the artifact set
/// here would make the export indistinguishable from a single-file Snapshot.
/// </remarks>
public static class SnapshotExportMapper
{
    public static ApiDtos.ExportSnapshotResponse Map(AppSnapshot.ExportSnapshotResponse result)
    {
        ArgumentNullException.ThrowIfNull(result);

        var artifacts = result.Artifacts;

        return new ApiDtos.ExportSnapshotResponse(
            result.Version.Value,
            result.Hash.Value,
            result.Content,
            result.Format,
            artifacts?.AggregateHash.Value,
            MapArtifacts(artifacts));
    }

    public static ApiDtos.SnapshotArtifactSetResponse? MapArtifacts(SnapshotArtifactSet? artifacts) =>
        artifacts is null
            ? null
            : new ApiDtos.SnapshotArtifactSetResponse(
                artifacts.FormatVersion,
                artifacts.AggregateHash.Value,
                ToResponse(artifacts.OcelotJson),
                ToResponse(artifacts.ExtensionsJson),
                ToResponse(artifacts.ManifestJson));

    private static ApiDtos.SnapshotArtifactResponse ToResponse(SnapshotArtifact artifact) =>
        new(artifact.FileName, artifact.Hash.Value, artifact.ByteLength, artifact.Content);
}
