using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;

/// <summary>Product-shipped trust anchor for the BitWrite Official Publisher.</summary>
public static class OfficialPublisherTrust
{
    public const string Fingerprint = "49422B6DAC08FDF0D43BC433313D3F3F062A3EDD774F55835408FAC348FB087D";
    private const string ResourceName = "BitWrite.OcelotConsole.Infrastructure.Plugins.Trust.bitwrite-official-publisher.cer";

    public static X509Certificate2 LoadCertificate()
    {
        using var stream = typeof(OfficialPublisherTrust).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("The BitWrite Official Publisher certificate resource is missing.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        var certificate = X509CertificateLoader.LoadCertificate(buffer.ToArray());
        var fingerprint = Convert.ToHexString(SHA256.HashData(certificate.RawData));
        if (!string.Equals(fingerprint, Fingerprint, StringComparison.Ordinal))
        {
            certificate.Dispose();
            throw new InvalidOperationException("The bundled BitWrite Official Publisher certificate fingerprint is invalid.");
        }
        return certificate;
    }
}
