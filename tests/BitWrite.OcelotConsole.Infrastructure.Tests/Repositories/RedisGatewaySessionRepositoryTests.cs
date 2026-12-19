using System.Globalization;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

/// <summary>
/// Real-Redis proof of the Stage 3 atomic session protocol. Each test uses a
/// unique Gateway id so concurrent test execution cannot share state.
/// </summary>
public sealed class RedisGatewaySessionRepositoryTests : IAsyncLifetime
{
    private IConnectionMultiplexer _redis = null!;
    private IDatabase _database = null!;
    private RedisGatewaySessionRepository _repository = null!;
    private readonly EnvironmentName _environment = EnvironmentName.From("development");

    public Task InitializeAsync()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        options.ConnectTimeout = 2000;
        _redis = ConnectionMultiplexer.Connect(options);

        for (var attempt = 0; attempt < 100 && !_redis.IsConnected; attempt++)
        {
            Thread.Sleep(50);
        }

        if (!_redis.IsConnected)
        {
            throw new InvalidOperationException("Redis is not reachable at localhost:6379.");
        }

        _database = _redis.GetDatabase();
        _repository = new RedisGatewaySessionRepository(_redis);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        _redis.Dispose();
        return Task.CompletedTask;
    }

    [Fact]
    public async Task InitializeRegistration_AndLegacyHeartbeat_RemainCompatible()
    {
        var id = NewId();
        await CreateGatewayAsync(id);

        await _repository.InitializeRegistrationAsync(id, _environment, CancellationToken.None);
        var state = await _repository.GetAsync(id, _environment, CancellationToken.None);

        state!.ProtocolMode.Should().Be(GatewayProtocolMode.Legacy);
        state.RegistrationGeneration.Should().Be(1);
        state.ActiveSessionId.Should().BeNull();

        var heartbeat = await _repository.RecordHeartbeatAsync(
            id,
            _environment,
            RuntimeStatus.Active.Value,
            null,
            null,
            null,
            CancellationToken.None);

        heartbeat.Accepted.Should().BeTrue();
        heartbeat.ProtocolMode.Should().Be(GatewayProtocolMode.Legacy);
    }

    [Fact]
    public async Task SessionAndBootstrapOperationsRejectAnotherEnvironment()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        var other = EnvironmentName.From("production");

        (await _repository.GetAsync(id, other, CancellationToken.None)).Should().BeNull();

        var acquire = await _repository.AcquireSessionAsync(
            id,
            other,
            "fingerprint",
            1,
            "nonce",
            "session",
            CancellationToken.None);
        acquire.Succeeded.Should().BeFalse();
        acquire.RejectedCode.Should().Be("GATEWAY_ENVIRONMENT_MISMATCH");

        (await _repository.RegisterSecretAsync(
            id,
            other,
            "other-fingerprint",
            rotate: true,
            CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task MissingEnvironmentAssociationFailsClosed()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await _database.HashDeleteAsync(RedisKeyHelper.Gateway(id), "Environment");

        var act = () => _repository.GetAsync(id, _environment, CancellationToken.None);
        await act.Should().ThrowAsync<InvalidOperationException>();

        var heartbeat = await _repository.RecordHeartbeatAsync(
            id,
            _environment,
            RuntimeStatus.Active.Value,
            null,
            null,
            null,
            CancellationToken.None);
        heartbeat.Accepted.Should().BeFalse();
        heartbeat.RejectedCode.Should().Be("GATEWAY_ENVIRONMENT_MISSING");
    }

    [Fact]
    public async Task DecommissionedGatewayCannotInitializeOrRegisterASecret()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [new HashEntry("IsDecommissioned", "true")]);

        var initialize = () => _repository.InitializeRegistrationAsync(
            id, _environment, CancellationToken.None);
        await initialize.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*DECOMMISSIONED*");
        (await _repository.RegisterSecretAsync(
            id, _environment, "fingerprint", false, CancellationToken.None))
            .Should().BeFalse();
    }

    [Fact]
    public async Task DecommissionedGatewayCannotAcquireASession()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [new HashEntry("IsDecommissioned", "true")]);

        var result = await AcquireAsync(id, 1, "nonce-1", "session-1");

        result.Succeeded.Should().BeFalse();
        result.RejectedCode.Should().Be("GATEWAY_DECOMMISSIONED");
    }

    [Fact]
    public async Task FirstAcquisition_ActivatesSessionAndProtocolMode()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");

        var result = await AcquireAsync(id, 1, "nonce-1", "session-1");

        result.Succeeded.Should().BeTrue();
        result.SessionId.Should().Be("session-1");
        result.SessionToken.Should().Be(1);
        result.ProtocolMode.Should().Be(GatewayProtocolMode.SessionAware);
        result.LeaseExpiresAtUtc.Should().NotBeNull();

        var state = await _repository.GetAsync(id, _environment, CancellationToken.None);
        state!.ProtocolMode.Should().Be(GatewayProtocolMode.SessionAware);
    }

    [Fact]
    public async Task Acquisition_DuringActiveLease_IsRejected()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        await AcquireAsync(id, 1, "nonce-1", "session-1");

        var second = await AcquireAsync(id, 1, "nonce-2", "session-2");

        second.Succeeded.Should().BeFalse();
        second.RejectedCode.Should().Be("GATEWAY_SESSION_ALREADY_ACTIVE");
    }

    [Fact]
    public async Task Heartbeat_FromLegacyRequest_AfterSessionAware_IsRejected()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        var session = await AcquireAsync(id, 1, "nonce-1", "session-1");

        var legacy = await _repository.RecordHeartbeatAsync(
            id,
            _environment,
            RuntimeStatus.Active.Value,
            null,
            null,
            null,
            CancellationToken.None);

        legacy.Accepted.Should().BeFalse();
        legacy.RejectedCode.Should().Be("GATEWAY_PROTOCOL_MODE_ALREADY_SESSION_AWARE");

        var sessionAware = await _repository.RecordHeartbeatAsync(
            id,
            _environment,
            RuntimeStatus.Active.Value,
            session.RegistrationGeneration,
            session.SessionId,
            session.SessionToken,
            CancellationToken.None);
        sessionAware.Accepted.Should().BeTrue();
    }

    [Fact]
    public async Task ExpiredLease_PermitsNewSession_AndIncrementsToken()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        var first = await AcquireAsync(id, 1, "nonce-1", "session-1");

        var now = await ServerUnixSecondsAsync();
        await _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [new HashEntry("LeaseExpiresAtUnixSeconds", (now - 1).ToString(CultureInfo.InvariantCulture))]);

        var second = await AcquireAsync(id, 1, "nonce-2", "session-2");

        second.Succeeded.Should().BeTrue();
        second.SessionId.Should().Be("session-2");
        second.SessionToken.Should().BeGreaterThan(first.SessionToken);
        second.LeaseExpiresAtUtc.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(1));
    }

    [Fact]
    public async Task RotationAndRevocation_InvalidateSession_WithoutRevertingProtocolMode()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        await AcquireAsync(id, 1, "nonce-1", "session-1");

        (await _repository.RegisterSecretAsync(id, _environment, "new-fingerprint", true, CancellationToken.None)).Should().BeTrue();
        var afterRotation = await _repository.GetAsync(id, _environment, CancellationToken.None);
        afterRotation!.ProtocolMode.Should().Be(GatewayProtocolMode.SessionAware);
        afterRotation.RegistrationGeneration.Should().Be(1);
        afterRotation.ActiveSessionId.Should().BeNull();

        (await _repository.RevokeSecretAsync(id, _environment, CancellationToken.None)).Should().BeTrue();
        var afterRevoke = await _repository.GetAsync(id, _environment, CancellationToken.None);
        afterRevoke!.ProtocolMode.Should().Be(GatewayProtocolMode.SessionAware);
        afterRevoke.BootstrapFingerprint.Should().BeNull();
    }

    [Fact]
    public async Task SameNonceReplay_WhileActive_ReturnsOriginalSession()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        var first = await AcquireAsync(id, 1, "nonce-1", "session-1");
        var replay = await AcquireAsync(id, 1, "nonce-1", "session-2");

        replay.Succeeded.Should().BeTrue();
        replay.SessionId.Should().Be(first.SessionId);
        replay.SessionToken.Should().Be(first.SessionToken);
    }

    [Fact]
    public async Task SameNonceReplay_AfterInvalidation_IsRejected()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");
        await AcquireAsync(id, 1, "nonce-1", "session-1");

        await _database.HashDeleteAsync(
            RedisKeyHelper.Gateway(id),
            "ActiveSessionId");

        var replay = await AcquireAsync(id, 1, "nonce-1", "session-2");
        replay.Succeeded.Should().BeFalse();
        replay.RejectedCode.Should().Be("GATEWAY_SESSION_NOT_ACTIVE_CONFLICT");
    }

    [Fact]
    public async Task SameNonce_OnDifferentGatewayRegistrations_IsIsolated()
    {
        var firstId = NewId();
        var secondId = NewId();

        await CreateGatewayAsync(firstId);
        await CreateGatewayAsync(secondId);
        await SetFingerprintAsync(firstId, "fingerprint");
        await SetFingerprintAsync(secondId, "fingerprint");

        var first = await AcquireAsync(firstId, 1, "shared-nonce", "session-1");
        var second = await AcquireAsync(secondId, 1, "shared-nonce", "session-2");

        first.Succeeded.Should().BeTrue();
        second.Succeeded.Should().BeTrue();
        second.SessionId.Should().Be("session-2");
    }

    [Fact]
    public async Task ConcurrentSameNonce_ProducesOneSession()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");

        var tasks = Enumerable.Range(0, 12)
            .Select(index => AcquireAsync(id, 1, "shared-nonce", $"session-{index}"))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        results.Should().OnlyContain(result => result.Succeeded);
        results.Select(result => result.SessionId).Distinct().Should().ContainSingle();
        results.Select(result => result.SessionToken).Distinct().Should().ContainSingle();
    }

    [Fact]
    public async Task ConcurrentDifferentNonce_AllowsOnlyOneActiveSession()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");

        var tasks = Enumerable.Range(0, 12)
            .Select(index => AcquireAsync(id, 1, $"nonce-{index}", $"session-{index}"))
            .ToArray();
        var results = await Task.WhenAll(tasks);

        results.Count(result => result.Succeeded).Should().Be(1);
        results.Count(result => result.RejectedCode == "GATEWAY_SESSION_ALREADY_ACTIVE")
            .Should().Be(11);
    }

    [Fact]
    public async Task LeaseExpiry_UsesRedisServerTime()
    {
        var id = NewId();
        await CreateGatewayAsync(id);
        await SetFingerprintAsync(id, "fingerprint");

        var before = await ServerUnixSecondsAsync();
        var result = await AcquireAsync(id, 1, "nonce-1", "session-1");
        var after = await ServerUnixSecondsAsync();

        result.LeaseExpiresAtUtc!.Value.ToUnixTimeSeconds().Should().BeInRange(
            before + GatewayObservationPolicy.SessionLeaseSeconds,
            after + GatewayObservationPolicy.SessionLeaseSeconds);
    }

    private Task<GatewaySessionAcquisitionResult> AcquireAsync(
        GatewayId id,
        long generation,
        string nonce,
        string sessionId) =>
        _repository.AcquireSessionAsync(
            id,
            _environment,
            "fingerprint",
            generation,
            nonce,
            sessionId,
            CancellationToken.None);

    private async Task CreateGatewayAsync(GatewayId id)
    {
        var key = RedisKeyHelper.Gateway(id);
        await _database.HashSetAsync(
            key,
            [
                new HashEntry("Id", id.Value.ToString()),
                new HashEntry("Name", "test-gateway"),
                new HashEntry("Description", ""),
                new HashEntry("Status", "Disconnected"),
                new HashEntry("Environment", "development"),
                new HashEntry("CreatedAt", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("UpdatedAt", DateTimeOffset.UtcNow.ToString("O")),
                new HashEntry("LastHeartbeat", ""),
            ]);
    }

    private Task SetFingerprintAsync(GatewayId id, string fingerprint) =>
        _database.HashSetAsync(
            RedisKeyHelper.Gateway(id),
            [new HashEntry("BootstrapFingerprint", fingerprint)]);

    private async Task<long> ServerUnixSecondsAsync()
    {
        var result = await _database.ExecuteAsync("TIME");
        var values = (RedisResult[])result!;
        return (long)values[0]!;
    }

    private static GatewayId NewId() =>
        GatewayId.From(Guid.NewGuid());
}
