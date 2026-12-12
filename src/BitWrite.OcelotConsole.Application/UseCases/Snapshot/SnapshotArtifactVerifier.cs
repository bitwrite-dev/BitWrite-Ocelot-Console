using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Gateway.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Snapshot;

/// <summary>
/// The outcome of verifying one artifact set.
/// </summary>
public sealed record SnapshotArtifactVerificationResult(
    bool IsValid,
    IReadOnlyList<string> Errors);

/// <summary>
/// Verifies the internal integrity of a Snapshot artifact set.
/// </summary>
/// <remarks>
/// <para>
/// The set's per-artifact hashes are derived from content, so this verifier
/// checks what can disagree: the aggregate hash against an independently stored
/// value, the manifest's recorded digests against the actual artifacts, and the
/// manifest's structural consistency.
/// </para>
/// <para>
/// A <see langword="null"/> artifact set is reported as valid: whether a
/// Snapshot without artifacts may be published or applied is a boundary owned
/// by the caller (temporarily permissive until PE-05.03 generates artifacts
/// end-to-end).
/// </para>
/// <para>
/// This does not prove that Plugin code implements its Manifest declarations,
/// and it does not retrieve or hash package bytes; that belongs to package
/// distribution verification.
/// </para>
/// </remarks>
public static class SnapshotArtifactVerifier
{
    /// <summary>
    /// Verifies an artifact set.
    /// </summary>
    /// <param name="artifacts">The set, or <see langword="null"/> when absent.</param>
    /// <param name="expectedAggregateHash">
    /// An independently stored aggregate hash, when the caller has one.
    /// </param>
    /// <param name="expectedOcelotContent">
    /// The Snapshot's own Ocelot content, when the caller has it. The artifact
    /// <c>ocelot.json</c> must be identical to it: the Snapshot hash covers one
    /// and the manifest covers the other.
    /// </param>
    public static SnapshotArtifactVerificationResult Verify(
        SnapshotArtifactSet? artifacts,
        string? expectedAggregateHash = null,
        string? expectedOcelotContent = null)
    {
        if (artifacts is null)
        {
            return new SnapshotArtifactVerificationResult(true, []);
        }

        var errors = new List<string>();

        if (!artifacts.IsSupportedVersion)
        {
            errors.Add(
                $"Unsupported Snapshot artifact format version {artifacts.FormatVersion}.");
        }

        if (!artifacts.VerifyAggregateHash())
        {
            errors.Add("The artifact set aggregate hash is inconsistent with its artifacts.");
        }

        if (!string.IsNullOrWhiteSpace(expectedAggregateHash) &&
            !artifacts.VerifyAggregateHash(
                BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.ConfigurationHash
                    .FromString(expectedAggregateHash)))
        {
            errors.Add(
                "The artifact set aggregate hash does not match the independently stored value.");
        }

        if (expectedOcelotContent is not null &&
            !string.Equals(expectedOcelotContent, artifacts.OcelotJson.Content, StringComparison.Ordinal))
        {
            errors.Add(
                "The Snapshot Ocelot content does not match the ocelot.json artifact content.");
        }

        VerifyManifest(artifacts, errors);

        var shared = GatewayReleaseVerifier.VerifyArtifacts(new GatewayReleaseArtifacts
        {
            OcelotJson = artifacts.OcelotJson.Content,
            ExtensionsJson = artifacts.ExtensionsJson.Content,
            ManifestJson = artifacts.ManifestJson.Content,
            AggregateHash = expectedAggregateHash,
        });

        errors.AddRange(shared.Diagnostics);

        return new SnapshotArtifactVerificationResult(errors.Count == 0, errors);
    }

    private static void VerifyManifest(SnapshotArtifactSet artifacts, List<string> errors)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(artifacts.ManifestJson.Content);
        }
        catch (JsonException)
        {
            errors.Add("The manifest artifact is not valid JSON.");
            return;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errors.Add("The manifest artifact must be a JSON object.");
                return;
            }

            if (!root.TryGetProperty("formatVersion", out var formatVersion) ||
                formatVersion.ValueKind != JsonValueKind.Number ||
                formatVersion.GetInt32() != artifacts.FormatVersion)
            {
                errors.Add("The manifest format version does not match the artifact set.");
            }

            var recorded = new Dictionary<string, (string Digest, int Length)>(StringComparer.Ordinal);
            if (!root.TryGetProperty("artifacts", out var artifactArray) ||
                artifactArray.ValueKind != JsonValueKind.Array)
            {
                errors.Add("The manifest must record the artifact digests.");
            }
            else
            {
                foreach (var entry in artifactArray.EnumerateArray())
                {
                    var fileName = entry.TryGetProperty("fileName", out var name) &&
                                   name.ValueKind == JsonValueKind.String
                        ? name.GetString()
                        : null;
                    var digest = entry.TryGetProperty("sha256", out var hash) &&
                                 hash.ValueKind == JsonValueKind.String
                        ? hash.GetString()
                        : null;
                    var length = entry.TryGetProperty("byteLength", out var bytes) &&
                                 bytes.ValueKind == JsonValueKind.Number
                        ? bytes.GetInt32()
                        : -1;

                    if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(digest))
                    {
                        errors.Add("The manifest contains an incomplete artifact digest entry.");
                        continue;
                    }

                    if (!recorded.TryAdd(fileName, (digest, length)))
                    {
                        errors.Add($"The manifest records artifact '{fileName}' more than once.");
                    }
                }
            }

            if (recorded.Count > 0)
            {
                foreach (var artifact in new[] { artifacts.OcelotJson, artifacts.ExtensionsJson })
                {
                    if (!recorded.TryGetValue(artifact.FileName, out var entry))
                    {
                        errors.Add($"The manifest does not record artifact '{artifact.FileName}'.");
                    }
                    else if (!string.Equals(entry.Digest, artifact.Hash.Value, StringComparison.OrdinalIgnoreCase))
                    {
                        errors.Add(
                            $"Artifact '{artifact.FileName}' does not match the digest recorded in the manifest.");
                    }
                    else if (entry.Length != artifact.ByteLength)
                    {
                        errors.Add(
                            $"Artifact '{artifact.FileName}' does not match the length recorded in the manifest.");
                    }
                }
            }

            if (root.TryGetProperty("plugins", out var plugins) && plugins.ValueKind == JsonValueKind.Array)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var plugin in plugins.EnumerateArray())
                {
                    var id = plugin.TryGetProperty("pluginId", out var value) &&
                             value.ValueKind == JsonValueKind.String
                        ? value.GetString()
                        : null;

                    if (string.IsNullOrWhiteSpace(id))
                    {
                        errors.Add("The manifest contains a Plugin lock entry without a Plugin ID.");
                        continue;
                    }

                    if (!seen.Add(id))
                    {
                        errors.Add($"The manifest locks Plugin '{id}' more than once.");
                    }
                }
            }
        }
    }
}
