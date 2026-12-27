using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.IO.Compression;
using System.Text;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed class PluginPackageStore : IPluginConfigurationSchemaProvider
{
    private const long MaximumPackageBytes = 100L * 1024 * 1024;
    private const string IndexKey = "ocelot:index:plugin-packages";
    private const string ImportScript = """
        local existing = redis.call('GET', KEYS[1])
        if existing then
          local metadata = cjson.decode(existing)
          if metadata.contentDigest ~= ARGV[1] then return 0 end
          redis.call('SADD', KEYS[2], ARGV[2])
          return 2
        end
        redis.call('SET', KEYS[1], ARGV[3])
        redis.call('SADD', KEYS[2], ARGV[2])
        return 1
        """;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDatabase _database;
    private readonly string _root;
    private readonly PluginPackageInspector _inspector;

    public PluginPackageStore(IConnectionMultiplexer connection, string storageRoot, PluginPackageInspector inspector)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(storageRoot);
        _database = connection.GetDatabase();
        _root = Path.GetFullPath(storageRoot);
        _inspector = inspector ?? throw new ArgumentNullException(nameof(inspector));
    }

    public async Task<PluginPackageMetadata> ImportAsync(Stream source, string importedBy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(importedBy);
        if (!source.CanRead) throw new InvalidDataException("Package stream is not readable.");
        Directory.CreateDirectory(_root);
        var temp = Path.Combine(_root, $".{Guid.NewGuid():N}.upload");
        try
        {
            await using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var buffer = new byte[81920];
                long total = 0;
                while (true)
                {
                    var count = await source.ReadAsync(buffer, cancellationToken);
                    if (count == 0) break;
                    total += count;
                    if (total > MaximumPackageBytes) throw new InvalidDataException("The Plugin package cannot exceed 100 MB.");
                    await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                }
                if (total == 0) throw new InvalidDataException("The Plugin package is empty.");
            }

            InspectedPluginPackage inspected;
            await using (var input = File.OpenRead(temp))
                inspected = await _inspector.InspectAsync(input, cancellationToken);

            var contentPath = ContentPath(inspected.ContentDigest);
            Directory.CreateDirectory(Path.GetDirectoryName(contentPath)!);
            if (File.Exists(contentPath))
            {
                await VerifyAsync(contentPath, inspected.ContentDigest, cancellationToken);
                File.Delete(temp);
            }
            else
            {
                try { File.Move(temp, contentPath); }
                catch (IOException) when (File.Exists(contentPath))
                {
                    await VerifyAsync(contentPath, inspected.ContentDigest, cancellationToken);
                    File.Delete(temp);
                }
            }

            var metadata = new PluginPackageMetadata(
                inspected.PackageId, inspected.PackageVersion, inspected.PluginId, inspected.PluginName,
                inspected.Group.ToString(), inspected.ContentDigest, inspected.PackageSize, importedBy,
                DateTimeOffset.UtcNow, inspected.Manifest, inspected.Runtime);

            var identity = Identity(inspected.PackageId, inspected.PackageVersion);
            var result = (long)await _database.ScriptEvaluateAsync(
                ImportScript,
                [MetadataKey(inspected.PackageId, inspected.PackageVersion), IndexKey],
                [inspected.ContentDigest, identity, JsonSerializer.Serialize(metadata, JsonOptions)]);
            return result switch
            {
                1 => metadata,
                2 => await GetAsync(inspected.PackageId, inspected.PackageVersion, cancellationToken)
                    ?? throw new InvalidOperationException("Existing package metadata is unavailable."),
                0 => throw new InvalidOperationException("This PackageId/version already exists with different content; package versions are immutable."),
                _ => throw new InvalidOperationException("Could not store Plugin package metadata.")
            };
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public Task<IReadOnlyList<PluginPackageMetadata>> ListAsync(CancellationToken cancellationToken = default) =>
        ListAsync(null, null, null, cancellationToken);

    public async Task<IReadOnlyList<PluginPackageMetadata>> ListAsync(
        string? pluginId,
        string? packageVersion,
        string? digest,
        CancellationToken cancellationToken = default)
    {
        var ids = await _database.SetMembersAsync(IndexKey);
        if (ids.Length == 0) return [];
        var keys = ids.Select(x => (RedisKey)$"ocelot:plugin-package:{x}").ToArray();
        var values = await _database.StringGetAsync(keys);
        var items = new List<PluginPackageMetadata>(values.Length);
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!value.IsNullOrEmpty && JsonSerializer.Deserialize<PluginPackageMetadata>(value.ToString(), JsonOptions) is { } item)
                items.Add(item);
        }

        IEnumerable<PluginPackageMetadata> filtered = items;
        if (!string.IsNullOrWhiteSpace(pluginId))
            filtered = filtered.Where(item => string.Equals(item.PluginId, pluginId, StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(packageVersion))
            filtered = filtered.Where(item => string.Equals(item.PackageVersion, packageVersion, StringComparison.Ordinal));
        if (!string.IsNullOrWhiteSpace(digest))
            filtered = filtered.Where(item => string.Equals(item.ContentDigest, digest, StringComparison.OrdinalIgnoreCase));

        return filtered.OrderBy(x => x.PackageId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.PackageVersion, StringComparer.Ordinal).ToArray();
    }

    public async Task<PluginPackageMetadata?> GetAsync(string packageId, string packageVersion, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageVersion);
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _database.StringGetAsync(MetadataKey(packageId, packageVersion));
        return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<PluginPackageMetadata>(value.ToString(), JsonOptions);
    }

    public async Task<string?> GetContentPathAsync(string packageId, string packageVersion, CancellationToken cancellationToken = default)
    {
        var metadata = await GetAsync(packageId, packageVersion, cancellationToken);
        if (metadata is null) return null;
        var path = ContentPath(metadata.ContentDigest);
        if (!File.Exists(path)) throw new FileNotFoundException("Stored Plugin package content is missing.", path);
        await VerifyAsync(path, metadata.ContentDigest, cancellationToken);
        return path;
    }

    public async Task<ConfigurationSchema?> GetSchemaAsync(
        string pluginId,
        string packageId,
        string packageVersion,
        string packageDigest,
        ConfigurationScope scope,
        CancellationToken cancellationToken = default)
    {
        if (scope != ConfigurationScope.Gateway)
            return null;

        var metadata = await GetAsync(packageId, packageVersion, cancellationToken);
        if (metadata is null ||
            !string.Equals(metadata.PluginId, pluginId, StringComparison.Ordinal) ||
            !string.Equals(metadata.ContentDigest, packageDigest, StringComparison.OrdinalIgnoreCase))
            return null;

        var path = ContentPath(metadata.ContentDigest);
        await VerifyAsync(path, metadata.ContentDigest, cancellationToken);

        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        var schemaJson = await ReadOptionalPackageTextAsync(
            archive, "bitwrite/configuration.schema.json", cancellationToken);
        if (schemaJson is null)
            return null;

        var defaultConfiguration = await ReadOptionalPackageTextAsync(
            archive, "bitwrite/configuration.default.json", cancellationToken);

        return new ConfigurationSchema
        {
            Scope = ConfigurationScope.Gateway,
            SchemaVersion = "1.0",
            JsonSchema = schemaJson,
            DefaultConfiguration = defaultConfiguration,
            ConfigurationRequirement = ConfigurationRequirement.Optional,
        };
    }

    private static async Task<string?> ReadOptionalPackageTextAsync(
        ZipArchive archive,
        string entryPath,
        CancellationToken cancellationToken)
    {
        var entry = archive.GetEntry(entryPath);
        if (entry is null)
            return null;
        if (entry.Length > 1024 * 1024)
            throw new InvalidDataException($"Package configuration metadata '{entryPath}' exceeds 1 MB.");

        await using var input = entry.Open();
        using var reader = new StreamReader(input, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private string ContentPath(string digest)
    {
        if (digest.Length != 64 || digest.Any(c => !Uri.IsHexDigit(c)))
            throw new InvalidDataException("Package metadata contains an invalid SHA-256 digest.");
        return Path.Combine(_root, digest[..2], $"{digest.ToLowerInvariant()}.nupkg");
    }
    private static string MetadataKey(string id, string version) => $"ocelot:plugin-package:{Identity(id, version)}";
    private static string Identity(string id, string version) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{id.ToLowerInvariant()}\n{version}"))).ToLowerInvariant();

    private static async Task VerifyAsync(string path, string expected, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken)).ToLowerInvariant();
        if (!string.Equals(actual, expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Stored Plugin package failed SHA-256 integrity verification.");
    }
}

public sealed record PluginPackageMetadata(
    string PackageId, string PackageVersion, string PluginId, string PluginName, string Group,
    string ContentDigest, long PackageSize, string ImportedBy, DateTimeOffset ImportedAt,
    BitWrite.OcelotConsole.Plugin.Abstractions.PluginManifest Manifest, PluginRuntimeDescriptor Runtime);
