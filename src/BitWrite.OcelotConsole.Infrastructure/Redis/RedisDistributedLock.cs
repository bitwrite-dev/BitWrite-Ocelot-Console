using System.Diagnostics;
using BitWrite.OcelotConsole.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Redis;

public class RedisDistributedLock : IDistributedLock, IFencedDistributedLock
{
    private const string AcquireFencedScript = """
        local counter = redis.call('INCR', KEYS[2])
        local token = ARGV[1] .. ':' .. counter .. ':' .. ARGV[2]
        if redis.call('SET', KEYS[1], token, 'PX', ARGV[3], 'NX') then
          return token
        end
        return false
        """;

    private const string RenewFencedScript = """
        if redis.call('GET', KEYS[1]) == ARGV[1] then
          return redis.call('PEXPIRE', KEYS[1], ARGV[2])
        end
        return 0
        """;

    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly ILogger<RedisDistributedLock> _logger;
    private readonly string? _fencingEpoch;

    public RedisDistributedLock(
        IConnectionMultiplexer connectionMultiplexer,
        ILogger<RedisDistributedLock> logger,
        IConfiguration? configuration = null)
    {
        _connectionMultiplexer = connectionMultiplexer;
        _logger = logger;
        _fencingEpoch = configuration?["Fencing:Epoch"];
    }

    public async Task<FencedLockResult> AcquireFencedAsync(
        string resource,
        TimeSpan expiry,
        TimeSpan? waitTimeout = null,
        CancellationToken cancellationToken = default)
    {
        var epoch = ValidatedEpoch();
        var expiryMs = ToMilliseconds(expiry);
        var db = _connectionMultiplexer.GetDatabase();
        var lockKey = RedisKeyHelper.DistributedLock(resource);
        var fenceKey = $"{lockKey}:fence";
        var owner = Guid.NewGuid().ToString();
        var timeout = waitTimeout ?? TimeSpan.FromSeconds(30);
        var elapsed = Stopwatch.StartNew();

        do
        {
            var result = await db.ScriptEvaluateAsync(
                AcquireFencedScript,
                [lockKey, fenceKey],
                [epoch, owner, expiryMs]);
            if (!result.IsNull)
                return new FencedLockResult(true, result.ToString(), null);

            await Task.Delay(100, cancellationToken);
        }
        while (elapsed.Elapsed < timeout);

        return new FencedLockResult(false, null, "Lock acquisition timeout");
    }

    public async Task<bool> RenewFencedAsync(
        string resource,
        string token,
        TimeSpan expiry,
        CancellationToken cancellationToken = default)
    {
        var expiryMs = ToMilliseconds(expiry);
        var db = _connectionMultiplexer.GetDatabase();
        var result = await db.ScriptEvaluateAsync(
            RenewFencedScript,
            [RedisKeyHelper.DistributedLock(resource)],
            [token, expiryMs]);
        return (long)result == 1;
    }

    private string ValidatedEpoch()
    {
        var epoch = _fencingEpoch?.Trim();
        if (string.IsNullOrWhiteSpace(epoch) || epoch.Contains(':'))
        {
            throw new InvalidOperationException(
                "Fencing:Epoch is required and must not be empty or contain ':'.");
        }

        return epoch;
    }

    private static long ToMilliseconds(TimeSpan expiry)
    {
        if (expiry <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(expiry), "Lock expiry must be positive.");

        var milliseconds = (long)expiry.TotalMilliseconds;
        if (milliseconds < 1)
            throw new ArgumentOutOfRangeException(
                nameof(expiry),
                "Lock expiry must be at least one millisecond.");

        return milliseconds;
    }


    public async Task<LockResult> AcquireAsync(
        string resource,
        TimeSpan expiry,
        TimeSpan? waitTimeout = null,
        TimeSpan? retryInterval = null,
        CancellationToken cancellationToken = default)
    {
        var db = _connectionMultiplexer.GetDatabase();
        var lockKey = RedisKeyHelper.DistributedLock(resource);
        var lockId = Guid.NewGuid().ToString();
        var timeout = waitTimeout ?? TimeSpan.FromSeconds(30);
        var interval = retryInterval ?? TimeSpan.FromMilliseconds(100);
        var endTime = DateTime.UtcNow.Add(timeout);

        while (DateTime.UtcNow < endTime)
        {
            var acquired = await db.StringSetAsync(lockKey, lockId, expiry, When.NotExists);

            if (acquired)
            {
                _logger.LogDebug("Acquired lock for resource: {Resource}", resource);
                return new LockResult(true, lockId, null);
            }

            _logger.LogDebug("Waiting for lock on resource: {Resource}", resource);
            await Task.Delay(interval, cancellationToken);
        }

        _logger.LogWarning("Failed to acquire lock for resource: {Resource}", resource);
        return new LockResult(false, null, "Lock acquisition timeout");
    }

    public async Task ReleaseAsync(string resource, string lockId, CancellationToken cancellationToken = default)
    {
        var db = _connectionMultiplexer.GetDatabase();
        var lockKey = RedisKeyHelper.DistributedLock(resource);

        var script = @"
            if redis.call('get', KEYS[1]) == ARGV[1] then
                return redis.call('del', KEYS[1])
            else
                return 0
            end";

        var result = await db.ScriptEvaluateAsync(script, new RedisKey[] { lockKey }, new RedisValue[] { lockId });

        if ((int)result == 1)
        {
            _logger.LogDebug("Released lock for resource: {Resource}", resource);
        }
        else
        {
            _logger.LogWarning("Failed to release lock for resource: {Resource} (lock not owned or expired)", resource);
        }
    }
}
