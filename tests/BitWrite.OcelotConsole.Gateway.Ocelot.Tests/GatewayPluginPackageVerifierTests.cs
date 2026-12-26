using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class GatewayPluginPackageVerifierTests
{
    private readonly GatewayPluginPackageVerifier _verifier = new();

    [Fact]
    public async Task VerifyAsync_RejectsPackageWhenSnapshotDigestDoesNotMatch()
    {
        var package = CreateUnsignedPackage();
        var expectedDigest = new string('A', 64);

        var act = () => _verifier.VerifyAsync(
            new MemoryStream(package),
            expectedDigest,
            []);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*digest does not match*");
    }

    [Fact]
    public async Task VerifyAsync_RejectsUnsignedPackageEvenWhenDigestMatches()
    {
        var package = CreateUnsignedPackage();
        var digest = Convert.ToHexString(SHA256.HashData(package));

        var act = () => _verifier.VerifyAsync(
            new MemoryStream(package),
            digest,
            []);

        await act.Should().ThrowAsync<Exception>()
            .Where(exception =>
                exception is InvalidDataException ||
                exception.GetType().Namespace == "NuGet.Packaging" ||
                exception.GetType().Namespace == "NuGet.Packaging.Signing");
    }

    [Fact]
    public async Task VerifyAsync_RejectsInvalidExpectedDigest()
    {
        var package = CreateUnsignedPackage();

        var act = () => _verifier.VerifyAsync(
            new MemoryStream(package),
            "not-a-sha256-digest",
            []);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    private static byte[] CreateUnsignedPackage()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("placeholder.txt");
            using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            writer.Write("unsigned gateway package");
        }

        return stream.ToArray();
    }
}
