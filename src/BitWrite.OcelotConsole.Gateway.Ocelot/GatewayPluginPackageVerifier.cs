using NuGet.Common;
using NuGet.Packaging;
using NuGet.Packaging.Signing;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Independently verifies exact package bytes and the NuGet author signature
/// before a Gateway is permitted to load executable Plugin code.
/// </summary>
public sealed class GatewayPluginPackageVerifier
{
    /// <summary>
    /// Gets the SHA-256 fingerprint of the product-pinned BitWrite Official Publisher certificate.
    /// </summary>
    public const string OfficialPublisherFingerprint =
        "49422B6DAC08FDF0D43BC433313D3F3F062A3EDD774F55835408FAC348FB087D";

    /// <summary>
    /// Verifies the package digest and NuGet author signature against the approved publisher fingerprints.
    /// </summary>
    /// <param name="packageStream">The exact package bytes retrieved for the published Plugin.</param>
    /// <param name="expectedContentDigest">The SHA-256 digest recorded in the Snapshot Plugin Lock.</param>
    /// <param name="approvedPublisherFingerprints">The Gateway's explicitly approved publisher certificate fingerprints.</param>
    /// <param name="cancellationToken">A token used to cancel verification.</param>
    /// <returns>A task that completes when the package is verified.</returns>
    /// <exception cref="ArgumentException">The expected digest or a publisher fingerprint is invalid.</exception>
    /// <exception cref="InvalidDataException">The package digest or author signature is invalid or untrusted.</exception>
    public async Task VerifyAsync(
        Stream packageStream,
        string expectedContentDigest,
        IEnumerable<string> approvedPublisherFingerprints,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packageStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedContentDigest);
        ArgumentNullException.ThrowIfNull(approvedPublisherFingerprints);
        if (!packageStream.CanRead)
            throw new InvalidDataException("Plugin package stream is not readable.");

        var expectedDigest = NormalizeFingerprint(expectedContentDigest);
        using var buffer = new MemoryStream();
        await packageStream.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length is 0 or > 100L * 1024 * 1024)
            throw new InvalidDataException("Plugin package must be between 1 byte and 100 MB.");

        var actualDigest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(buffer.ToArray()));
        if (!string.Equals(actualDigest, expectedDigest, StringComparison.Ordinal))
            throw new InvalidDataException("Plugin package SHA-256 digest does not match the Snapshot Plugin Lock.");

        var fingerprints = approvedPublisherFingerprints
            .Select(NormalizeFingerprint)
            .Append(OfficialPublisherFingerprint)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        buffer.Position = 0;
        using var reader = new PackageArchiveReader(buffer, leaveStreamOpen: true);
        var allowList = fingerprints.Select(fingerprint =>
            new TrustedSignerAllowListEntry(
                VerificationTarget.Author,
                SignaturePlacement.PrimarySignature,
                fingerprint,
                HashAlgorithmName.SHA256,
                allowUntrustedRoot: true)).ToArray();
        var trustedHashAlgorithms = fingerprints.Select(fingerprint =>
            new KeyValuePair<string, HashAlgorithmName>(fingerprint, HashAlgorithmName.SHA256)).ToArray();
        var providers = new ISignatureVerificationProvider[]
        {
            new IntegrityVerificationProvider(),
            new AllowListVerificationProvider(
                allowList,
                requireNonEmptyAllowList: true,
                emptyListErrorMessage: "No trusted Plugin publishers are configured on this Gateway.",
                noMatchErrorMessage: "Plugin package signer is not trusted by this Gateway."),
            new SignatureTrustAndValidityVerificationProvider(trustedHashAlgorithms)
        };

        var result = await new PackageSignatureVerifier(providers)
            .VerifySignaturesAsync(
                reader,
                SignedPackageVerifierSettings.GetRequireModeDefaultPolicy(),
                cancellationToken);
        if (!result.IsSigned || !result.IsValid)
            throw new InvalidDataException("Plugin package does not have a valid author signature from a trusted publisher.");
    }

    private static string NormalizeFingerprint(string fingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        var normalized = fingerprint.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A SHA-256 publisher certificate fingerprint is required.", nameof(fingerprint));
        return normalized;
    }
}
