using System.ComponentModel.DataAnnotations;

namespace BitWrite.OcelotConsole.SDK.Models.Responses;

public record SnapshotResponse(
    int Version,
    string Hash,
    string Content,
    string Status,
    string CreatedBy,
    DateTimeOffset CreatedAt,
    DateTimeOffset? PublishedAt,
    DateTimeOffset? ArchivedAt,
    string? ArtifactHash = null
);

public record SnapshotListResponse(
    List<SnapshotResponse> Snapshots,
    int TotalCount,
    int Page,
    int PageSize
);

public record SnapshotValidationResponse(
    bool IsValid,
    List<string> Errors
);

public record SnapshotCompareResponse(
    int VersionA,
    int VersionB,
    List<string> Differences
);

public record CloneSnapshotResponse(
    int NewVersion,
    int ClonedFromVersion,
    string Name
);

/// <summary>
/// The complete immutable release returned by the export endpoint.
/// </summary>
public record ExportSnapshotResponse(
    int Version,
    string Hash,
    string Content,
    string Format,
    string? ArtifactHash,
    SnapshotArtifactSetResponse? Artifacts
);

public record SnapshotArtifactSetResponse(
    int FormatVersion,
    string AggregateHash,
    SnapshotArtifactResponse OcelotJson,
    SnapshotArtifactResponse ExtensionsJson,
    SnapshotArtifactResponse ManifestJson
);

public record SnapshotArtifactResponse(
    string FileName,
    string Sha256,
    int ByteLength,
    string Content
);

public record SnapshotDeploymentResponse(
    string PublicationId,
    int SnapshotVersion,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? CompletedAt,
    string? FailureReason
);
