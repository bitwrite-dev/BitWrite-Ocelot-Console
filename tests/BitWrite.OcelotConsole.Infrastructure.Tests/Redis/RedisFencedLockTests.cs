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
        var options = ConfigurationOptions.Parse("localhost:6379");
        options.AbortOnConnectFail = false;
        using var redis = await ConnectionMultiplexer.ConnectAsync(options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Fencing:Epoch"] = $"test-{Guid.NewGuid():N}",
            })
            .Build();
        var fenced = (IFencedDistributedLock)new RedisDistributedLock(
            redis,
            NullLogger<RedisDistributedLock>.Instance,
            configuration);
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
}
