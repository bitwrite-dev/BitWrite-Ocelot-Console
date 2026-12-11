using System.Text;
using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// One Plugin lock entry: the exact package a Snapshot requires.
/// </summary>
public sealed record PluginLockEntry(
    string PluginId,
    string PackageVersion,
    string ContentDigest);

/// <summary>
/// Optional provenance recorded in the manifest.
/// </summary>
public sealed record SnapshotManifestContext(
    string? SourceRevision = null,
    string? CreatedBy = null,
    DateTimeOffset? CreatedAt = null);

/// <summary>
/// Builds the <c>manifest.json</c> artifact: the Plugin lock, artifact digests,
/// and provenance.
/// </summary>
/// <remarks>
/// The manifest locks only the Plugins present in the Execution Plan. It never
/// discovers Plugins independently; the plan is the authority. It does not
/// contain its own digest (it cannot hash itself); the artifact-set aggregate
/// hash in <see cref="SnapshotArtifactSet"/> covers it.
/// </remarks>
public static class SnapshotManifestBuilder
{
    /// <summary>The schema version of the manifest artifact.</summary>
    public const string SchemaVersion = "1.0";

    /// <summary>The artifact kind marker.</summary>
    public const string Kind = "bitwrite.manifest";

    /// <summary>
    /// Builds the canonical manifest content.
    /// </summary>
    /// <param name="plan">The plan the Snapshot was built from.</param>
    /// <param name="ocelot">The Ocelot artifact.</param>
    /// <param name="extensions">The extensions artifact.</param>
    /// <param name="context">Optional provenance.</param>
    public static string Build(
        PluginExecutionPlan plan,
        SnapshotArtifact ocelot,
        SnapshotArtifact extensions,
        SnapshotManifestContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(ocelot);
        ArgumentNullException.ThrowIfNull(extensions);

        var lockEntries = LockPlugins(plan);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            writer.WriteStartObject();
            writer.WriteString("kind", Kind);
            writer.WriteString("schemaVersion", SchemaVersion);
            writer.WriteNumber("formatVersion", SnapshotArtifactSet.CurrentFormatVersion);
            writer.WriteNumber("planContractVersion", plan.ContractVersion);
            writer.WriteString("gatewayDeploymentId", plan.GatewayDeploymentId);

            if (!string.IsNullOrWhiteSpace(context?.SourceRevision))
            {
                writer.WriteString("sourceRevision", context.SourceRevision);
            }

            if (!string.IsNullOrWhiteSpace(context?.CreatedBy))
            {
                writer.WriteString("createdBy", context.CreatedBy);
            }

            if (context?.CreatedAt is { } createdAt)
            {
                writer.WriteString("createdAt", createdAt.ToString("O"));
            }

            writer.WritePropertyName("artifacts");
            writer.WriteStartArray();
            WriteArtifact(writer, ocelot);
            WriteArtifact(writer, extensions);
            writer.WriteEndArray();

            writer.WritePropertyName("plugins");
            writer.WriteStartArray();
            foreach (var entry in lockEntries)
            {
                writer.WriteStartObject();
                writer.WriteString("pluginId", entry.PluginId);
                writer.WriteString("packageVersion", entry.PackageVersion);
                writer.WriteString("contentDigest", entry.ContentDigest);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        return CanonicalJson.Canonicalize(Encoding.UTF8.GetString(stream.ToArray()));
    }

    /// <summary>
    /// Extracts the unique Plugin lock from a plan.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The same Plugin appears with different package identity in the plan.
    /// </exception>
    public static IReadOnlyList<PluginLockEntry> LockPlugins(PluginExecutionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var locked = new SortedDictionary<string, PluginLockEntry>(StringComparer.Ordinal);

        var entries = plan.GatewayPlugins
            .Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins));

        foreach (var entry in entries)
        {
            var candidate = new PluginLockEntry(
                entry.PluginId.Value,
                entry.PackageVersion.ToString(),
                entry.ContentDigest);

            if (locked.TryGetValue(candidate.PluginId, out var existing))
            {
                if (existing != candidate)
                {
                    throw new InvalidOperationException(
                        $"Plugin '{candidate.PluginId}' appears with conflicting package identity " +
                        $"('{existing.PackageVersion}'/'{existing.ContentDigest}' versus " +
                        $"'{candidate.PackageVersion}'/'{candidate.ContentDigest}').");
                }

                continue;
            }

            locked.Add(candidate.PluginId, candidate);
        }

        return locked.Values.ToArray();
    }

    private static void WriteArtifact(Utf8JsonWriter writer, SnapshotArtifact artifact)
    {
        writer.WriteStartObject();
        writer.WriteString("fileName", artifact.FileName);
        writer.WriteString("sha256", artifact.Hash.Value);
        writer.WriteNumber("byteLength", artifact.ByteLength);
        writer.WriteEndObject();
    }
}
