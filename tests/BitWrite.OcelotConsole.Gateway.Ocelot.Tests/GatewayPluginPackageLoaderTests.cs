using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using NuGet.Common;
using NuGet.Packaging.Signing;
using Xunit;
using CryptoHashAlgorithmName = System.Security.Cryptography.HashAlgorithmName;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class GatewayPluginPackageLoaderTests
{
    [Fact]
    public async Task LoadAsync_LoadsSignedIndependentPluginAndResolvesPrivateManagedDependency()
    {
        using var certificate = CreatePublisherCertificate();
        var fingerprint = Fingerprint(certificate);
        var packageBytes = await CreateSignedPluginPackageAsync(certificate);
        var digest = Convert.ToHexString(SHA256.HashData(packageBytes));
        var cacheRoot = Path.Combine(Path.GetTempPath(), $"bitwrite-plugin-loader-{Guid.NewGuid():N}");
        var loader = new GatewayPluginPackageLoader(cacheRoot, new GatewayPluginPackageVerifier());

        try
        {
            await using var packageStream = new MemoryStream(packageBytes, writable: false);
            var loaded = await loader.LoadAsync(
                packageStream,
                "test.runtime-loader",
                "1.0.0",
                digest,
                [fingerprint]);

            try
            {
                loaded.Manifest.Id.Should().Be("test.runtime-loader");
                loaded.ContentDigest.Should().Be(digest);
                loaded.LoadContext.Should().NotBe(AssemblyLoadContext.Default);
                loaded.Plugin.Manifest.Description.Should().Be("1.0.0");
            }
            finally
            {
                loaded.LoadContext.Unload();
                if (Directory.Exists(loaded.ExtractionDirectory))
                {
                    Directory.Delete(loaded.ExtractionDirectory, recursive: true);
                }
            }
        }
        finally
        {
            if (Directory.Exists(cacheRoot))
            {
                Directory.Delete(cacheRoot, recursive: true);
            }
        }
    }

    [Fact]
    public async Task LoadCachedAsync_ReverifiesAndLoadsExactCachedPackage()
    {
        using var certificate = CreatePublisherCertificate();
        var fingerprint = Fingerprint(certificate);
        var packageBytes = await CreateSignedPluginPackageAsync(certificate);
        var digest = Convert.ToHexString(SHA256.HashData(packageBytes));
        var cacheRoot = Path.Combine(Path.GetTempPath(), $"bitwrite-plugin-loader-{Guid.NewGuid():N}");
        var loader = new GatewayPluginPackageLoader(cacheRoot, new GatewayPluginPackageVerifier());

        try
        {
            await using (var source = new MemoryStream(packageBytes, writable: false))
            {
                var first = await loader.LoadAsync(
                    source,
                    "test.runtime-loader",
                    "1.0.0",
                    digest,
                    [fingerprint]);
                first.LoadContext.Unload();
                Directory.Delete(first.ExtractionDirectory, recursive: true);
            }

            var cached = await loader.LoadCachedAsync(
                "test.runtime-loader",
                "1.0.0",
                digest,
                [Fingerprint(certificate)]);

            try
            {
                cached.Manifest.Id.Should().Be("test.runtime-loader");
                cached.ContentDigest.Should().Be(digest);
            }
            finally
            {
                cached.LoadContext.Unload();
                if (Directory.Exists(cached.ExtractionDirectory))
                {
                    Directory.Delete(cached.ExtractionDirectory, recursive: true);
                }
            }
        }
        finally
        {
            if (Directory.Exists(cacheRoot))
            {
                Directory.Delete(cacheRoot, recursive: true);
            }
        }
    }

    private static async Task<byte[]> CreateSignedPluginPackageAsync(X509Certificate2 certificate)
    {
        var entryAssemblyName = Path.GetFileName(Assembly.GetExecutingAssembly().Location);
        var entryAssemblyPath = Path.Combine(AppContext.BaseDirectory, entryAssemblyName);
        var depsPath = Path.ChangeExtension(entryAssemblyPath, ".deps.json");
        var entryType = typeof(TestRuntimePlugin).FullName
            ?? throw new InvalidOperationException("The Plugin entry type has no full name.");

        var manifest = new PluginManifest
        {
            ManifestVersion = "1.0",
            Id = "test.runtime-loader",
            Name = "Runtime Loader Test Plugin",
            Version = "1.0.0",
            Description = "1.0.0",
            Publisher = "BitWrite Tests",
            PackageId = "Test.Plugin",
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["20.0.0"],
            },
            Group = PluginGroup.Gateway,
        };
        var runtime = new
        {
            schemaVersion = "1.0",
            runtimeContractVersion = "1.0",
            targetFramework = "net10.0",
            entryAssembly = $"lib/net10.0/{entryAssemblyName}",
            entryType,
        };

        using var unsigned = new MemoryStream();
        using (var archive = new ZipArchive(unsigned, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(
                archive,
                "Test.Plugin.nuspec",
                """
                <?xml version="1.0"?>
                <package>
                  <metadata>
                    <id>Test.Plugin</id>
                    <version>1.0.0</version>
                    <authors>BitWrite Tests</authors>
                    <description>Runtime package loader test</description>
                  </metadata>
                </package>
                """);
            WriteEntry(archive, "bitwrite/manifest.json", JsonSerializer.Serialize(manifest, JsonOptions()));
            WriteEntry(archive, "bitwrite/runtime.json", JsonSerializer.Serialize(runtime, JsonOptions()));

            var depsEntry = archive.CreateEntry($"lib/net10.0/{Path.GetFileName(depsPath)}");
            await using (var output = depsEntry.Open())
            await using (var input = File.OpenRead(depsPath))
            {
                await input.CopyToAsync(output);
            }

            foreach (var assemblyPath in Directory.EnumerateFiles(AppContext.BaseDirectory, "*.dll"))
            {
                WriteEntry(
                    archive,
                    $"lib/net10.0/{Path.GetFileName(assemblyPath)}",
                    await File.ReadAllBytesAsync(assemblyPath));
            }
        }

        unsigned.Position = 0;
        using var signed = new MemoryStream();
        using var request = new AuthorSignPackageRequest(certificate, NuGet.Common.HashAlgorithmName.SHA256)
        {
            AllowUntrustedRoot = true,
        };
        using var options = new SigningOptions(
            new Lazy<Stream>(() => unsigned),
            new Lazy<Stream>(() => signed),
            overwrite: false,
            new X509SignatureProvider(timestampProvider: null),
            NullLogger.Instance);

        await SigningUtility.SignAsync(options, request, CancellationToken.None);
        return signed.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string path, string content) =>
        WriteEntry(archive, path, Encoding.UTF8.GetBytes(content));

    private static void WriteEntry(ZipArchive archive, string path, byte[] content)
    {
        var entry = archive.CreateEntry(path);
        using var output = entry.Open();
        output.Write(content);
    }

    private static JsonSerializerOptions JsonOptions() => new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static X509Certificate2 CreatePublisherCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            new X500DistinguishedName("CN=Test Gateway Plugin Publisher, O=BitWrite Tests"),
            rsa,
            CryptoHashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var usages = new OidCollection { new("1.3.6.1.5.5.7.3.3") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, critical: true));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(
            new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddDays(30));
    }

    private static string Fingerprint(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.RawData));

    /// <summary>
    /// Test Plugin compiled into the test assembly and loaded only from its signed package archive.
    /// </summary>
    public sealed class TestRuntimePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest
        {
            get
            {
                // NuGet.Versioning is a package dependency, not a BitWrite or
                // framework contract. Accessing it proves private managed
                // dependency resolution from the package's .deps.json.
                var version = NuGet.Versioning.NuGetVersion.Parse("1.0.0").ToNormalizedString();
                return new PluginManifest
                {
                    ManifestVersion = "1.0",
                    Id = "test.runtime-loader",
                    Name = "Runtime Loader Test Plugin",
                    Version = version,
                    Description = version,
                    Publisher = "BitWrite Tests",
                    PackageId = "Test.Plugin",
                    Compatibility = new PluginCompatibility
                    {
                        MinimumBitWriteVersion = "1.0.0",
                        SupportedTargetFrameworks = ["net10.0"],
                        SupportedOcelotVersions = ["20.0.0"],
                    },
                    Group = PluginGroup.Gateway,
                };
            }
        }

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
