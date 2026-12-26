using NuGet.Common;
using NuGet.Packaging;
using NuGet.Packaging.Signing;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;

/// <summary>Verifies NuGet author signatures against explicitly pinned publisher certificates.</summary>
public static class PublisherPackageSignatureVerifier
{
    public static Task VerifyOfficialPublisherAsync(
        Stream packageStream,
        CancellationToken cancellationToken = default) =>
        VerifyAsync(packageStream, [OfficialPublisherTrust.Fingerprint], cancellationToken);

    public static async Task VerifyAsync(
        Stream packageStream,
        IEnumerable<string> trustedFingerprints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packageStream);
        ArgumentNullException.ThrowIfNull(trustedFingerprints);

        var fingerprints = trustedFingerprints
            .Select(NormalizeFingerprint)
            .Append(OfficialPublisherTrust.Fingerprint)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (fingerprints.Length == 0)
            throw new InvalidOperationException("No trusted Plugin publishers are configured.");

        using var reader = new PackageArchiveReader(packageStream, leaveStreamOpen: true);
        var allowList = fingerprints.Select(fingerprint =>
            new TrustedSignerAllowListEntry(
                VerificationTarget.Author,
                SignaturePlacement.PrimarySignature,
                fingerprint,
                HashAlgorithmName.SHA256,
                // Trust is established by the explicitly pinned SHA-256 certificate
                // fingerprint, not by a public CA chain. This also supports offline
                // customer-approved publisher certificates.
                allowUntrustedRoot: true)).ToArray();
        var trustedHashAlgorithms = fingerprints.Select(fingerprint =>
            new KeyValuePair<string, HashAlgorithmName>(fingerprint, HashAlgorithmName.SHA256)).ToArray();
        var providers = new ISignatureVerificationProvider[]
        {
            new IntegrityVerificationProvider(),
            new AllowListVerificationProvider(
                allowList,
                requireNonEmptyAllowList: true,
                emptyListErrorMessage: "No trusted Plugin publishers are configured.",
                noMatchErrorMessage: "The Plugin package signer is not trusted."),
            new SignatureTrustAndValidityVerificationProvider(trustedHashAlgorithms)
        };
        var settings = SignedPackageVerifierSettings.GetRequireModeDefaultPolicy();
        var result = await new PackageSignatureVerifier(providers)
            .VerifySignaturesAsync(reader, settings, cancellationToken);
        if (!result.IsSigned || !result.IsValid)
            throw new InvalidDataException("The Plugin package must have a valid NuGet author signature from a trusted publisher.");
    }

    private static string NormalizeFingerprint(string fingerprint)
    {
        var normalized = fingerprint.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A SHA-256 publisher certificate fingerprint is required.", nameof(fingerprint));
        return normalized;
    }
}
