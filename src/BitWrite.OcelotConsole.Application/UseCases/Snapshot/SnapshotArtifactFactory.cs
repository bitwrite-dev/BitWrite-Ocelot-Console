using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// Assembles one immutable three-artifact Snapshot release from the Ocelot
/// configuration and the immutable Execution Plan.
/// </summary>
/// <remarks>
/// This is a pure assembly step owned by PE-05.01. It does not build the plan
/// (PE-04.06 owns the plan builder and its PE-05.02 capture input), does not
/// decide which Plugins are active, and does not apply or distribute the
/// artifacts (PE-05 Node work).
/// </remarks>
public static class SnapshotArtifactFactory
{
    /// <summary>
    /// Creates the artifact set.
    /// </summary>
    /// <param name="ocelotJson">The standard Ocelot configuration document.</param>
    /// <param name="plan">The immutable Execution Plan for the same revision.</param>
    /// <param name="context">Optional manifest provenance.</param>
    /// <returns>The immutable artifact set.</returns>
    /// <exception cref="ArgumentException"><paramref name="ocelotJson"/> is empty or invalid JSON.</exception>
    public static SnapshotArtifactSet Create(
        string ocelotJson,
        PluginExecutionPlan plan,
        SnapshotManifestContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(plan);

        // The Ocelot artifact is the standard Ocelot document exactly as the
        // product's Ocelot canonicalizer produced it. It must not be re-serialized
        // by a second canonicalizer: the Snapshot content and this artifact are
        // the same document and the Domain rejects them differing.
        try
        {
            using var _ = System.Text.Json.JsonDocument.Parse(ocelotJson);
        }
        catch (System.Text.Json.JsonException exception)
        {
            throw new ArgumentException(
                "The Ocelot configuration must be valid JSON.",
                nameof(ocelotJson),
                exception);
        }

        var ocelot = new SnapshotArtifact(
            SnapshotArtifactKind.OcelotJson,
            ocelotJson);

        var extensions = new SnapshotArtifact(
            SnapshotArtifactKind.ExtensionsJson,
            PluginExecutionPlanSerializer.Serialize(plan));

        var manifest = new SnapshotArtifact(
            SnapshotArtifactKind.ManifestJson,
            SnapshotManifestBuilder.Build(plan, ocelot, extensions, context));

        return SnapshotArtifactSet.Create(
            SnapshotArtifactSet.CurrentFormatVersion,
            ocelot.Content,
            extensions.Content,
            manifest.Content);
    }
}
