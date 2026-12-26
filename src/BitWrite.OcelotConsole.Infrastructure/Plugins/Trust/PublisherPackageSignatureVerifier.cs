using System.Security.Cryptography;
using NuGet.Packaging;
using NuGet.Packaging.Signing;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;

/// <summary>Verifies NuGet author signatures against explicitly pinned publisher certificates.</summary>
public static class PublisherPackageSignatureVerifier
{
    public static async Task VerifyOfficialPublisherAsync(
        Stream packageStream,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packageStream);
        using var reader = new PackageArchiveReader(packageStream, leaveStreamOpen: true);
        var allowList = new[]
        {
            new TrustedSignerAllowListEntry(
                VerificationTarget.Author,
                SignaturePlacement.PrimarySignature,
                OfficialPublisherTrust.Fingerprint,
                HashAlgorithmName.SHA256,
                allowUntrustedRoot: true)
        };
        var providers = new ISignatureVerificationProvider[]
        {
            new IntegrityVerificationProvider(),
            new AllowListVerificationProvider(
                allowList,
                requireNonEmptyAllowList: true,
                emptyListErrorMessage: "No trusted Plugin publishers are configured.",
                noMatchErrorMessage: "The Plugin package signer is not trusted."),
            new SignatureTrustAndValidityVerificationProvider(
                [new KeyValuePair<string, HashAlgorithmName>(OfficialPublisherTrust.Fingerprint, HashAlgorithmName.SHA256)])
        };
        var settings = SignedPackageVerifierSettings.GetRequireModeDefaultPolicy();
        var result = await new PackageSignatureVerifier(providers)
            .VerifySignaturesAsync(reader, settings, cancellationToken);
        if (!result.IsSigned || !result.IsValid)
            throw new InvalidDataException("The Plugin package must have a valid NuGet author signature from a trusted publisher.");
    }
}
