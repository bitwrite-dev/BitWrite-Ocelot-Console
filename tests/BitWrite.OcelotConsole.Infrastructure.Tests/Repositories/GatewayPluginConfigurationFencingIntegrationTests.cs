using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public sealed class GatewayPluginConfigurationFencingIntegrationTests : IAsyncLifetime
{
    private const string LockToken = "epoch:1:owner";
    private const string OriginalConfiguration = """{"limit":1}""";
    private const string UpdatedConfiguration = """{"limit":2}""";
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly EnvironmentName _environment = EnvironmentName.From($"pe0602gwcfg{Guid.NewGuid():N}");
    private readonly string _pluginId = $"plugin-{Guid.NewGuid():N}";
    private readonly RedisPluginActivationProfileRepository _repository;
    private readonly IDatabase _database;

    public GatewayPluginConfigurationFencingIntegrationTests()
    {
        _database = _redis.GetDatabase();
        _repository = new RedisPluginActivationProfileRepository(
            _redis,
            new FixedEnvironmentContext(_environment));
    }

    public async Task InitializeAsync()
    {
        var profile = PluginActivationProfile.Create();
        profile.SetGatewayPluginConfiguration(PluginId.From(_pluginId), OriginalConfiguration);
        await _repository.TryUpdateAsync(profile, 1);
        await _database.HashSetAsync(
            RedisKeyHelper.Plugin(PluginId.From(_pluginId)),
            [
                new HashEntry("RegistrationIncarnation", "1"),
                new HashEntry("RegistrationRevision", "1"),
            ]);
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}"),
            LockToken,
            TimeSpan.FromMinutes(1));
    }

    public async Task DisposeAsync()
    {
        await _database.KeyDeleteAsync(
        [
            (RedisKey)RedisKeyHelper.PluginActivationProfile(_environment),
            (RedisKey)RedisKeyHelper.ConfigurationRevision(_environment),
            (RedisKey)RedisKeyHelper.Plugin(PluginId.From(_pluginId)),
            (RedisKey)RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}"),
            (RedisKey)$"{RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}")}:fence",
        ]);
        _redis.Dispose();
    }

    [Fact]
    public async Task ValidFenceAndLifecyclePersistTheGatewayConfiguration()
    {
        var profile = await MutatedProfileAsync();

        var updated = await _repository.TryUpdateGatewayConfigurationFencedAsync(
            PluginId.From(_pluginId), profile, 2, LockToken, 1, 1);

        updated.Should().BeTrue();
        var loaded = await _repository.GetAsync();
        loaded.Revision.Should().Be(3);
        loaded.GetGatewayPluginConfiguration(PluginId.From(_pluginId)).Should().Be(UpdatedConfiguration);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    [Fact]
    public async Task StaleFencingTokenIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}"),
            "epoch:2:new-owner");

        var act = () => _repository.TryUpdateGatewayConfigurationFencedAsync(
            PluginId.From(_pluginId), profile, 2, LockToken, 1, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedIncarnationIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var act = () => _repository.TryUpdateGatewayConfigurationFencedAsync(
            PluginId.From(_pluginId), profile, 2, LockToken, 2, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedRegistrationRevisionIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var act = () => _repository.TryUpdateGatewayConfigurationFencedAsync(
            PluginId.From(_pluginId), profile, 2, LockToken, 1, 2);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task StaleProfileRevisionIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var updated = await _repository.TryUpdateGatewayConfigurationFencedAsync(
            PluginId.From(_pluginId), profile, 1, LockToken, 1, 1);

        updated.Should().BeFalse();
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task InvalidRegistrationKeyTypeIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();
        var registrationKey = RedisKeyHelper.Plugin(PluginId.From(_pluginId));
        await _database.KeyDeleteAsync(registrationKey);
        await _database.StringSetAsync(registrationKey, "not-a-registration-hash");

        var act = () => _repository.TryUpdateGatewayConfigurationFencedAsync(
            PluginId.From(_pluginId), profile, 2, LockToken, 1, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_SETTINGS_INVALID_STATE");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task ExistingNonFencedCallerRetainsItsBehavior()
    {
        var profile = await MutatedProfileAsync();

        var updated = await _repository.TryUpdateAsync(profile, 2);

        updated.Should().BeTrue();
        var loaded = await _repository.GetAsync();
        loaded.Revision.Should().Be(3);
        loaded.GetGatewayPluginConfiguration(PluginId.From(_pluginId)).Should().Be(UpdatedConfiguration);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    private async Task<PluginActivationProfile> MutatedProfileAsync()
    {
        var profile = await _repository.GetAsync();
        profile.SetGatewayPluginConfiguration(PluginId.From(_pluginId), UpdatedConfiguration);
        return profile;
    }

    private async Task AssertUnchangedAsync()
    {
        var loaded = await _repository.GetAsync();
        loaded.Revision.Should().Be(2);
        loaded.GetGatewayPluginConfiguration(PluginId.From(_pluginId)).Should().Be(OriginalConfiguration);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
    }
}
