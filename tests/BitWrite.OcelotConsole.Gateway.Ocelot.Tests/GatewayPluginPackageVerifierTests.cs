using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class GatewayPluginPackageVerifierTests
{
    private readonly GatewayPluginPackageVerifier _verifier = new();

    [Fact]
    public async Task VerifyAsync_RejectsPackageWhenSnapshotDigestDoesNotMatch()
    {
        var package = await PublisherPackageSignatureVerifierTests.CreateSignedPackageAsync(CreatePublisherCertificate());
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
        var package = System.Text.Encoding.UTF8.GetBytes("not a signed NuGet package");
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
        var package = await PublisherPackageSignatureVerifierTests.CreateSignedPackageAsync(certificate);
        var digest = Convert.ToHexString(SHA256.HashData(package));

        await _verifier.VerifyAsync(
            new MemoryStream(package),
            digest,
            [Convert.ToHexString(SHA256.HashData(certificate.RawData))]);
    }

    [Fact]
    public async Task VerifyAsync_RejectsPackageSignedByUnknownPublisher()
    {
        using var signer = CreatePublisherCertificate();
        using var unrelatedTrustedPublisher = CreatePublisherCertificate();
        var package = await PublisherPackageSignatureVerifierTests.CreateSignedPackageAsync(signer);
        var digest = Convert.ToHexString(SHA256.HashData(package));

        var act = () => _verifier.VerifyAsync(
            new MemoryStream(package),
            digest,
            [Convert.ToHexString(SHA256.HashData(unrelatedTrustedPublisher.RawData))]);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*not trusted*");
    }

    [Fact]
    public async Task VerifyAsync_RejectsInvalidExpectedDigest()
    {
        var package = System.Text.Encoding.UTF8.GetBytes("test package");

        var act = () => _verifier.VerifyAsync(
            new MemoryStream(package),
            "not-a-sha256-digest",
            []);

        await act.Should().ThrowAsync<ArgumentException>();
    }

    private static X509Certificate2 CreatePublisherCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=Test Gateway Plugin Publisher, O=BitWrite Tests",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var usages = new OidCollection { new("1.3.6.1.5.5.7.3.3") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, critical: true));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(30));
    }
}
