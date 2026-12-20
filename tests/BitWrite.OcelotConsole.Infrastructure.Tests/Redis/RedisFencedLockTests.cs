using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Redis;

public sealed class RedisFencedLockTests
{
    [Fact]
    public async Task FencedLockRejectsStaleOwnerAndIncrementsToken()
    {
        using var redis = await ConnectAsync();
        var fenced = Create(redis, $"test-{Guid.NewGuid():N}");
        var resource = $"fenced-test-{Guid.NewGuid():N}";
        var lockKey = RedisKeyHelper.DistributedLock(resource);
        var fenceKey = $"{lockKey}:fence";

        try
        {
            var first = await fenced.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
            first.Success.Should().BeTrue();
            var firstToken = first.Token!;

            await fenced.ReleaseAsync(resource, firstToken);
            var second = await fenced.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
            second.Success.Should().BeTrue();
            var secondToken = second.Token!;
            secondToken.Should().NotBe(firstToken);

            (await fenced.RenewFencedAsync(resource, firstToken, TimeSpan.FromSeconds(30)))
                .Should().BeFalse();
            (await fenced.RenewFencedAsync(resource, secondToken, TimeSpan.FromSeconds(30)))
                .Should().BeTrue();

            await fenced.ReleaseAsync(resource, firstToken);
            (await redis.GetDatabase().StringGetAsync(lockKey)).ToString()
                .Should().Be(secondToken);

            await fenced.ReleaseAsync(resource, secondToken);
            (await redis.GetDatabase().KeyExistsAsync(lockKey)).Should().BeFalse();
            long.Parse(secondToken.Split(':')[1])
                .Should().BeGreaterThan(long.Parse(firstToken.Split(':')[1]));
        }
        finally
        {
            await redis.GetDatabase().KeyDeleteAsync([lockKey, fenceKey]);
        }
    }

    [Fact]
    public async Task ExpiredOwnerCannotRenewOrReleaseTheNewOwner()
    {
        using var redis = await ConnectAsync();
        var fenced = Create(redis, $"test-{Guid.NewGuid():N}");
        var resource = $"fenced-expiry-{Guid.NewGuid():N}";
        var lockKey = RedisKeyHelper.DistributedLock(resource);
        var fenceKey = $"{lockKey}:fence";

        try
        {
            var oldOwner = await fenced.AcquireFencedAsync(resource, TimeSpan.FromMilliseconds(150));
            oldOwner.Success.Should().BeTrue();
            await WaitForExpiryAsync(redis.GetDatabase(), lockKey);

            var newOwner = await fenced.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
            newOwner.Success.Should().BeTrue();

            (await fenced.RenewFencedAsync(resource, oldOwner.Token!, TimeSpan.FromSeconds(30)))
                .Should().BeFalse();
            await fenced.ReleaseAsync(resource, oldOwner.Token!);
            (await redis.GetDatabase().StringGetAsync(lockKey)).ToString()
                .Should().Be(newOwner.Token);
            (await fenced.RenewFencedAsync(resource, newOwner.Token!, TimeSpan.FromSeconds(30)))
                .Should().BeTrue();
        }
        finally
        {
            await redis.GetDatabase().KeyDeleteAsync([lockKey, fenceKey]);
        }
    }

    [Fact]
    public async Task ContentionTimesOutWhileHeldAndSucceedsAfterRelease()
    {
        using var redis = await ConnectAsync();
        var fenced = Create(redis, $"test-{Guid.NewGuid():N}");
        var resource = $"fenced-contention-{Guid.NewGuid():N}";
        var lockKey = RedisKeyHelper.DistributedLock(resource);
        var fenceKey = $"{lockKey}:fence";

        try
        {
            var first = await fenced.AcquireFencedAsync(resource, TimeSpan.FromSeconds(30));
            first.Success.Should().BeTrue();

            var contended = await fenced.AcquireFencedAsync(
                resource,
                TimeSpan.FromSeconds(30),
                TimeSpan.FromMilliseconds(250));
            contended.Success.Should().BeFalse();

            await fenced.ReleaseAsync(resource, first.Token!);
            var acquired = await fenced.AcquireFencedAsync(
                resource,
                TimeSpan.FromSeconds(30),
                TimeSpan.FromSeconds(2));
            acquired.Success.Should().BeTrue();
        }
        finally
        {
            await redis.GetDatabase().KeyDeleteAsync([lockKey, fenceKey]);
        }
    }

    [Fact]
    public async Task InvalidExpiryIsRejectedBeforeRedisCommands()
    {
        var multiplexer = new Moq.Mock<IConnectionMultiplexer>();
        var fenced = (IFencedDistributedLock)new RedisDistributedLock(
            multiplexer.Object,
            NullLogger<RedisDistributedLock>.Instance,
            Configuration("epoch"));

        var acquire = () => fenced.AcquireFencedAsync("resource", TimeSpan.Zero);
        var renew = () => fenced.RenewFencedAsync(
            "resource",
            "token",
            TimeSpan.FromTicks(TimeSpan.TicksPerMillisecond / 2));

        await acquire.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await renew.Should().ThrowAsync<ArgumentOutOfRangeException>();
    }

    [Fact]
    public async Task EpochContainingTheTokenSeparatorIsRejected()
    {
        var multiplexer = new Moq.Mock<IConnectionMultiplexer>();
        var fenced = (IFencedDistributedLock)new RedisDistributedLock(
            multiplexer.Object,
            NullLogger<RedisDistributedLock>.Instance,
            Configuration("bad:epoch"));

        var act = () => fenced.AcquireFencedAsync("resource", TimeSpan.FromSeconds(1));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*Fencing:Epoch*");
    }

    private static IFencedDistributedLock Create(
        IConnectionMultiplexer redis,
        string epoch) =>
        (IFencedDistributedLock)new RedisDistributedLock(
            redis,
            NullLogger<RedisDistributedLock>.Instance,
            Configuration(epoch));

    private static IConfiguration Configuration(string epoch) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fencing:Epoch"] = epoch,
            })
            .Build();

    private static async Task<IConnectionMultiplexer> ConnectAsync()
    {
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        var redis = await ConnectionMultiplexer.ConnectAsync(options);

        for (var attempt = 0; attempt < 100 && !redis.IsConnected; attempt++)
            await Task.Delay(50);

        if (!redis.IsConnected)
        {
            redis.Dispose();
            throw new InvalidOperationException("Redis is not reachable at localhost:6379.");
        }

        return redis;
    }

    private static async Task WaitForExpiryAsync(IDatabase database, RedisKey key)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            if (!await database.KeyExistsAsync(key))
                return;

            await Task.Delay(20);
        }

        throw new InvalidOperationException("The test lock did not expire.");
    }
}
