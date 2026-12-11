using System.Security.Cryptography;
using System.Text;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;

namespace BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;

/// <summary>
/// The artifacts that make up one immutable Snapshot release.
/// </summary>
public enum SnapshotArtifactKind
{
    /// <summary>Standard Ocelot configuration.</summary>
    OcelotJson = 1,

    /// <summary>BitWrite Runtime extension metadata, including the serialized Execution Plan.</summary>
    ExtensionsJson = 2,

    /// <summary>The Plugin lock, artifact digests, and provenance.</summary>
    ManifestJson = 3,
}

/// <summary>
/// One immutable Snapshot artifact with its content digest.
/// </summary>
public sealed record SnapshotArtifact
{
    /// <summary>
    /// Initializes an artifact.
    /// </summary>
    /// <param name="kind">The artifact kind.</param>
    /// <param name="content">The canonical artifact content.</param>
    /// <exception cref="ArgumentException"><paramref name="content"/> is empty.</exception>
    public SnapshotArtifact(SnapshotArtifactKind kind, string content)
    {
        if (!Enum.IsDefined(kind))
        {
            throw new ArgumentException("A supported artifact kind is required.", nameof(kind));
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            throw new ArgumentException("Artifact content is required.", nameof(content));
        }

        Kind = kind;
        Content = content;
        Hash = HashContent(content);
    }

    /// <summary>The artifact kind.</summary>
    public SnapshotArtifactKind Kind { get; }

    /// <summary>The canonical artifact content.</summary>
    public string Content { get; }

    /// <summary>The SHA-256 digest of the UTF-8 content.</summary>
    public ConfigurationHash Hash { get; }

    /// <summary>The file name this artifact is distributed as.</summary>
    public string FileName => FileNameFor(Kind);

    /// <summary>The UTF-8 byte length of the content.</summary>
    public int ByteLength => Encoding.UTF8.GetByteCount(Content);

    /// <summary>
    /// The file name of an artifact kind.
    /// </summary>
    public static string FileNameFor(SnapshotArtifactKind kind) => kind switch
    {
        SnapshotArtifactKind.OcelotJson => "ocelot.json",
        SnapshotArtifactKind.ExtensionsJson => "bitwrite.extensions.json",
        SnapshotArtifactKind.ManifestJson => "manifest.json",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Computes the SHA-256 digest of UTF-8 text.
    /// </summary>
    public static ConfigurationHash HashContent(string content)
    {
        ArgumentNullException.ThrowIfNull(content);

        var bytes = Encoding.UTF8.GetBytes(content);
        return ConfigurationHash.FromBytes(SHA256.HashData(bytes));
    }
}

/// <summary>
/// The immutable three-artifact release of one Snapshot.
/// </summary>
/// <remarks>
/// <para>
/// The set is the release unit: the three artifacts are stored and verified
/// together and cannot be replaced independently. Each artifact carries its own
/// SHA-256 digest, and <see cref="AggregateHash"/> binds them all.
/// </para>
/// <para>
/// <b>Aggregate hash definition:</b>
/// <code>
/// SHA-256( UTF8(
///   "bitwrite.snapshot.artifacts/1\n" +
///   "ocelot.json:" + ocelotHash + "\n" +
///   "bitwrite.extensions.json:" + extensionsHash + "\n" +
///   "manifest.json:" + manifestHash ) )
/// </code>
/// It covers the format version marker and every artifact digest, so any change
/// to any artifact changes it.
/// </para>
/// </remarks>
public sealed class SnapshotArtifactSet
{
    /// <summary>The artifact format version this implementation produces and reads.</summary>
    public const int CurrentFormatVersion = 1;

    private const string AggregateHashPrefix = "bitwrite.snapshot.artifacts/1";

    private SnapshotArtifactSet(
        int formatVersion,
        SnapshotArtifact ocelotJson,
        SnapshotArtifact extensionsJson,
        SnapshotArtifact manifestJson)
    {
        FormatVersion = formatVersion;
        OcelotJson = ocelotJson;
        ExtensionsJson = extensionsJson;
        ManifestJson = manifestJson;
        AggregateHash = ComputeAggregateHash(formatVersion, ocelotJson.Hash, extensionsJson.Hash, manifestJson.Hash);
    }

    /// <summary>The artifact format version.</summary>
    public int FormatVersion { get; }

    /// <summary>The standard Ocelot configuration artifact.</summary>
    public SnapshotArtifact OcelotJson { get; }

    /// <summary>The BitWrite Runtime extension artifact.</summary>
    public SnapshotArtifact ExtensionsJson { get; }

    /// <summary>The manifest, lock, and provenance artifact.</summary>
    public SnapshotArtifact ManifestJson { get; }

    /// <summary>The hash binding the format version and all three artifacts.</summary>
    public ConfigurationHash AggregateHash { get; }

    /// <summary>Whether this format version is understood by the current implementation.</summary>
    public bool IsSupportedVersion => FormatVersion == CurrentFormatVersion;

    /// <summary>The artifacts in canonical order.</summary>
    public IReadOnlyList<SnapshotArtifact> Artifacts => [OcelotJson, ExtensionsJson, ManifestJson];

    /// <summary>
    /// Creates an artifact set from already canonical artifact content.
    /// </summary>
    /// <exception cref="DomainException">The format version is not supported.</exception>
    public static SnapshotArtifactSet Create(
        int formatVersion,
        string ocelotJson,
        string extensionsJson,
        string manifestJson)
    {
        if (formatVersion != CurrentFormatVersion)
        {
            throw new DomainException(
                $"Snapshot artifact format version {formatVersion} is not supported. " +
                $"Supported version: {CurrentFormatVersion}.",
                "UNSUPPORTED_SNAPSHOT_FORMAT_VERSION");
        }

        return new SnapshotArtifactSet(
            formatVersion,
            new SnapshotArtifact(SnapshotArtifactKind.OcelotJson, ocelotJson),
            new SnapshotArtifact(SnapshotArtifactKind.ExtensionsJson, extensionsJson),
            new SnapshotArtifact(SnapshotArtifactKind.ManifestJson, manifestJson));
    }

    /// <summary>Finds an artifact by kind.</summary>
    public SnapshotArtifact Get(SnapshotArtifactKind kind) => kind switch
    {
        SnapshotArtifactKind.OcelotJson => OcelotJson,
        SnapshotArtifactKind.ExtensionsJson => ExtensionsJson,
        SnapshotArtifactKind.ManifestJson => ManifestJson,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Recomputes the aggregate hash and compares it with the stored value.
    /// </summary>
    public bool VerifyAggregateHash() =>
        AggregateHash == ComputeAggregateHash(
            FormatVersion, OcelotJson.Hash, ExtensionsJson.Hash, ManifestJson.Hash);

    /// <summary>
    /// Verifies the aggregate hash against an independently stored expected value.
    /// </summary>
    /// <remarks>
    /// This is the check that detects tampering: the set's own hash is derived
    /// from its content, so only a hash persisted elsewhere can disagree.
    /// </remarks>
    public bool VerifyAggregateHash(ConfigurationHash expectedAggregateHash)
    {
        ArgumentNullException.ThrowIfNull(expectedAggregateHash);
        return VerifyAggregateHash() && AggregateHash == expectedAggregateHash;
    }

    private static ConfigurationHash ComputeAggregateHash(
        int formatVersion,
        ConfigurationHash ocelotHash,
        ConfigurationHash extensionsHash,
        ConfigurationHash manifestHash)
    {
        var descriptor = new StringBuilder()
            .Append(AggregateHashPrefix).Append('\n')
            .Append("ocelot.json:").Append(ocelotHash.Value).Append('\n')
            .Append("bitwrite.extensions.json:").Append(extensionsHash.Value).Append('\n')
            .Append("manifest.json:").Append(manifestHash.Value)
            .ToString();

        return ConfigurationHash.FromBytes(SHA256.HashData(Encoding.UTF8.GetBytes(descriptor)));
    }
}
