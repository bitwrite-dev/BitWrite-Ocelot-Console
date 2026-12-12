using BitWrite.OcelotConsole.Gateway.Abstractions;
using SnapshotAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// Maps the Control Plane Snapshot aggregate onto the host-neutral release
/// artifact input shared with the Gateway Node.
/// </summary>
public static class SnapshotReleaseArtifacts
{
    /// <summary>
    /// Creates the verifier input, or <see langword="null"/> when the Snapshot has no artifact set.
    /// </summary>
    public static GatewayReleaseArtifacts? FromSnapshot(SnapshotAggregate snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        if (snapshot.Artifacts is not { } artifacts)
        {
            return null;
        }

        return new GatewayReleaseArtifacts
        {
            OcelotJson = artifacts.OcelotJson.Content,
            ExtensionsJson = artifacts.ExtensionsJson.Content,
            ManifestJson = artifacts.ManifestJson.Content,
            AggregateHash = artifacts.AggregateHash.Value,
        };
    }
}
