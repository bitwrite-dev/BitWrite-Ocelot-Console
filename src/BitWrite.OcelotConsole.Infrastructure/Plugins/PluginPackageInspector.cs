using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

/// <summary>
/// Inspects the approved Version 1 package layout without loading or executing its assemblies.
/// Publisher signature verification is deliberately owned by PE-08.02.
/// </summary>
public sealed class PluginPackageInspector
{
    private const long MaximumPackageBytes = 100L * 1024 * 1024;
    private const long MaximumExpandedBytes = 256L * 1024 * 1024;
    private const string ManifestPath = "bitwrite/manifest.json";
    private const string RuntimePath = "bitwrite/runtime.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public async Task<InspectedPluginPackage> InspectAsync(
        Stream packageStream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packageStream);
        if (!packageStream.CanRead)
            throw new InvalidDataException("The Plugin package stream is not readable.");

        await using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await packageStream.ReadAsync(chunk, cancellationToken);
            if (read == 0)
                break;
            if (buffer.Length + read > MaximumPackageBytes)
                throw new InvalidDataException($"The Plugin package cannot exceed {MaximumPackageBytes} bytes.");
            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken);
        }
        if (buffer.Length == 0)
            throw new InvalidDataException("The Plugin package is empty.");

        var bytes = buffer.ToArray();
        var digest = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

        try
        {
            using var archiveStream = new MemoryStream(bytes, writable: false);
            using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read, leaveOpen: false);

            ValidateArchiveEntries(archive);
            var entries = archive.Entries.ToDictionary(
                entry => entry.FullName,
                StringComparer.OrdinalIgnoreCase);

            var nuspecs = archive.Entries
                .Where(entry => entry.FullName.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (nuspecs.Length != 1)
                throw new InvalidDataException("A Plugin package must contain exactly one .nuspec file.");

            var nuspec = await ReadNuspecAsync(nuspecs[0], cancellationToken);
            var manifest = await ReadJsonAsync<PluginManifest>(RequireEntry(entries, ManifestPath), cancellationToken);
            var runtime = await ReadJsonAsync<PluginRuntimeDescriptor>(RequireEntry(entries, RuntimePath), cancellationToken);

            var validation = PluginManifestValidator.Validate(manifest);
            if (!validation.IsValid)
            {
                var messages = string.Join("; ", validation.Diagnostics.Select(item => item.Message));
                throw new InvalidDataException($"The Plugin Manifest is invalid: {messages}");
            }

            if (string.IsNullOrWhiteSpace(nuspec.Id) ||
                !string.Equals(nuspec.Id, manifest.PackageId, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The Manifest packageId must match the NuGet .nuspec package ID.");

            if (!string.Equals(nuspec.Version, manifest.Version, StringComparison.Ordinal))
                throw new InvalidDataException("The Manifest version must exactly match the NuGet .nuspec version.");

            if (string.IsNullOrWhiteSpace(manifest.Id))
                throw new InvalidDataException("The Manifest Plugin ID is required.");

            if (!string.Equals(runtime.SchemaVersion, "1.0", StringComparison.Ordinal) ||
                !string.Equals(runtime.RuntimeContractVersion, "1.0", StringComparison.Ordinal))
                throw new InvalidDataException("The Plugin runtime descriptor schema or contract version is unsupported.");

            if (!string.Equals(runtime.TargetFramework, "net10.0", StringComparison.Ordinal))
                throw new InvalidDataException("The Plugin package target framework must be net10.0.");

            var entryAssemblyValue = runtime.EntryAssembly;
            if (string.IsNullOrWhiteSpace(entryAssemblyValue))
                throw new InvalidDataException("The runtime entryAssembly is required.");

            var entryAssembly = NormalizePackagePath(entryAssemblyValue);
            if (!entryAssembly.StartsWith("lib/net10.0/", StringComparison.Ordinal) ||
                !entryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The runtime entryAssembly must point to a DLL under lib/net10.0/.");

            _ = RequireEntry(entries, entryAssembly);
            _ = RequireEntry(entries, Path.ChangeExtension(entryAssembly, ".deps.json"));

            if (string.IsNullOrWhiteSpace(runtime.EntryType) ||
                runtime.EntryType.Contains(','))
                throw new InvalidDataException("The runtime entryType must be a fully qualified type name without an assembly-qualified suffix.");

            return new InspectedPluginPackage(
                nuspec.Id,
                nuspec.Version,
                manifest.Id!,
                manifest.Name!,
                manifest.Group,
                digest,
                bytes.LongLength,
                manifest,
                runtime);
        }
        catch (InvalidDataException)
        {
            throw;
        }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException or XmlException or ArgumentException)
        {
            throw new InvalidDataException("The Plugin package is malformed or does not match the Version 1 package layout.", exception);
        }
    }

    private static void ValidateArchiveEntries(ZipArchive archive)
    {
        if (archive.Entries.Count is 0 or > 2048)
            throw new InvalidDataException("The Plugin package contains an invalid number of archive entries.");

        long expandedBytes = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in archive.Entries)
        {
            var normalized = NormalizePackagePath(entry.FullName);
            if (!names.Add(normalized))
                throw new InvalidDataException($"The Plugin package contains a duplicate path '{normalized}'.");

            expandedBytes = checked(expandedBytes + entry.Length);
            if (entry.Length > 64L * 1024 * 1024 || expandedBytes > MaximumExpandedBytes)
                throw new InvalidDataException("The expanded Plugin package exceeds the allowed size.");
        }
    }

    private static string NormalizePackagePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith("/", StringComparison.Ordinal) ||
            path.Contains('\\') ||
            Path.IsPathRooted(path))
            throw new InvalidDataException("The Plugin package contains an unsafe archive path.");

        var normalizedPath = path.EndsWith("/", StringComparison.Ordinal)
            ? path[..^1]
            : path;
        var segments = normalizedPath.Split('/');
        if (segments.Length == 0 ||
            segments.Any(segment => segment is "." or ".." || segment.Length == 0 || segment.Contains(':')))
            throw new InvalidDataException("The Plugin package contains an unsafe archive path.");

        return string.Join('/', segments);
    }

    private static ZipArchiveEntry RequireEntry(
        IReadOnlyDictionary<string, ZipArchiveEntry> entries,
        string path)
    {
        if (!entries.TryGetValue(path, out var entry) || entry.FullName.EndsWith("/", StringComparison.Ordinal))
            throw new InvalidDataException($"The Plugin package is missing required file '{path}'.");
        return entry;
    }

    private static async Task<T> ReadJsonAsync<T>(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        return await JsonSerializer.DeserializeAsync<T>(stream, JsonOptions, cancellationToken)
            ?? throw new InvalidDataException($"Package metadata file '{entry.FullName}' is empty.");
    }

    private static async Task<NuspecMetadata> ReadNuspecAsync(
        ZipArchiveEntry entry,
        CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            Async = true,
            MaxCharactersInDocument = 1024 * 1024,
        });
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken);
        var metadata = document.Root?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "metadata");
        var id = metadata?.Elements().FirstOrDefault(element => element.Name.LocalName == "id")?.Value.Trim();
        var version = metadata?.Elements().FirstOrDefault(element => element.Name.LocalName == "version")?.Value.Trim();
        if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(version))
            throw new InvalidDataException("The NuGet .nuspec must declare package ID and version.");
        return new NuspecMetadata(id, version);
    }

    private sealed record NuspecMetadata(string Id, string Version);
}

public sealed record PluginRuntimeDescriptor(
    string? SchemaVersion,
    string? RuntimeContractVersion,
    string? TargetFramework,
    string? EntryAssembly,
    string? EntryType);

public sealed record InspectedPluginPackage(
    string PackageId,
    string PackageVersion,
    string PluginId,
    string PluginName,
    PluginGroup Group,
    string ContentDigest,
    long PackageSize,
    PluginManifest Manifest,
    PluginRuntimeDescriptor Runtime);
