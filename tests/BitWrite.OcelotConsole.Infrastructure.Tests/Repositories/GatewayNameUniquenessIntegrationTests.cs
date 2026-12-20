using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using StackExchange.Redis;
using Xunit;
using GatewayAggregate = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Repositories;

public sealed class GatewayNameUniquenessIntegrationTests : IAsyncLifetime
{
    private readonly IConnectionMultiplexer _redis;
    private readonly IDatabase _database;
    private readonly EnvironmentName _environment =
        EnvironmentName.From($"pe0601names{Guid.NewGuid():N}");
    private readonly EnvironmentName _otherEnvironment =
        EnvironmentName.From($"pe0601other{Guid.NewGuid():N}");
    private readonly List<GatewayAggregate> _gateways = [];

    public GatewayNameUniquenessIntegrationTests()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        _redis = ConnectionMultiplexer.Connect(options);
        for (var attempt = 0; attempt < 200 && !_redis.IsConnected; attempt++)
            Thread.Sleep(50);

        if (!_redis.IsConnected)
            throw new InvalidOperationException("Redis is not reachable at localhost:6379.");

        _database = _redis.GetDatabase();
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var environment in new[] { _environment, _otherEnvironment })
        {
            await _database.KeyDeleteAsync(RedisKeyHelper.IndexGateways(environment));
            await _database.KeyDeleteAsync(RedisKeyHelper.GatewayName(environment, "shared-name"));
        }

        foreach (var gateway in _gateways)
            await _database.KeyDeleteAsync(RedisKeyHelper.Gateway(gateway.Id));

        _redis.Dispose();
    }

    [Fact]
    public async Task NodeNameIsUniqueWithinEnvironmentButMayRepeatInAnotherEnvironment()
    {
        var repository = Repository(_environment);
        var first = GatewayAggregate.Register(
            "shared-name", null, _environment);
        _gateways.Add(first);
        await repository.AddAsync(first);

        var duplicate = GatewayAggregate.Register(
            "shared-name", null, _environment);
        _gateways.Add(duplicate);

        var act = () => repository.AddAsync(duplicate);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*shared-name*already registered*");

        var other = GatewayAggregate.Register(
            "shared-name", null, _otherEnvironment);
        _gateways.Add(other);
        var otherRepository = Repository(_otherEnvironment);

        await otherRepository.AddAsync(other);

        (await otherRepository.GetByNameAsync("shared-name"))
            .Should()
            .NotBeNull();
        (await repository.GetByNameAsync("shared-name"))!
            .Id.Should().Be(first.Id);
    }

    [Fact]
    public async Task AStaleAggregateCannotUndoDecommissioning()
    {
        var repository = Repository(_environment);
        var gateway = GatewayAggregate.Register("shared-name", null, _environment);
        _gateways.Add(gateway);
        await repository.AddAsync(gateway);

        var stale = await repository.GetAsync(gateway.Id);
        var current = await repository.GetAsync(gateway.Id);
        current!.Decommission();
        await repository.UpdateAsync(current);

        var act = () => repository.UpdateAsync(stale!);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*decommissioned*");
        (await repository.GetAsync(gateway.Id))!.IsDecommissioned.Should().BeTrue();
    }

    [Fact]
    public async Task AnUpdateCannotRepairAMissingEnvironmentAssociation()
    {
        var repository = Repository(_environment);
        var gateway = GatewayAggregate.Register("shared-name", null, _environment);
        _gateways.Add(gateway);
        await repository.AddAsync(gateway);
        await _database.HashDeleteAsync(RedisKeyHelper.Gateway(gateway.Id), "Environment");

        var act = () => repository.UpdateAsync(gateway);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Environment*");
    }

    private RedisGatewayRepository Repository(EnvironmentName environment) =>
        new(_redis, new FixedEnvironmentContext(environment));
}
