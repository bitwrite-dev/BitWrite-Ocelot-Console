using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Resolves and loads one exact Plugin package required by a Snapshot Plugin Lock.
/// </summary>
/// <remarks>
/// The package bytes are cached by their SHA-256 digest. Signature, digest,
/// package identity, Manifest, Runtime descriptor, target framework, and
/// declared entry-point files are validated before the entry assembly is loaded.
/// This class does not choose which Plugins are active; callers pass only entries
/// from the selected Snapshot Plugin Lock.
/// </remarks>
public sealed class GatewayPluginPackageLoader
{
    private const long MaximumPackageBytes = 100L * 1024 * 1024;
    private const long MaximumExpandedBytes = 256L * 1024 * 1024;
    private const int MaximumEntries = 2048;
    private const long MaximumEntryBytes = 64L * 1024 * 1024;
    private const string ManifestPath = "bitwrite/manifest.json";
    private const string RuntimePath = "bitwrite/runtime.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _cacheRoot;
    private readonly GatewayPluginPackageVerifier _verifier;

    /// <summary>
    /// Initializes the package loader.
    /// </summary>
    /// <param name="cacheRoot">The local directory used for immutable package bytes and extracted package content.</param>
    /// <param name="verifier">The Gateway-side package signature and digest verifier.</param>
    public GatewayPluginPackageLoader(string cacheRoot, GatewayPluginPackageVerifier verifier)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cacheRoot);
        ArgumentNullException.ThrowIfNull(verifier);
        _cacheRoot = Path.GetFullPath(cacheRoot);
        _verifier = verifier;
    }

    /// <summary>
    /// Verifies and loads the exact package locked by the selected Snapshot.
    /// </summary>
    /// <param name="packageStream">The package bytes retrieved from the Control Plane.</param>
    /// <param name="pluginId">The exact Plugin ID from the Plugin Lock.</param>
    /// <param name="packageVersion">The exact package version from the Plugin Lock.</param>
    /// <param name="contentDigest">The exact SHA-256 package digest from the Plugin Lock.</param>
    /// <param name="approvedPublisherFingerprints">The Gateway's explicitly approved publisher fingerprints.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The loaded Plugin and its collectible load context.</returns>
    public async Task<LoadedGatewayPlugin> LoadAsync(
        Stream packageStream,
        string pluginId,
        string packageVersion,
        string contentDigest,
        IEnumerable<string> approvedPublisherFingerprints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packageStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentDigest);
        ArgumentNullException.ThrowIfNull(approvedPublisherFingerprints);
        if (!packageStream.CanRead)
        {
            throw new InvalidDataException("Plugin package stream is not readable.");
        }

        Directory.CreateDirectory(_cacheRoot);
        var temporaryPackage = Path.Combine(_cacheRoot, $".{Guid.NewGuid():N}.nupkg");
        try
        {
            await CopyBoundedAsync(packageStream, temporaryPackage, cancellationToken).ConfigureAwait(false);
            await using (var verificationStream = File.OpenRead(temporaryPackage))
            {
                await _verifier.VerifyAsync(
                    verificationStream,
                    contentDigest,
                    approvedPublisherFingerprints,
                    cancellationToken).ConfigureAwait(false);
            }

            var digest = NormalizeDigest(contentDigest);
            var packagePath = Path.Combine(_cacheRoot, "packages", digest[..2], $"{digest}.nupkg");
            Directory.CreateDirectory(Path.GetDirectoryName(packagePath)!);
            if (File.Exists(packagePath))
            {
                await VerifyCachedBytesAsync(packagePath, digest, cancellationToken).ConfigureAwait(false);
                File.Delete(temporaryPackage);
            }
            else
            {
                try
                {
                    File.Move(temporaryPackage, packagePath);
                }
                catch (IOException) when (File.Exists(packagePath))
                {
                    await VerifyCachedBytesAsync(packagePath, digest, cancellationToken).ConfigureAwait(false);
                    File.Delete(temporaryPackage);
                }
            }

            return await LoadVerifiedPackagePathAsync(
                packagePath,
                pluginId,
                packageVersion,
                digest,
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (File.Exists(temporaryPackage))
            {
                File.Delete(temporaryPackage);
            }
        }
    }

    /// <summary>
    /// Loads a previously cached package after rechecking its exact digest and trusted author signature.
    /// </summary>
    public async Task<LoadedGatewayPlugin> LoadCachedAsync(
        string pluginId,
        string packageVersion,
        string contentDigest,
        IEnumerable<string> approvedPublisherFingerprints,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageVersion);
        ArgumentNullException.ThrowIfNull(approvedPublisherFingerprints);

        var digest = NormalizeDigest(contentDigest);
        var packagePath = Path.Combine(_cacheRoot, "packages", digest[..2], $"{digest}.nupkg");
        if (!File.Exists(packagePath))
        {
            throw new FileNotFoundException(
                "The exact Plugin package is not present in the Gateway's verified package cache.",
                packagePath);
        }

        await VerifyCachedBytesAsync(packagePath, digest, cancellationToken).ConfigureAwait(false);
        await using (var verificationStream = File.OpenRead(packagePath))
        {
            await _verifier.VerifyAsync(
                verificationStream,
                digest,
                approvedPublisherFingerprints,
                cancellationToken).ConfigureAwait(false);
        }

        return await LoadVerifiedPackagePathAsync(
            packagePath,
            pluginId,
            packageVersion,
            digest,
            cancellationToken).ConfigureAwait(false);
    }

    private async Task<LoadedGatewayPlugin> LoadVerifiedPackagePathAsync(
        string packagePath,
        string pluginId,
        string packageVersion,
        string digest,
        CancellationToken cancellationToken)
    {
        var extractionRoot = Path.Combine(_cacheRoot, "expanded", digest, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(extractionRoot);
        try
        {
            var descriptor = await ExtractAndValidateAsync(
                packagePath,
                extractionRoot,
                pluginId,
                packageVersion,
                cancellationToken).ConfigureAwait(false);

            var entryPath = ResolvePackageFile(extractionRoot, descriptor.EntryAssembly!);
            var loadContext = new GatewayPluginAssemblyLoadContext(entryPath);
            try
            {
                var assembly = loadContext.LoadFromAssemblyPath(entryPath);
                var entryType = assembly.GetType(descriptor.EntryType!, throwOnError: true, ignoreCase: false)!;
                if (!typeof(IRuntimePlugin).IsAssignableFrom(entryType) || entryType.IsAbstract || entryType.IsInterface)
                {
                    throw new InvalidDataException(
                        $"Declared Plugin entry type '{descriptor.EntryType}' does not implement IRuntimePlugin.");
                }

                var constructor = entryType.GetConstructor(
                    BindingFlags.Public | BindingFlags.Instance,
                    binder: null,
                    Type.EmptyTypes,
                    modifiers: null);
                if (constructor is null)
                {
                    throw new InvalidDataException(
                        $"Declared Plugin entry type '{descriptor.EntryType}' must have a public parameterless constructor.");
                }

                var instance = constructor.Invoke(null) as IRuntimePlugin
                    ?? throw new InvalidDataException("The declared Plugin entry point did not create an IRuntimePlugin instance.");

                var runtimeManifest = instance.Manifest;
                var validation = PluginManifestValidator.Validate(runtimeManifest);
                if (!validation.IsValid ||
                    !string.Equals(runtimeManifest.Id, pluginId, StringComparison.Ordinal) ||
                    !string.Equals(runtimeManifest.Version, packageVersion, StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "The loaded Plugin Manifest does not match the validated Plugin Lock identity.");
                }

                return new LoadedGatewayPlugin(
                    instance,
                    runtimeManifest,
                    digest,
                    loadContext,
                    extractionRoot);
            }
            catch
            {
                loadContext.Unload();
                throw;
            }
        }
        catch
        {
            // Keep extracted content only after a successful load. The caller
            // owns the returned load context and extraction directory.
            if (Directory.Exists(extractionRoot))
            {
                Directory.Delete(extractionRoot, recursive: true);
            }

            throw;
        }
    }

    private static async Task CopyBoundedAsync(
        Stream source,
        string destination,
        CancellationToken cancellationToken)
    {
        await using var output = new FileStream(
            destination,
            FileMode.CreateNew,
            FileAccess.Write,
            FileShare.None,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[81920];
        long total = 0;
        while (true)
        {
            var read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > MaximumPackageBytes)
            {
                throw new InvalidDataException("Plugin package exceeds the 100 MB limit.");
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        if (total == 0)
        {
            throw new InvalidDataException("Plugin package is empty.");
        }
    }

    private static async Task VerifyCachedBytesAsync(
        string path,
        string expectedDigest,
        CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false));
        if (!string.Equals(actual, expectedDigest, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Cached Plugin package bytes do not match the Snapshot Plugin Lock digest.");
        }
    }

    private static async Task<PluginRuntimeDescriptor> ExtractAndValidateAsync(
        string packagePath,
        string extractionRoot,
        string expectedPluginId,
        string expectedVersion,
        CancellationToken cancellationToken)
    {
        await using var file = File.OpenRead(packagePath);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: false);
        if (archive.Entries.Count is 0 or > MaximumEntries)
        {
            throw new InvalidDataException("Plugin package contains an invalid number of archive entries.");
        }

        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expandedBytes = 0;
        foreach (var entry in archive.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relativePath = NormalizeEntryPath(entry.FullName);
            if (!paths.Add(relativePath))
            {
                throw new InvalidDataException($"Plugin package contains duplicate path '{relativePath}'.");
            }

            expandedBytes = checked(expandedBytes + entry.Length);
            if (entry.Length > MaximumEntryBytes || expandedBytes > MaximumExpandedBytes)
            {
                throw new InvalidDataException("Expanded Plugin package exceeds the allowed size.");
            }

            var destination = ResolvePackageFile(extractionRoot, relativePath);
            if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
            {
                Directory.CreateDirectory(destination);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var input = entry.Open();
            await using var output = new FileStream(
                destination,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            await input.CopyToAsync(output, cancellationToken).ConfigureAwait(false);
        }

        var nuspecFiles = Directory.EnumerateFiles(extractionRoot, "*.nuspec", SearchOption.TopDirectoryOnly).ToArray();
        if (nuspecFiles.Length != 1)
        {
            throw new InvalidDataException("Plugin package must contain exactly one NuGet nuspec file.");
        }

        var nuspec = await ReadNuspecAsync(nuspecFiles[0], cancellationToken).ConfigureAwait(false);
        var manifestPath = ResolvePackageFile(extractionRoot, ManifestPath);
        var runtimePath = ResolvePackageFile(extractionRoot, RuntimePath);
        if (!File.Exists(manifestPath) || !File.Exists(runtimePath))
        {
            throw new InvalidDataException("Plugin package is missing its Manifest or Runtime descriptor.");
        }

        await using var manifestStream = File.OpenRead(manifestPath);
        var manifest = await JsonSerializer.DeserializeAsync<PluginManifest>(
            manifestStream,
            JsonOptions,
            cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Plugin Manifest is empty.");
        var validation = PluginManifestValidator.Validate(manifest);
        if (!validation.IsValid ||
            !string.Equals(manifest.Id, expectedPluginId, StringComparison.Ordinal) ||
            !string.Equals(manifest.Version, expectedVersion, StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(manifest.PackageId) ||
            !string.Equals(manifest.PackageId, nuspec.PackageId, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(manifest.Version, nuspec.PackageVersion, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Plugin Manifest identity/version does not match the NuGet package and Snapshot Plugin Lock.");
        }

        ValidateHostCompatibility(manifest);

        await using var runtimeStream = File.OpenRead(runtimePath);
        var descriptor = await JsonSerializer.DeserializeAsync<PluginRuntimeDescriptor>(
            runtimeStream,
            JsonOptions,
            cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidDataException("Plugin Runtime descriptor is empty.");

        if (!string.Equals(descriptor.SchemaVersion, "1.0", StringComparison.Ordinal) ||
            !string.Equals(descriptor.RuntimeContractVersion, "1.0", StringComparison.Ordinal) ||
            !string.Equals(descriptor.TargetFramework, "net10.0", StringComparison.Ordinal) ||
            string.IsNullOrWhiteSpace(descriptor.EntryAssembly) ||
            string.IsNullOrWhiteSpace(descriptor.EntryType) ||
            descriptor.EntryType.Contains(','))
        {
            throw new InvalidDataException("Plugin Runtime descriptor is unsupported or incomplete.");
        }

        var entryAssembly = NormalizeEntryPath(descriptor.EntryAssembly);
        if (!entryAssembly.StartsWith("lib/net10.0/", StringComparison.Ordinal) ||
            !entryAssembly.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Plugin entryAssembly must identify a DLL under lib/net10.0/.");
        }

        var entryPath = ResolvePackageFile(extractionRoot, entryAssembly);
        var depsPath = ResolvePackageFile(extractionRoot, Path.ChangeExtension(entryAssembly, ".deps.json"));
        if (!File.Exists(entryPath) || !File.Exists(depsPath))
        {
            throw new InvalidDataException("Plugin package is missing its declared entry assembly or .deps.json file.");
        }

        await ValidateManagedDependencyClosureAsync(
            depsPath,
            Path.GetDirectoryName(entryPath)!,
            cancellationToken).ConfigureAwait(false);

        return descriptor;
    }

    private static async Task ValidateManagedDependencyClosureAsync(
        string depsPath,
        string entryDirectory,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(depsPath);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;

        if (!root.TryGetProperty("targets", out var targets) ||
            targets.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Plugin .deps.json has no runtime targets.");
        }

        var targetName = root.TryGetProperty("runtimeTarget", out var runtimeTarget) &&
                         runtimeTarget.ValueKind == JsonValueKind.Object &&
                         runtimeTarget.TryGetProperty("name", out var nameElement) &&
                         nameElement.ValueKind == JsonValueKind.String
            ? nameElement.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(targetName) ||
            !targets.TryGetProperty(targetName, out var target) ||
            target.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("Plugin .deps.json does not contain its selected runtime target.");
        }

        var assets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var library in target.EnumerateObject())
        {
            if (library.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (library.Value.TryGetProperty("runtime", out var runtimeAssets) &&
                runtimeAssets.ValueKind == JsonValueKind.Object)
            {
                foreach (var asset in runtimeAssets.EnumerateObject())
                {
                    if (asset.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    {
                        assets.Add(asset.Name);
                    }
                }
            }

            if (library.Value.TryGetProperty("runtimeTargets", out var runtimeTargets) &&
                runtimeTargets.ValueKind == JsonValueKind.Object)
            {
                foreach (var asset in runtimeTargets.EnumerateObject())
                {
                    if (!asset.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                        asset.Value.ValueKind != JsonValueKind.Object ||
                        !asset.Value.TryGetProperty("assetType", out var assetType) ||
                        !string.Equals(assetType.GetString(), "runtime", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    assets.Add(asset.Name);
                }
            }
        }

        if (assets.Count == 0)
        {
            throw new InvalidDataException("Plugin .deps.json declares no managed runtime assets.");
        }

        foreach (var asset in assets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var normalized = asset.Replace('\\', '/');
            if (normalized.StartsWith("/", StringComparison.Ordinal) ||
                normalized.Split('/').Any(segment => segment is "." or ".." || segment.Contains(':')))
            {
                throw new InvalidDataException($"Plugin .deps.json contains an unsafe managed asset path '{asset}'.");
            }

            var fileName = Path.GetFileName(normalized);
            if (IsHostSharedAssembly(fileName))
            {
                continue;
            }

            var assetPath = Path.Combine(entryDirectory, fileName);
            if (!File.Exists(assetPath))
            {
                throw new InvalidDataException(
                    $"Plugin package is missing managed dependency '{fileName}' declared by .deps.json.");
            }
        }
    }

    private static bool IsHostSharedAssembly(string fileName)
    {
        var assemblyName = Path.GetFileNameWithoutExtension(fileName);
        return assemblyName.Equals("BitWrite.OcelotConsole.Plugin.Abstractions", StringComparison.Ordinal) ||
               assemblyName.Equals("BitWrite.OcelotConsole.Gateway.Abstractions", StringComparison.Ordinal) ||
               assemblyName.StartsWith("Ocelot", StringComparison.Ordinal) ||
               assemblyName.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal) ||
               assemblyName.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal) ||
               assemblyName.StartsWith("System.", StringComparison.Ordinal) ||
               assemblyName is "System" or "netstandard" or "mscorlib";
    }

    private static void ValidateHostCompatibility(PluginManifest manifest)
    {
        var compatibility = manifest.Compatibility
            ?? throw new InvalidDataException("Plugin Manifest is missing its compatibility declaration.");

        if (compatibility.SupportedTargetFrameworks is null ||
            !compatibility.SupportedTargetFrameworks.Contains("net10.0", StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                "Plugin does not declare support for the Gateway target framework net10.0.");
        }

        var hostAssemblyVersion = typeof(GatewayPluginPackageLoader).Assembly.GetName().Version
            ?? throw new InvalidOperationException("The Gateway host assembly version is unavailable.");
        var hostVersion = SemanticVersion.Parse(
            $"{hostAssemblyVersion.Major}.{hostAssemblyVersion.Minor}.{Math.Max(hostAssemblyVersion.Build, 0)}");
        if (!SemanticVersion.TryParse(compatibility.MinimumBitWriteVersion, out var minimumHostVersion) ||
            hostVersion.CompareTo(minimumHostVersion) < 0)
        {
            throw new InvalidDataException(
                $"Plugin requires BitWrite version '{compatibility.MinimumBitWriteVersion}', " +
                $"but this Gateway host is version '{hostVersion}'.");
        }

        var ocelotReference = typeof(GatewayPluginPackageLoader).Assembly
            .GetReferencedAssemblies()
            .FirstOrDefault(reference => string.Equals(reference.Name, "Ocelot", StringComparison.Ordinal));
        var ocelotAssemblyVersion = ocelotReference?.Version
            ?? throw new InvalidOperationException("The Gateway host Ocelot assembly version is unavailable.");
        var hostOcelotVersion =
            $"{ocelotAssemblyVersion.Major}.{ocelotAssemblyVersion.Minor}.{Math.Max(ocelotAssemblyVersion.Build, 0)}";
        if (compatibility.SupportedOcelotVersions is null ||
            !compatibility.SupportedOcelotVersions.Contains(hostOcelotVersion, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(
                $"Plugin does not declare support for the Gateway Ocelot version '{hostOcelotVersion}'.");
        }
    }

    private static async Task<(string PackageId, string PackageVersion)> ReadNuspecAsync(
        string path,
        CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            Async = true,
            MaxCharactersInDocument = 1024 * 1024,
        });
        var document = await XDocument.LoadAsync(reader, LoadOptions.None, cancellationToken).ConfigureAwait(false);
        var metadata = document.Root?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "metadata");
        var packageId = metadata?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "id")?.Value.Trim();
        var packageVersion = metadata?.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "version")?.Value.Trim();
        if (string.IsNullOrWhiteSpace(packageId) || string.IsNullOrWhiteSpace(packageVersion))
        {
            throw new InvalidDataException("NuGet nuspec must declare package ID and version.");
        }

        return (packageId, packageVersion);
    }

    private static string NormalizeEntryPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) ||
            path.StartsWith("/", StringComparison.Ordinal) ||
            path.Contains('\\') ||
            Path.IsPathRooted(path))
        {
            throw new InvalidDataException("Plugin package contains an unsafe path.");
        }

        var normalized = path.EndsWith("/", StringComparison.Ordinal) ? path[..^1] : path;
        var segments = normalized.Split('/');
        if (segments.Length == 0 || segments.Any(segment =>
                segment.Length == 0 ||
                segment is "." or ".." ||
                segment.Contains(':')))
        {
            throw new InvalidDataException("Plugin package contains an unsafe path.");
        }

        return string.Join(Path.DirectorySeparatorChar, segments);
    }

    private static string ResolvePackageFile(string root, string relativePath)
    {
        var path = Path.GetFullPath(Path.Combine(root, relativePath));
        var prefix = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.Ordinal))
        {
            throw new InvalidDataException("Plugin package path escapes its extraction directory.");
        }

        return path;
    }

    private static string NormalizeDigest(string digest)
    {
        var normalized = digest.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(character => !Uri.IsHexDigit(character)))
        {
            throw new InvalidDataException("Snapshot Plugin Lock must contain a SHA-256 package digest.");
        }

        return normalized;
    }

    private sealed record PluginRuntimeDescriptor(
        string? SchemaVersion,
        string? RuntimeContractVersion,
        string? TargetFramework,
        string? EntryAssembly,
        string? EntryType);
}

/// <summary>
/// Owns a loaded Plugin instance and its package-specific load context.
/// </summary>
public sealed class LoadedGatewayPlugin
{
    internal LoadedGatewayPlugin(
        IRuntimePlugin plugin,
        PluginManifest manifest,
        string contentDigest,
        GatewayPluginAssemblyLoadContext loadContext,
        string extractionDirectory)
    {
        Plugin = plugin;
        Manifest = manifest;
        ContentDigest = contentDigest;
        LoadContext = loadContext;
        ExtractionDirectory = extractionDirectory;
    }

    /// <summary>The instantiated Runtime Plugin.</summary>
    public IRuntimePlugin Plugin { get; }

    /// <summary>The validated Plugin Manifest.</summary>
    public PluginManifest Manifest { get; }

    /// <summary>The verified SHA-256 package digest.</summary>
    public string ContentDigest { get; }

    /// <summary>The collectible AssemblyLoadContext that owns the Plugin assembly.</summary>
    public GatewayPluginAssemblyLoadContext LoadContext { get; }

    /// <summary>The extracted package directory used by dependency resolution.</summary>
    public string ExtractionDirectory { get; }
}
