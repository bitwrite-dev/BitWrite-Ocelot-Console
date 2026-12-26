using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;
using NuGet.Common;
using NuGet.Packaging.Signing;
using CryptoHashAlgorithmName = System.Security.Cryptography.HashAlgorithmName;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public sealed class PublisherPackageSignatureVerifierTests
{
    [Fact]
    public void OfficialPublisherCertificate_HasExpectedPinnedFingerprint()
    {
        using var certificate = OfficialPublisherTrust.LoadCertificate();

        certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false)
            .Should().Be("BitWrite Official Publisher");
        certificate.Subject.Should().Contain("CN=BitWrite Official Publisher");
        certificate.Subject.Should().Contain("O=BitWrite");
        Convert.ToHexString(SHA256.HashData(certificate.RawData))
            .Should().Be(OfficialPublisherTrust.Fingerprint);
    }

    [Fact]
    public async Task VerifyOfficialPublisherAsync_RejectsUnsignedPackage()
    {
        using var package = new MemoryStream(CreateUnsignedPackage());
        var act = () => PublisherPackageSignatureVerifier.VerifyOfficialPublisherAsync(package);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*valid NuGet author signature*");
    }

    [Fact]
    public async Task VerifyAsync_AcceptsPackageSignedByExplicitlyTrustedThirdParty()
    {
        using var certificate = CreatePublisherCertificate();
        var fingerprint = Fingerprint(certificate);
        var package = await CreateSignedPackageAsync(certificate);

        await PublisherPackageSignatureVerifier.VerifyAsync(
            new MemoryStream(package),
            [fingerprint]);
    }

    [Fact]
    public async Task VerifyAsync_RejectsPackageSignedByUnknownPublisher()
    {
        using var signer = CreatePublisherCertificate();
        using var unrelatedTrustedPublisher = CreatePublisherCertificate();
        var package = await CreateSignedPackageAsync(signer);

        var act = () => PublisherPackageSignatureVerifier.VerifyAsync(
            new MemoryStream(package),
            [Fingerprint(unrelatedTrustedPublisher)]);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*trusted publisher*");
    }

    internal static async Task<byte[]> CreateSignedPackageAsync(X509Certificate2 certificate)
    {
        var input = new MemoryStream(CreateUnsignedPackage());
        var output = new MemoryStream();
        using var request = new AuthorSignPackageRequest(certificate, NuGet.Common.HashAlgorithmName.SHA256)
        {
            AllowUntrustedRoot = true
        };
        using (var options = new SigningOptions(
            new Lazy<Stream>(() => input),
            new Lazy<Stream>(() => output),
            overwrite: false,
            new X509SignatureProvider(timestampProvider: null),
            NullLogger.Instance))
        {
            await SigningUtility.SignAsync(options, request, CancellationToken.None);
            return output.ToArray();
        }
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
            new X500DistinguishedName("CN=Test Plugin Publisher, O=BitWrite Tests"),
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
