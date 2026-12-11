using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

public class CompareSnapshotsQueryHandler
{
    private readonly ISnapshotRepository _snapshotRepository;

    public CompareSnapshotsQueryHandler(ISnapshotRepository snapshotRepository)
    {
        _snapshotRepository = snapshotRepository;
    }

    public async Task<CompareSnapshotsResponse?> HandleAsync(CompareSnapshotsQuery query, CancellationToken cancellationToken = default)
    {
        var snapshotA = await _snapshotRepository.GetAsync(query.VersionA, cancellationToken);
        var snapshotB = await _snapshotRepository.GetAsync(query.VersionB, cancellationToken);

        if (snapshotA == null || snapshotB == null)
            return null;

        var differences = new List<string>();

        if (snapshotA.Content != snapshotB.Content)
        {
            differences.Add("Content differs");
        }

        if (snapshotA.Hash != snapshotB.Hash)
        {
            differences.Add($"Hash differs: A={snapshotA.Hash}, B={snapshotB.Hash}");
        }

        // The Ocelot content hash cannot see the Runtime artifacts, so a Release
        // that differs only in bitwrite.extensions.json or manifest.json would
        // otherwise compare as identical.
        if (snapshotA.Artifacts is null && snapshotB.Artifacts is not null)
        {
            differences.Add("Artifacts differ: B has an artifact set and A does not");
        }
        else if (snapshotA.Artifacts is not null && snapshotB.Artifacts is null)
        {
            differences.Add("Artifacts differ: A has an artifact set and B does not");
        }
        else if (snapshotA.Artifacts is not null && snapshotB.Artifacts is not null)
        {
            if (snapshotA.Artifacts.AggregateHash != snapshotB.Artifacts.AggregateHash)
            {
                differences.Add(
                    $"Artifact set differs: A={snapshotA.Artifacts.AggregateHash}, " +
                    $"B={snapshotB.Artifacts.AggregateHash}");
            }

            foreach (var kind in new[]
                     {
                         BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.SnapshotArtifactKind.OcelotJson,
                         BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.SnapshotArtifactKind.ExtensionsJson,
                         BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.SnapshotArtifactKind.ManifestJson,
                     })
            {
                var artifactA = snapshotA.Artifacts.Get(kind);
                var artifactB = snapshotB.Artifacts.Get(kind);
                if (!string.Equals(artifactA.Content, artifactB.Content, StringComparison.Ordinal))
                {
                    differences.Add($"Artifact '{artifactA.FileName}' differs");
                }
            }
        }

        if (snapshotA.Status != snapshotB.Status)
        {
            differences.Add($"Status differs: A={snapshotA.Status}, B={snapshotB.Status}");
        }

        if (snapshotA.CreatedBy != snapshotB.CreatedBy)
        {
            differences.Add($"CreatedBy differs: A={snapshotA.CreatedBy}, B={snapshotB.CreatedBy}");
        }

        return new CompareSnapshotsResponse(
            query.VersionA,
            query.VersionB,
            differences
        );
    }
}
