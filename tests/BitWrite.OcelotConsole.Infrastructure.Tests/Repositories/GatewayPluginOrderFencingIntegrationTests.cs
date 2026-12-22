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

public sealed class GatewayPluginOrderFencingIntegrationTests : IAsyncLifetime
{
    private const string FirstLockToken = "epoch:1:first";
    private const string SecondLockToken = "epoch:1:second";
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly EnvironmentName _environment = EnvironmentName.From($"pe0602order{Guid.NewGuid():N}");
    private readonly string _firstPluginId = $"plugin-a-{Guid.NewGuid():N}";
    private readonly string _secondPluginId = $"plugin-z-{Guid.NewGuid():N}";
    private readonly RedisPluginActivationProfileRepository _repository;
    private readonly IDatabase _database;

    public GatewayPluginOrderFencingIntegrationTests()
    {
        _database = _redis.GetDatabase();
        _repository = new RedisPluginActivationProfileRepository(
            _redis,
            new FixedEnvironmentContext(_environment));
    }

    public async Task InitializeAsync()
    {
        await _repository.TryUpdateAsync(PluginActivationProfile.Create(), 1);
        foreach (var pluginId in new[] { _firstPluginId, _secondPluginId })
        {
            await _database.HashSetAsync(
                RedisKeyHelper.Plugin(PluginId.From(pluginId)),
                [
                    new HashEntry("RegistrationIncarnation", "1"),
                    new HashEntry("RegistrationRevision", "1"),
                ]);
        }

        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_firstPluginId}"),
            FirstLockToken,
            TimeSpan.FromMinutes(1));
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_secondPluginId}"),
            SecondLockToken,
            TimeSpan.FromMinutes(1));
    }

    public async Task DisposeAsync()
    {
        var keys = new List<RedisKey>
        {
            RedisKeyHelper.PluginActivationProfile(_environment),
            RedisKeyHelper.ConfigurationRevision(_environment),
        };
        foreach (var pluginId in new[] { _firstPluginId, _secondPluginId })
        {
            keys.Add(RedisKeyHelper.Plugin(PluginId.From(pluginId)));
            keys.Add(RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}"));
            keys.Add($"{RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}")}:fence");
        }

        await _database.KeyDeleteAsync(keys.ToArray());
        _redis.Dispose();
    }

    [Fact]
    public async Task ValidFencesPersistTheGatewayOrder()
    {
        var profile = await MutatedProfileAsync();

        var updated = await FencedWriteAsync(profile, 1);

        updated.Should().BeTrue();
        var loaded = await _repository.GetAsync();
        loaded.Revision.Should().Be(2);
        loaded.GatewayPluginOrder.Select(id => id.Value).Should().Equal(_secondPluginId, _firstPluginId);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    [Fact]
    public async Task StaleTokenForAnyPluginIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();
        await _database.StringSetAsync(
            RedisKeyHelper.DistributedLock($"plugin-reference:{_secondPluginId}"),
            "epoch:2:new-owner");

        var act = () => FencedWriteAsync(profile, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedIncarnationIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var act = () => FencedWriteAsync(profile, 1, secondIncarnation: 2);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedRegistrationRevisionIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var act = () => FencedWriteAsync(profile, 1, secondRegistrationRevision: 2);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task StaleProfileRevisionIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var updated = await FencedWriteAsync(profile, 2);

        updated.Should().BeFalse();
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task NonCanonicalConfigurationRevisionIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();
        var revisionKey = RedisKeyHelper.ConfigurationRevision(_environment);
        await _database.StringSetAsync(revisionKey, "01");

        var act = () => FencedWriteAsync(profile, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
        (await _repository.GetAsync()).Revision.Should().Be(1);
        (await _repository.GetAsync()).GatewayPluginOrder.Should().BeEmpty();
        (await _database.StringGetAsync(revisionKey)).ToString().Should().Be("01");
    }

    [Fact]
    public async Task InvalidRegistrationKeyTypeIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();
        var registrationKey = RedisKeyHelper.Plugin(PluginId.From(_secondPluginId));
        await _database.KeyDeleteAsync(registrationKey);
        await _database.StringSetAsync(registrationKey, "not-a-registration-hash");

        var act = () => FencedWriteAsync(profile, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_SETTINGS_INVALID_STATE");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task ExistingNonFencedCallerRetainsItsBehavior()
    {
        var profile = await MutatedProfileAsync();

        var updated = await _repository.TryUpdateAsync(profile, 1);

        updated.Should().BeTrue();
        var loaded = await _repository.GetAsync();
        loaded.Revision.Should().Be(2);
        loaded.GatewayPluginOrder.Select(id => id.Value).Should().Equal(_secondPluginId, _firstPluginId);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    private async Task<PluginActivationProfile> MutatedProfileAsync()
    {
        var profile = await _repository.GetAsync();
        profile.SetGatewayPluginOrder([PluginId.From(_secondPluginId), PluginId.From(_firstPluginId)]);
        return profile;
    }

    private Task<bool> FencedWriteAsync(
        PluginActivationProfile profile,
        long expectedRevision,
        string? firstToken = null,
        string? secondToken = null,
        long firstIncarnation = 1,
        long secondIncarnation = 1,
        long firstRegistrationRevision = 1,
        long secondRegistrationRevision = 1) =>
        _repository.TryUpdateGatewayOrderFencedAsync(
            [PluginId.From(_firstPluginId), PluginId.From(_secondPluginId)],
            [firstToken ?? FirstLockToken, secondToken ?? SecondLockToken],
            [firstIncarnation, secondIncarnation],
            [firstRegistrationRevision, secondRegistrationRevision],
            profile,
            expectedRevision);

    private async Task AssertUnchangedAsync()
    {
        var loaded = await _repository.GetAsync();
        loaded.Revision.Should().Be(1);
        loaded.GatewayPluginOrder.Should().BeEmpty();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
    }
}
