using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;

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
        using var package = new MemoryStream();
        using (var archive = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("placeholder.txt");
            await using var writer = new StreamWriter(entry.Open(), Encoding.UTF8);
            await writer.WriteAsync("unsigned package");
        }
        package.Position = 0;

        var act = () => PublisherPackageSignatureVerifier.VerifyOfficialPublisherAsync(package);

        await act.Should().ThrowAsync<InvalidDataException>()
            .WithMessage("*valid NuGet author signature*");
    }
}
