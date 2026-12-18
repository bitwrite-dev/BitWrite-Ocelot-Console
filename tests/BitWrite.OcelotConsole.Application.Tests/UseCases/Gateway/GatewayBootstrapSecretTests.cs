using BitWrite.OcelotConsole.Application.UseCases.Gateway;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Gateway;

public sealed class GatewayBootstrapSecretTests
{
    [Fact]
    public void TryDecode_Accepts32RandomBytesBase64Url()
    {
        var bytes = new byte[32];
        Random.Shared.NextBytes(bytes);
        var secret = Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');

        GatewayBootstrapSecret.TryDecode(secret, out var decoded).Should().BeTrue();
        decoded.Should().HaveCount(32);
    }

    [Theory]
    [InlineData("too-short")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not base64 !!!")]
    public void TryDecode_RejectsMalformedOrUndersizedSecrets(string secret)
    {
        GatewayBootstrapSecret.TryDecode(secret, out _).Should().BeFalse();
    }

    [Fact]
    public void Fingerprint_IsStableAndFixedTimeComparable()
    {
        var bytes = new byte[32];
        Random.Shared.NextBytes(bytes);
        var first = GatewayBootstrapSecret.ComputeFingerprint(bytes, "pepper");
        var second = GatewayBootstrapSecret.ComputeFingerprint(bytes, "pepper");

        first.Should().Be(second);
        GatewayBootstrapSecret.FingerprintEquals(first, second).Should().BeTrue();

        var differentFirstHexDigit = second[0] == '0' ? '1' : '0';
        var differentFingerprint = differentFirstHexDigit + second[1..];
        GatewayBootstrapSecret.FingerprintEquals(first, differentFingerprint).Should().BeFalse();
        GatewayBootstrapSecret.FingerprintEquals(first, null).Should().BeFalse();
    }

    [Fact]
    public void Fingerprint_DiffersWithDifferentPepper()
    {
        var bytes = new byte[32];
        Random.Shared.NextBytes(bytes);
        var first = GatewayBootstrapSecret.ComputeFingerprint(bytes, "pepper-one");
        var second = GatewayBootstrapSecret.ComputeFingerprint(bytes, "pepper-two");

        first.Should().NotBe(second);
    }
}
