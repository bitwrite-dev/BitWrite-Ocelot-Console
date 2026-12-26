using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using NuGet.Common;
using NuGet.Packaging.Signing;
using Xunit;
using CryptoHashAlgorithmName = System.Security.Cryptography.HashAlgorithmName;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class GatewayPluginPackageVerifierTests
{
    private readonly GatewayPluginPackageVerifier _verifier = new();

    [Fact]
    public async Task VerifyAsync_RejectsPackageWhenSnapshotDigestDoesNotMatch()
    {
        using var certificate = CreatePublisherCertificate();
        var package = await CreateSignedPackageAsync(certificate);

        var act = () => _verifier.VerifyAsync(
            new MemoryStream(package),
            new string('A', 64),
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

        await act.Should().ThrowAsync<Exception>();
    }

    [Fact]
    public async Task VerifyAsync_AcceptsPackageSignedByApprovedThirdParty()
    {
        using var certificate = CreatePublisherCertificate();
        var fingerprint = Fingerprint(certificate);
        var package = await CreateSignedPackageAsync(certificate);
        var digest = Convert.ToHexString(SHA256.HashData(package));

        await _verifier.VerifyAsync(
            new MemoryStream(package),
            digest,
            [fingerprint]);
    }

    [Fact]
    public async Task VerifyAsync_RejectsPackageSignedByUnknownPublisher()
    {
        using var signer = CreatePublisherCertificate();
        using var unrelatedTrustedPublisher = CreatePublisherCertificate();
        var package = await CreateSignedPackageAsync(signer);
        var digest = Convert.ToHexString(SHA256.HashData(package));

        var act = () => _verifier.VerifyAsync(
            new MemoryStream(package),
            digest,
            [Fingerprint(unrelatedTrustedPublisher)]);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*trusted publisher*");
    }

    [Fact]
    public async Task VerifyAsync_RejectsInvalidExpectedDigest()
    {
        var act = () => _verifier.VerifyAsync(
            new MemoryStream(CreateUnsignedPackage()),
            "not-a-sha256-digest",
            []);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    private static async Task<byte[]> CreateSignedPackageAsync(X509Certificate2 certificate)
    {
        using var input = new MemoryStream(CreateUnsignedPackage());
        using var output = new MemoryStream();
        using var request = new AuthorSignPackageRequest(certificate, NuGet.Common.HashAlgorithmName.SHA256)
        {
            AllowUntrustedRoot = true
        };
        using var options = new SigningOptions(
            new Lazy<Stream>(() => input),
            new Lazy<Stream>(() => output),
            overwrite: false,
            new X509SignatureProvider(timestampProvider: null),
            NullLogger.Instance);

        await SigningUtility.SignAsync(options, request, CancellationToken.None);
        return output.ToArray();
    }

    private static byte[] CreateUnsignedPackage()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var nuspec = archive.CreateEntry("Test.Plugin.nuspec");
            using (var writer = new StreamWriter(nuspec.Open(), Encoding.UTF8))
            {
                writer.Write("""
                    <?xml version="1.0"?>
                    <package><metadata><id>Test.Plugin</id><version>1.0.0</version><authors>Test</authors><description>Test package</description></metadata></package>
                    """);
            }

            var payload = archive.CreateEntry("lib/net10.0/Test.Plugin.dll");
            using var payloadWriter = new StreamWriter(payload.Open(), Encoding.UTF8);
            payloadWriter.Write("test payload");
        }

        return stream.ToArray();
    }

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
}
