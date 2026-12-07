using System.Security.Cryptography;
using System.Text;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

/// <summary>
/// Server-held configuration for Gateway bootstrap secrets.
/// </summary>
/// <param name="Pepper">The HMAC pepper. Never stored in Redis or returned by an API.</param>
public sealed record GatewayBootstrapOptions(string Pepper)
{
    /// <summary>
    /// Validates that a pepper is configured.
    /// </summary>
    /// <returns><see langword="true"/> when the pepper is usable.</returns>
    public bool HasPepper => !string.IsNullOrWhiteSpace(Pepper);
}

/// <summary>
/// Validates and fingerprints deployment-provisioned Gateway bootstrap secrets.
/// </summary>
public static class GatewayBootstrapSecret
{
    /// <summary>
    /// Decodes a Base64URL secret and enforces the 32-byte minimum.
    /// </summary>
    /// <param name="secret">The raw secret string.</param>
    /// <param name="bytes">The decoded bytes.</param>
    /// <returns><see langword="true"/> when the secret is valid.</returns>
    public static bool TryDecode(string? secret, out byte[] bytes)
    {
        bytes = [];

        if (string.IsNullOrWhiteSpace(secret) || secret.Any(char.IsWhiteSpace))
        {
            return false;
        }

        var normalized = secret.Replace('-', '+').Replace('_', '/');
        normalized = normalized.PadRight(
            normalized.Length + ((4 - normalized.Length % 4) % 4),
            '=');

        var buffer = new byte[normalized.Length];
        if (!Convert.TryFromBase64String(normalized, buffer, out var written) || written < 32)
        {
            return false;
        }

        bytes = buffer[..written];
        return true;
    }

    /// <summary>
    /// Computes the HMAC-SHA256 fingerprint stored by the Control Plane.
    /// </summary>
    /// <param name="secretBytes">The decoded secret bytes.</param>
    /// <param name="pepper">The server-held pepper.</param>
    /// <returns>A lowercase hexadecimal fingerprint.</returns>
    public static string ComputeFingerprint(byte[] secretBytes, string pepper)
    {
        var pepperBytes = Encoding.UTF8.GetBytes(pepper);
        var hash = HMACSHA256.HashData(pepperBytes, secretBytes);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// Compares two fingerprint strings in fixed time.
    /// </summary>
    /// <param name="left">The computed fingerprint.</param>
    /// <param name="right">The stored fingerprint.</param>
    /// <returns><see langword="true"/> when the fingerprints match.</returns>
    public static bool FingerprintEquals(string left, string? right)
    {
        if (right is null)
        {
            return false;
        }

        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);

        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }
}
