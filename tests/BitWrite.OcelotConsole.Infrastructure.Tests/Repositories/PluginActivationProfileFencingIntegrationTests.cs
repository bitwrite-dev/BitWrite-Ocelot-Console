using System.Text.Json;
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

public sealed class PluginActivationProfileFencingIntegrationTests : IAsyncLifetime
{
    private const string LockToken = "epoch:1:owner";
    private readonly IConnectionMultiplexer _redis = ConnectionMultiplexer.Connect("localhost:6379");
    private readonly EnvironmentName _environment = EnvironmentName.From($"pe0602act{Guid.NewGuid():N}");
    private readonly string _pluginId = $"plugin-{Guid.NewGuid():N}";
    private readonly RedisPluginActivationProfileRepository _repository;
    private readonly IDatabase _database;

    public PluginActivationProfileFencingIntegrationTests()
    {
        _database = _redis.GetDatabase();
        _repository = new RedisPluginActivationProfileRepository(
            _redis,
            new FixedEnvironmentContext(_environment));
    }

    public async Task InitializeAsync()
    {
        await _repository.TryUpdateAsync(PluginActivationProfile.Create(), 1);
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
    public async Task LegacyGlobalActivationIsPromotedToGatewayAndNewWritesOmitGlobalBindings()
    {
        var now = DateTimeOffset.UtcNow.ToString("O");
        var legacyProfile = JsonSerializer.Serialize(new
        {
            globalBindings = new[]
            {
                new { pluginId = "plugin-a", activation = "Enabled" },
                new { pluginId = "plugin-b", activation = "Disabled" },
                new { pluginId = "plugin-c", activation = "Enabled" },
                new { pluginId = "plugin-d", activation = "Disabled" },
            },
            gatewayBindings = new[]
            {
                new { pluginId = "plugin-a", activation = "Disabled" },
                new { pluginId = "plugin-b", activation = "Inherit" },
                new { pluginId = "plugin-d", activation = "Enabled" },
                new { pluginId = "plugin-e", activation = "Inherit" },
            },
            gatewayPluginOrder = Array.Empty<string>(),
            serviceRoutePluginOrder = Array.Empty<string>(),
            isDraft = true,
            createdAt = now,
            updatedAt = now,
            gatewayPluginConfigurations = new Dictionary<string, string>(),
            revision = 1,
        });

        var key = RedisKeyHelper.PluginActivationProfile(_environment);
        await _database.StringSetAsync(key, legacyProfile);

        var profile = await _repository.GetAsync();

        profile.Find(PluginActivationScope.Gateway, PluginId.From("plugin-a"))!
            .Activation.Should().Be(PluginActivation.Disabled);
        profile.Find(PluginActivationScope.Gateway, PluginId.From("plugin-b"))!
            .Activation.Should().Be(PluginActivation.Disabled);
        profile.Find(PluginActivationScope.Gateway, PluginId.From("plugin-c"))!
            .Activation.Should().Be(PluginActivation.Enabled);
        profile.Find(PluginActivationScope.Gateway, PluginId.From("plugin-d"))!
            .Activation.Should().Be(PluginActivation.Enabled);
        profile.Find(PluginActivationScope.Gateway, PluginId.From("plugin-e")).Should().BeNull();

        (await _repository.TryUpdateAsync(profile, 1)).Should().BeTrue();

        var savedJson = await _database.StringGetAsync(key);
        using var saved = JsonDocument.Parse(savedJson.ToString());
        saved.RootElement.TryGetProperty("globalBindings", out _).Should().BeFalse();
        saved.RootElement.GetProperty("gatewayBindings").EnumerateArray()
            .Select(binding => binding.GetProperty("activation").GetString())
            .Should().OnlyContain(activation => activation == "Enabled" || activation == "Disabled");
    }

    [Fact]
    public async Task ValidFenceAndLifecycleAllowTheActivationWrite()
    {
        var profile = await MutatedProfileAsync();

        var updated = await _repository.TryUpdateFencedAsync(
            PluginId.From(_pluginId), profile, 1, LockToken, 1, 1);

        updated.Should().BeTrue();
        var loaded = await _repository.GetAsync();
        loaded.Find(PluginActivationScope.Gateway, PluginId.From(_pluginId))!
            .Activation.Should().Be(PluginActivation.Enabled);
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

        var act = () => _repository.TryUpdateFencedAsync(
            PluginId.From(_pluginId), profile, 1, LockToken, 1, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedIncarnationIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var act = () => _repository.TryUpdateFencedAsync(
            PluginId.From(_pluginId), profile, 1, LockToken, 2, 1);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task MismatchedRegistrationRevisionIsRejectedWithoutMutation()
    {
        var profile = await MutatedProfileAsync();

        var act = () => _repository.TryUpdateFencedAsync(
            PluginId.From(_pluginId), profile, 1, LockToken, 1, 2);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        await AssertUnchangedAsync();
    }

    [Fact]
    public async Task ExistingNonFencedCallerRetainsItsBehavior()
    {
        var profile = await MutatedProfileAsync();

        var updated = await _repository.TryUpdateAsync(profile, 1);

        updated.Should().BeTrue();
        (await _repository.GetAsync()).Revision.Should().Be(2);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
    }

    private async Task<PluginActivationProfile> MutatedProfileAsync()
    {
        var profile = await _repository.GetAsync();
        profile.SetActivation(
            PluginActivationScope.Gateway,
            PluginId.From(_pluginId),
            PluginActivation.Enabled);
        return profile;
    }

    private async Task AssertUnchangedAsync()
    {
        var loaded = await _repository.GetAsync();
        loaded.Revision.Should().Be(1);
        loaded.Find(PluginActivationScope.Gateway, PluginId.From(_pluginId)).Should().BeNull();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
    }
}
