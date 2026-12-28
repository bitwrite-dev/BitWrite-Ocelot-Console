using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public sealed class FencedPluginRegistrationIntegrationTests : IAsyncLifetime
{
    private readonly IConnectionMultiplexer _redis =
        ConnectionMultiplexer.Connect("localhost:6379");
    private readonly EnvironmentName _environment =
        EnvironmentName.From($"pe0602fence{Guid.NewGuid():N}");
    private readonly string _pluginId = $"plugin-{Guid.NewGuid():N}";
    private readonly RedisPluginRepository _repository;
    private readonly RedisDistributedLock _locks;
    private readonly IDatabase _database;

    public FencedPluginRegistrationIntegrationTests()
    {
        _database = _redis.GetDatabase();
        _repository = new RedisPluginRepository(_redis, new FixedEnvironmentContext(_environment));
        _locks = new RedisDistributedLock(
            _redis,
            NullLogger<RedisDistributedLock>.Instance,
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Fencing:Epoch"] = $"epoch-{Guid.NewGuid():N}",
                })
                .Build());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        await _database.KeyDeleteAsync(
        [
            (RedisKey)RedisKeyHelper.Plugin(PluginId.From(_pluginId)),
            (RedisKey)$"ocelot:plugin-incarnation:{_pluginId}",
            (RedisKey)RedisKeyHelper.ConfigurationRevision(_environment),
            (RedisKey)RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}"),
            (RedisKey)$"{RedisKeyHelper.DistributedLock($"plugin-reference:{_pluginId}")}:fence",
        ]);
        await _database.SetRemoveAsync("ocelot:index:plugins", _pluginId);
        _redis.Dispose();
    }

    [Fact]
    public async Task FencedCreatePersistsLifecycleAndRejectsDuplicate()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        var plugin = NewPlugin();

        var lifecycle = await _repository.AddFencedAsync(plugin, lockResult.Token!);

        lifecycle.RegistrationIncarnation.Should().BePositive();
        lifecycle.RegistrationRevision.Should().Be(1);
        (await _repository.GetAsync(plugin.Id))!.RegistrationIncarnation
            .Should().Be(lifecycle.RegistrationIncarnation);
        (await _database.SetContainsAsync("ocelot:index:plugins", _pluginId)).Should().BeTrue();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");

        var incarnationBeforeDuplicate = await _database.StringGetAsync(
            $"ocelot:plugin-incarnation:{_pluginId}");
        var duplicate = () => _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);
        (await duplicate.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_ALREADY_REGISTERED");
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
        (await _database.StringGetAsync($"ocelot:plugin-incarnation:{_pluginId}"))
            .Should().Be(incarnationBeforeDuplicate);

        await _locks.ReleaseAsync(resource, lockResult.Token!);
    }

    [Fact]
    public async Task StaleFencingTokenCannotCreate()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var first = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _locks.ReleaseAsync(resource, first.Token!);
        var second = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));

        var create = () => _repository.AddFencedAsync(NewPlugin(), first.Token!);

        (await create.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        (await _repository.GetAsync(PluginId.From(_pluginId))).Should().BeNull();
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .IsNullOrEmpty.Should().BeTrue();

        await _locks.ReleaseAsync(resource, second.Token!);
    }

    [Fact]
    public async Task ConcurrentCreatesUnderOneTokenHaveOneWinner()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));

        var attempts = await Task.WhenAll(
            AttemptAsync(lockResult.Token!),
            AttemptAsync(lockResult.Token!));

        attempts.Count(success => success).Should().Be(1);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
        await _locks.ReleaseAsync(resource, lockResult.Token!);

        async Task<bool> AttemptAsync(string token)
        {
            try
            {
                await _repository.AddFencedAsync(NewPlugin(), token);
                return true;
            }
            catch (DomainException)
            {
                return false;
            }
        }
    }

    [Fact]
    public async Task FractionalConfigurationRevisionIsRejectedBeforeMutation()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _database.StringSetAsync(RedisKeyHelper.ConfigurationRevision(_environment), "1.5");

        try
        {
            var act = () => _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);

            (await act.Should().ThrowAsync<DomainException>())
                .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
            (await _database.StringGetAsync($"ocelot:plugin-incarnation:{_pluginId}"))
                .IsNullOrEmpty.Should().BeTrue();
            (await _database.KeyExistsAsync(RedisKeyHelper.Plugin(PluginId.From(_pluginId))))
                .Should().BeFalse();
            (await _database.SetContainsAsync("ocelot:index:plugins", _pluginId)).Should().BeFalse();
            (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
                .ToString().Should().Be("1.5");
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lockResult.Token!);
        }
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("9223372036854775807")]
    public async Task InvalidIncarnationCounterIsRejectedBeforeMutation(string value)
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _database.StringSetAsync($"ocelot:plugin-incarnation:{_pluginId}", value);

        try
        {
            var act = () => _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);

            (await act.Should().ThrowAsync<DomainException>())
                .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
            (await _database.StringGetAsync($"ocelot:plugin-incarnation:{_pluginId}"))
                .ToString().Should().Be(value);
            (await _database.KeyExistsAsync(RedisKeyHelper.Plugin(PluginId.From(_pluginId))))
                .Should().BeFalse();
            (await _database.SetContainsAsync("ocelot:index:plugins", _pluginId)).Should().BeFalse();
            (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
                .IsNullOrEmpty.Should().BeTrue();
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lockResult.Token!);
        }
    }

    [Theory]
    [InlineData("0001")]
    [InlineData("000")]
    [InlineData("01")]
    public async Task LeadingZeroIncarnationIsRejectedBeforeMutation(string stored)
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _database.StringSetAsync($"ocelot:plugin-incarnation:{_pluginId}", stored);

        try
        {
            var act = () => _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);

            (await act.Should().ThrowAsync<DomainException>())
                .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
            (await _database.StringGetAsync($"ocelot:plugin-incarnation:{_pluginId}"))
                .ToString().Should().Be(stored);
            (await _database.KeyExistsAsync(RedisKeyHelper.Plugin(PluginId.From(_pluginId))))
                .Should().BeFalse();
            (await _database.SetContainsAsync("ocelot:index:plugins", _pluginId)).Should().BeFalse();
            (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
                .IsNullOrEmpty.Should().BeTrue();
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lockResult.Token!);
        }
    }

    [Theory]
    [InlineData("0001")]
    [InlineData("000")]
    [InlineData("01")]
    public async Task LeadingZeroConfigurationRevisionIsRejectedBeforeMutation(string stored)
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _database.StringSetAsync(RedisKeyHelper.ConfigurationRevision(_environment), stored);

        try
        {
            var act = () => _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);

            (await act.Should().ThrowAsync<DomainException>())
                .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
            (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
                .ToString().Should().Be(stored);
            (await _database.StringGetAsync($"ocelot:plugin-incarnation:{_pluginId}"))
                .IsNullOrEmpty.Should().BeTrue();
            (await _database.SetContainsAsync("ocelot:index:plugins", _pluginId)).Should().BeFalse();
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lockResult.Token!);
        }
    }

    [Fact]
    public async Task ZeroCountersRemainIncrementable()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _database.StringSetAsync($"ocelot:plugin-incarnation:{_pluginId}", "0");
        await _database.StringSetAsync(RedisKeyHelper.ConfigurationRevision(_environment), "0");

        var lifecycle = await _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);

        lifecycle.RegistrationIncarnation.Should().Be(1);
        (await _database.StringGetAsync($"ocelot:plugin-incarnation:{_pluginId}"))
            .ToString().Should().Be("1");
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("1");
        await _locks.ReleaseAsync(resource, lockResult.Token!);
    }

    [Fact]
    public async Task FencedReplaceValidatesTokenRevisionAndIncarnation()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var firstLock = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _repository.AddFencedAsync(NewPlugin(), firstLock.Token!);
        var loaded = (await _repository.GetAsync(PluginId.From(_pluginId)))!;
        loaded.ReplaceMetadata(TestPluginRegistration.Metadata(_pluginId, "2.0.0"));

        (await _repository.TryUpdateFencedAsync(loaded, 0, firstLock.Token!))
            .Should().BeFalse();
        (await _repository.GetAsync(PluginId.From(_pluginId)))!
            .Metadata.Version.Should().Be("1.0.0");

        var wrongIncarnation = Domain.Aggregates.Plugin.Plugin.Reconstitute(
            loaded.Id,
            loaded.Metadata,
            loaded.RegisteredAt,
            loaded.UpdatedAt,
            registrationIncarnation: 99,
            registrationRevision: 1);
        var wrongIncarnationAct = () => _repository.TryUpdateFencedAsync(
            wrongIncarnation, 1, firstLock.Token!);
        (await wrongIncarnationAct.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");

        (await _repository.TryUpdateFencedAsync(loaded, 1, firstLock.Token!)).Should().BeTrue();
        var updated = (await _repository.GetAsync(PluginId.From(_pluginId)))!;
        updated.RegistrationRevision.Should().Be(2);
        updated.Metadata.Version.Should().Be("2.0.0");
        await _locks.ReleaseAsync(resource, firstLock.Token!);

        var secondLock = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        updated.ReplaceMetadata(TestPluginRegistration.Metadata(_pluginId, "3.0.0"));
        var staleAct = () => _repository.TryUpdateFencedAsync(updated, 2, firstLock.Token!);
        (await staleAct.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");
        (await _repository.GetAsync(PluginId.From(_pluginId)))!
            .Metadata.Version.Should().Be("2.0.0");
        await _locks.ReleaseAsync(resource, secondLock.Token!);
    }

    [Fact]
    public async Task ConcurrentFencedReplacementsHaveOneWinner()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);
        var first = (await _repository.GetAsync(PluginId.From(_pluginId)))!;
        var second = (await _repository.GetAsync(PluginId.From(_pluginId)))!;
        first.ReplaceMetadata(TestPluginRegistration.Metadata(_pluginId, "2.0.0"));
        second.ReplaceMetadata(TestPluginRegistration.Metadata(_pluginId, "3.0.0"));

        var results = await Task.WhenAll(
            _repository.TryUpdateFencedAsync(first, 1, lockResult.Token!),
            _repository.TryUpdateFencedAsync(second, 1, lockResult.Token!));

        results.Count(success => success).Should().Be(1);
        (await _repository.GetAsync(PluginId.From(_pluginId)))!
            .RegistrationRevision.Should().Be(2);
        await _locks.ReleaseAsync(resource, lockResult.Token!);
    }

    [Theory]
    [InlineData("01")]
    [InlineData("9223372036854775807")]
    public async Task InvalidConfigurationRevisionRejectsFencedReplaceBeforeMutation(string value)
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        await _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);
        var plugin = (await _repository.GetAsync(PluginId.From(_pluginId)))!;
        plugin.ReplaceMetadata(TestPluginRegistration.Metadata(_pluginId, "2.0.0"));
        await _database.StringSetAsync(RedisKeyHelper.ConfigurationRevision(_environment), value);

        var act = () => _repository.TryUpdateFencedAsync(plugin, 1, lockResult.Token!);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REGISTRATION_COUNTER_INVALID");
        var stored = (await _repository.GetAsync(PluginId.From(_pluginId)))!;
        stored.Metadata.Version.Should().Be("1.0.0");
        stored.RegistrationRevision.Should().Be(1);
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be(value);
        await _locks.ReleaseAsync(resource, lockResult.Token!);
    }

    [Fact]
    public async Task FencedUnregisterValidatesLifecycleAndRetainsIncarnation()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var firstLock = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        var created = await _repository.AddFencedAsync(NewPlugin(), firstLock.Token!);

        (await _repository.TryDeleteFencedAsync(
            PluginId.From(_pluginId), created.RegistrationIncarnation, 2, firstLock.Token!))
            .Should().BeFalse();
        var wrongIncarnation = () => _repository.TryDeleteFencedAsync(
            PluginId.From(_pluginId), created.RegistrationIncarnation + 1, 1, firstLock.Token!);
        (await wrongIncarnation.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");

        await _locks.ReleaseAsync(resource, firstLock.Token!);
        var secondLock = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        var staleToken = () => _repository.TryDeleteFencedAsync(
            PluginId.From(_pluginId), created.RegistrationIncarnation, 1, firstLock.Token!);
        (await staleToken.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_FENCED_OUT");

        (await _repository.TryDeleteFencedAsync(
            PluginId.From(_pluginId), created.RegistrationIncarnation, 1, secondLock.Token!))
            .Should().BeTrue();
        (await _repository.GetAsync(PluginId.From(_pluginId))).Should().BeNull();
        (await _database.SetContainsAsync("ocelot:index:plugins", _pluginId)).Should().BeFalse();
        (await _database.StringGetAsync($"ocelot:plugin-incarnation:{_pluginId}"))
            .ToString().Should().Be(created.RegistrationIncarnation.ToString());
        (await _database.StringGetAsync(RedisKeyHelper.ConfigurationRevision(_environment)))
            .ToString().Should().Be("2");
        await _locks.ReleaseAsync(resource, secondLock.Token!);
    }

    [Fact]
    public async Task RecreationAfterDeletionUsesAHigherIncarnation()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var firstLock = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        var first = await _repository.AddFencedAsync(NewPlugin(), firstLock.Token!);
        (await _repository.TryDeleteAsync(PluginId.From(_pluginId), 1)).Should().BeTrue();
        await _locks.ReleaseAsync(resource, firstLock.Token!);

        var secondLock = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        var second = await _repository.AddFencedAsync(NewPlugin(), secondLock.Token!);

        second.RegistrationIncarnation.Should().BeGreaterThan(first.RegistrationIncarnation);
        await _locks.ReleaseAsync(resource, secondLock.Token!);
    }

    [Fact]
    public async Task LegacyPluginRecordWithoutManifestMetadataIsRejected()
    {
        await _database.HashSetAsync(
            RedisKeyHelper.Plugin(PluginId.From(_pluginId)),
            [
                new HashEntry("Id", _pluginId),
                new HashEntry("Name", "Legacy Plugin"),
                new HashEntry("Version", "1.0.0"),
                new HashEntry("Scope", "Global"),
                new HashEntry("IsEnabled", "true"),
            ]);

        var act = () => _repository.GetAsync(PluginId.From(_pluginId));

        (await act.Should().ThrowAsync<InvalidOperationException>())
            .WithMessage("*obsolete registration shape*Reset development Redis*");
    }

    [Fact]
    public async Task PluginRecordWithoutRegistrationRevisionIsRejected()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        try
        {
            await _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);
            await _database.HashDeleteAsync(
                RedisKeyHelper.Plugin(PluginId.From(_pluginId)),
                "RegistrationRevision");

            var act = () => _repository.GetAsync(PluginId.From(_pluginId));

            (await act.Should().ThrowAsync<InvalidOperationException>())
                .WithMessage("*RegistrationRevision*Reset development Redis*");
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lockResult.Token!);
        }
    }

    [Fact]
    public async Task PluginRecordWithMismatchedStoredIdentityIsRejected()
    {
        var resource = $"plugin-reference:{_pluginId}";
        var lockResult = await _locks.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
        try
        {
            await _repository.AddFencedAsync(NewPlugin(), lockResult.Token!);
            await _database.HashSetAsync(
                RedisKeyHelper.Plugin(PluginId.From(_pluginId)),
                [new HashEntry("Id", "different-plugin")]);

            var act = () => _repository.GetAsync(PluginId.From(_pluginId));

            (await act.Should().ThrowAsync<InvalidOperationException>())
                .WithMessage("*does not match its stored PluginId*");
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lockResult.Token!);
        }
    }

    private Domain.Aggregates.Plugin.Plugin NewPlugin() =>
        Domain.Aggregates.Plugin.Plugin.Register(
            PluginId.From(_pluginId),
            TestPluginRegistration.Metadata(_pluginId));
}
