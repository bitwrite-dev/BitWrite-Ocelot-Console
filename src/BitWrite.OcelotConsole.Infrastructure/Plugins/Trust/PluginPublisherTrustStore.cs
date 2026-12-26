using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.AuditLog;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;

/// <summary>
/// Stores customer-approved publisher certificates. Importing a certificate never grants trust.
/// </summary>
public sealed class PluginPublisherTrustStore
{
    private const string IndexKey = "ocelot:index:plugin-publishers";
    private const string KeyPrefix = "ocelot:plugin-publisher:";
    private const string ReplaceIfUnchangedScript = """
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 0 end
        redis.call('SET', KEYS[1], ARGV[2])
        return 1
        """;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDatabase _database;
    private readonly IAuditLogRepository _audit;

    public PluginPublisherTrustStore(
        IConnectionMultiplexer connection,
        IAuditLogRepository audit)
    {
        ArgumentNullException.ThrowIfNull(connection);
        _database = connection.GetDatabase();
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
    }

    public async Task<IReadOnlyList<PluginPublisherCertificate>> ListAsync(CancellationToken cancellationToken = default)
    {
        var fingerprints = await _database.SetMembersAsync(IndexKey);
        var result = new List<PluginPublisherCertificate>(fingerprints.Length);
        foreach (var fingerprint in fingerprints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var value = await _database.StringGetAsync(Key(fingerprint.ToString()));
            if (!value.IsNullOrEmpty &&
                JsonSerializer.Deserialize<PluginPublisherCertificate>(value.ToString(), JsonOptions) is { } item)
                result.Add(item);
        }

        return result.OrderBy(x => x.Subject, StringComparer.OrdinalIgnoreCase)
            .ThenBy(x => x.Fingerprint, StringComparer.Ordinal).ToArray();
    }

    public async Task<PluginPublisherCertificate> ImportAsync(
        Stream certificateStream,
        string fileName,
        string actor,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(certificateStream);
        ArgumentException.ThrowIfNullOrWhiteSpace(actor);

        using var buffer = new MemoryStream();
        await certificateStream.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length is 0 or > 1024 * 1024)
            throw new InvalidDataException("Publisher certificate must be between 1 byte and 1 MB.");

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadCertificate(buffer.ToArray());
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("Only a public X.509 certificate in DER or PEM form is accepted; private-key containers are not supported.", ex);
        }

        using (certificate)
        {
            if (certificate.HasPrivateKey)
                throw new InvalidDataException("Publisher private keys must never be imported.");
            if (certificate.NotAfter.ToUniversalTime() <= DateTime.UtcNow ||
                certificate.NotBefore.ToUniversalTime() > DateTime.UtcNow)
                throw new InvalidDataException("Publisher certificate is not currently valid.");

            var codeSigning = certificate.Extensions
                .OfType<X509EnhancedKeyUsageExtension>()
                .SelectMany(extension => extension.EnhancedKeyUsages.Cast<Oid>())
                .Any(oid => oid.Value == "1.3.6.1.5.5.7.3.3");
            if (!codeSigning)
                throw new InvalidDataException("Publisher certificate must include the Code Signing extended key usage.");

            var fingerprint = Convert.ToHexString(SHA256.HashData(certificate.RawData));
            if (string.Equals(fingerprint, OfficialPublisherTrust.Fingerprint, StringComparison.Ordinal))
                throw new InvalidOperationException("The BitWrite Official Publisher is already trusted by the product.");

            var item = new PluginPublisherCertificate(
                fingerprint,
                certificate.Subject,
                Convert.ToBase64String(certificate.RawData),
                certificate.NotBefore.ToUniversalTime(),
                certificate.NotAfter.ToUniversalTime(),
                "Pending",
                Path.GetFileName(fileName),
                actor,
                DateTimeOffset.UtcNow,
                null,
                null);

            var json = JsonSerializer.Serialize(item, JsonOptions);
            var added = await _database.StringSetAsync(Key(fingerprint), json, when: When.NotExists);
            await _database.SetAddAsync(IndexKey, fingerprint);
            if (!added)
            {
                var existing = await GetAsync(fingerprint, cancellationToken);
                if (existing is not null)
                    return existing;
                throw new InvalidOperationException("Publisher certificate already exists but its metadata is unavailable.");
            }

            await WriteAuditAsync(actor, "PluginPublisherCertificateImported", fingerprint,
                new { item.Subject, item.Fingerprint, item.Status });
            return item;
        }
    }

    public async Task<PluginPublisherCertificate> ApproveAsync(
        string fingerprint,
        string confirmedFingerprint,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeFingerprint(fingerprint);
        if (!string.Equals(normalized, NormalizeFingerprint(confirmedFingerprint), StringComparison.Ordinal))
            throw new InvalidOperationException("The confirmed fingerprint does not match the certificate fingerprint.");

        var current = await GetAsync(normalized, cancellationToken)
            ?? throw new KeyNotFoundException("Publisher certificate was not found.");
        if (!string.Equals(current.Status, "Pending", StringComparison.Ordinal))
            throw new InvalidOperationException("Only a pending publisher certificate can be approved.");

        var approved = current with
        {
            Status = "Approved",
            ApprovedBy = actor,
            ApprovedAt = DateTimeOffset.UtcNow
        };
        await ReplaceAsync(normalized, current, approved);
        await WriteAuditAsync(actor, "PluginPublisherCertificateApproved", normalized,
            new { approved.Subject, approved.Fingerprint, approved.Status });
        return approved;
    }

    public async Task<PluginPublisherCertificate> WithdrawAsync(
        string fingerprint,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var normalized = NormalizeFingerprint(fingerprint);
        var current = await GetAsync(normalized, cancellationToken)
            ?? throw new KeyNotFoundException("Publisher certificate was not found.");
        if (!string.Equals(current.Status, "Approved", StringComparison.Ordinal))
            throw new InvalidOperationException("Only an approved publisher certificate can be withdrawn.");

        var withdrawn = current with { Status = "Withdrawn" };
        await ReplaceAsync(normalized, current, withdrawn);
        await WriteAuditAsync(actor, "PluginPublisherCertificateWithdrawn", normalized,
            new { withdrawn.Subject, withdrawn.Fingerprint, withdrawn.Status });
        return withdrawn;
    }

    public async Task<IReadOnlyList<string>> GetTrustedFingerprintsAsync(CancellationToken cancellationToken = default)
    {
        var fingerprints = new List<string> { OfficialPublisherTrust.Fingerprint };
        foreach (var item in await ListAsync(cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(item.Status, "Approved", StringComparison.Ordinal) &&
                item.NotAfterUtc > DateTime.UtcNow &&
                item.NotBeforeUtc <= DateTime.UtcNow)
                fingerprints.Add(item.Fingerprint);
        }

        return fingerprints.Distinct(StringComparer.Ordinal).ToArray();
    }

    public async Task<IReadOnlyList<X509Certificate2>> GetTrustedCertificatesAsync(CancellationToken cancellationToken = default)
    {
        var certificates = new List<X509Certificate2> { OfficialPublisherTrust.LoadCertificate() };
        foreach (var item in await ListAsync(cancellationToken))
        {
            if (string.Equals(item.Status, "Approved", StringComparison.Ordinal))
            {
                var certificate = X509CertificateLoader.LoadCertificate(Convert.FromBase64String(item.CertificateDerBase64));
                if (certificate.NotAfter.ToUniversalTime() > DateTime.UtcNow &&
                    certificate.NotBefore.ToUniversalTime() <= DateTime.UtcNow)
                    certificates.Add(certificate);
                else
                    certificate.Dispose();
            }
        }

        return certificates;
    }

    private async Task<PluginPublisherCertificate?> GetAsync(string fingerprint, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _database.StringGetAsync(Key(fingerprint));
        return value.IsNullOrEmpty
            ? null
            : JsonSerializer.Deserialize<PluginPublisherCertificate>(value.ToString(), JsonOptions);
    }

    private async Task ReplaceAsync(
        string fingerprint,
        PluginPublisherCertificate current,
        PluginPublisherCertificate updated)
    {
        var result = (long)await _database.ScriptEvaluateAsync(
            ReplaceIfUnchangedScript,
            [Key(fingerprint)],
            [JsonSerializer.Serialize(current, JsonOptions), JsonSerializer.Serialize(updated, JsonOptions)]);
        if (result != 1)
            throw new InvalidOperationException("Publisher trust state changed concurrently; reload and retry.");
    }

    private async Task WriteAuditAsync(string actor, string action, string fingerprint, object details)
    {
        var audit = AuditLog.Create(
            actor,
            action,
            "PluginPublisher",
            fingerprint,
            "Succeeded",
            details: JsonSerializer.Serialize(details, JsonOptions));
        await _audit.AddAsync(audit);
    }

    private static string NormalizeFingerprint(string fingerprint)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        var normalized = fingerprint.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();
        if (normalized.Length != 64 || normalized.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("A SHA-256 certificate fingerprint is required.", nameof(fingerprint));
        return normalized;
    }

    private static RedisKey Key(string fingerprint) => KeyPrefix + fingerprint;
}

public sealed record PluginPublisherCertificate(
    string Fingerprint,
    string Subject,
    string CertificateDerBase64,
    DateTime NotBeforeUtc,
    DateTime NotAfterUtc,
    string Status,
    string ImportedFileName,
    string ImportedBy,
    DateTimeOffset ImportedAt,
    string? ApprovedBy,
    DateTimeOffset? ApprovedAt);
