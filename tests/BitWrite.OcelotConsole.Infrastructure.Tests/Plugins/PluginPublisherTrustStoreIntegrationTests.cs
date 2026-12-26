using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;
using FluentAssertions;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public sealed class PluginPublisherTrustStoreIntegrationTests : IAsyncLifetime
{
    private const string IndexKey = "ocelot:index:plugin-publishers";
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly Mock<IAuditLogRepository> _audit = new();
    private readonly List<string> _fingerprints = [];
    private PluginPublisherTrustStore _store = null!;

    public Task InitializeAsync()
    {
        _store = new PluginPublisherTrustStore(_redis, _audit.Object);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        foreach (var fingerprint in _fingerprints)
        {
            await _redis.GetDatabase().KeyDeleteAsync($"ocelot:plugin-publisher:{fingerprint}");
            await _redis.GetDatabase().SetRemoveAsync(IndexKey, fingerprint);
        }

        _redis.Dispose();
    }

    [Fact]
    public async Task ImportAsync_CreatesPendingCertificate_AndDoesNotTrustIt()
    {
        using var certificate = CreatePublisherCertificate();
        var fingerprint = Fingerprint(certificate);
        _fingerprints.Add(fingerprint);

        var imported = await _store.ImportAsync(
            new MemoryStream(certificate.Export(X509ContentType.Cert)),
            "publisher.cer",
            "admin@example.test");

        imported.Fingerprint.Should().Be(fingerprint);
        imported.Status.Should().Be("Pending");
        imported.Subject.Should().Contain("CN=Third Party Publisher");
        (await _store.GetTrustedFingerprintsAsync()).Should().Contain(OfficialPublisherTrust.Fingerprint)
            .And.NotContain(fingerprint);
        _audit.Verify(x => x.AddAsync(
            It.Is<BitWrite.OcelotConsole.Domain.Aggregates.AuditLog.AuditLog>(log =>
                log.Action == "PluginPublisherCertificateImported" && log.ResourceId == fingerprint),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ApproveAsync_RequiresExactFingerprint_AndAddsPublisherToTrust()
    {
        using var certificate = CreatePublisherCertificate();
        var fingerprint = Fingerprint(certificate);
        _fingerprints.Add(fingerprint);
        await ImportAsync(certificate, fingerprint);

        var act = () => _store.ApproveAsync(fingerprint, new string('0', 64), "admin@example.test");
        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*does not match*");

        var approved = await _store.ApproveAsync(fingerprint, fingerprint, "admin@example.test");

        approved.Status.Should().Be("Approved");
        approved.ApprovedBy.Should().Be("admin@example.test");
        (await _store.GetTrustedFingerprintsAsync()).Should().Contain(fingerprint);
        _audit.Verify(x => x.AddAsync(
            It.Is<BitWrite.OcelotConsole.Domain.Aggregates.AuditLog.AuditLog>(log =>
                log.Action == "PluginPublisherCertificateApproved" && log.ResourceId == fingerprint),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task WithdrawAsync_RemovesPublisherFromTrust_AndRetainsRecord()
    {
        using var certificate = CreatePublisherCertificate();
        var fingerprint = Fingerprint(certificate);
        _fingerprints.Add(fingerprint);
        await ImportAsync(certificate, fingerprint);
        await _store.ApproveAsync(fingerprint, fingerprint, "admin@example.test");

        var withdrawn = await _store.WithdrawAsync(fingerprint, "admin@example.test");

        withdrawn.Status.Should().Be("Withdrawn");
        (await _store.GetTrustedFingerprintsAsync()).Should().NotContain(fingerprint);
        (await _store.ListAsync()).Should().ContainSingle(x => x.Fingerprint == fingerprint && x.Status == "Withdrawn");
        _audit.Verify(x => x.AddAsync(
            It.Is<BitWrite.OcelotConsole.Domain.Aggregates.AuditLog.AuditLog>(log =>
                log.Action == "PluginPublisherCertificateWithdrawn" && log.ResourceId == fingerprint),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ImportAsync_RejectsCertificateWithoutCodeSigningUsage()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=Not A Publisher", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(30));

        var act = () => _store.ImportAsync(
            new MemoryStream(certificate.Export(X509ContentType.Cert)),
            "not-a-publisher.cer",
            "admin@example.test");

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*Code Signing*");
    }

    private async Task ImportAsync(X509Certificate2 certificate, string fingerprint)
    {
        var imported = await _store.ImportAsync(
            new MemoryStream(certificate.Export(X509ContentType.Cert)),
            "publisher.cer",
            "admin@example.test");
        imported.Fingerprint.Should().Be(fingerprint);
    }

    private static X509Certificate2 CreatePublisherCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=Third Party Publisher, O=Example",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var usages = new OidCollection { new("1.3.6.1.5.5.7.3.3") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, critical: true));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(30));
    }

    private static string Fingerprint(X509Certificate2 certificate) =>
        Convert.ToHexString(SHA256.HashData(certificate.RawData));
}
