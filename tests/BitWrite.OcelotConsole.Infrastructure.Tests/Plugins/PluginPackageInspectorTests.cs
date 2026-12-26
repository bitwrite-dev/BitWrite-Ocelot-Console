using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BitWrite.OcelotConsole.Infrastructure.Plugins;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public sealed class PluginPackageInspectorTests
{
    private readonly PluginPackageInspector _inspector = new();

    [Fact]
    public async Task InspectAsync_ValidPackage_ReturnsIdentityAndExactDigest()
    {
        var bytes = CreatePackage();

        var result = await _inspector.InspectAsync(new MemoryStream(bytes));

        result.PackageId.Should().Be("BitWrite.Plugin.Sample");
        result.PackageVersion.Should().Be("1.2.3");
        result.PluginId.Should().Be("plugin-sample");
        result.ContentDigest.Should().Be(Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
        result.PackageSize.Should().Be(bytes.Length);
        result.Runtime.EntryType.Should().Be("Sample.SamplePlugin");
    }

    [Fact]
    public async Task InspectAsync_RejectsPackageAndManifestVersionMismatch()
    {
        var bytes = CreatePackage(manifestVersion: "1.2.4");

        var act = () => _inspector.InspectAsync(new MemoryStream(bytes));

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*version must exactly match*");
    }

    [Fact]
    public async Task InspectAsync_RejectsUnsafeArchivePath()
    {
        var bytes = CreatePackage(includeUnsafePath: true);

        var act = () => _inspector.InspectAsync(new MemoryStream(bytes));

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*unsafe archive path*");
    }

    [Fact]
    public async Task InspectAsync_RejectsMissingRuntimeDescriptor()
    {
        var bytes = CreatePackage(includeRuntime: false);

        var act = () => _inspector.InspectAsync(new MemoryStream(bytes));

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*runtime.json*");
    }

    [Fact]
    public async Task InspectAsync_RejectsMalformedArchive()
    {
        var act = () => _inspector.InspectAsync(new MemoryStream([1, 2, 3, 4]));

        await act.Should().ThrowAsync<InvalidDataException>();
    }

    [Fact]
    public async Task InspectAsync_RejectsManifestPackageIdMismatch()
    {
        var bytes = CreatePackage(nuspecPackageId: "BitWrite.Plugin.Other");

        var act = () => _inspector.InspectAsync(new MemoryStream(bytes));

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*package ID*");
    }

    private static byte[] CreatePackage(
        string manifestVersion = "1.2.3",
        bool includeUnsafePath = false,
        bool includeRuntime = true,
        string? nuspecPackageId = null)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, "BitWrite.Plugin.Sample.nuspec",
                $$"""
                <?xml version="1.0"?>
                <package><metadata><id>{{nuspecPackageId ?? "BitWrite.Plugin.Sample"}}</id><version>1.2.3</version></metadata></package>
                """);
            Add(archive, "bitwrite/manifest.json",
                $$"""
                {
                  "manifestVersion": "1.0",
                  "id": "plugin-sample",
                  "name": "Sample",
                  "version": "{{manifestVersion}}",
                  "publisher": "BitWrite",
                  "packageId": "BitWrite.Plugin.Sample",
                  "group": "Gateway",
                  "compatibility": {
                    "minimumBitWriteVersion": "1.0.0",
                    "supportedTargetFrameworks": ["net10.0"],
                    "supportedOcelotVersions": ["20.0.0"]
                  }
                }
                """);
            if (includeRuntime)
            {
                Add(archive, "bitwrite/runtime.json",
                    """
                    {
                      "schemaVersion": "1.0",
                      "runtimeContractVersion": "1.0",
                      "targetFramework": "net10.0",
                      "entryAssembly": "lib/net10.0/Sample.dll",
                      "entryType": "Sample.SamplePlugin"
                    }
                    """);
            }
            Add(archive, "lib/net10.0/Sample.dll", "not executed by the inspector");
            Add(archive, "lib/net10.0/Sample.deps.json", "{}");
            if (includeUnsafePath)
                Add(archive, "../outside.txt", "unsafe");
        }

        return stream.ToArray();
    }

    private static void Add(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path);
        using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
        writer.Write(content);
    }
}
