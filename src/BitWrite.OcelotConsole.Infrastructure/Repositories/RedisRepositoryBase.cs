using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public abstract class RedisRepositoryBase
{
    protected readonly IDatabase Database;
    protected readonly IConnectionMultiplexer ConnectionMultiplexer;

    /// <summary>
    /// The environment every key built by this repository belongs to.
    /// </summary>
    /// <remarks>
    /// Resolved once, from the request, rather than passed to each method. A
    /// repository method that built a key without knowing the environment would
    /// be one signature away from addressing another environment's routes by
    /// mistake, and that mistake reads as an empty result rather than an error.
    /// </remarks>
    protected EnvironmentName Environment => _environmentContext.Current;

    private readonly IEnvironmentContext _environmentContext;

    protected RedisRepositoryBase(
        IConnectionMultiplexer connectionMultiplexer,
        IEnvironmentContext environmentContext)
    {
        ConnectionMultiplexer = connectionMultiplexer;
        Database = connectionMultiplexer.GetDatabase();
        _environmentContext = environmentContext;
    }

    // --- Configuration revision -------------------------------------------
    //
    // Every Snapshot-affecting mutation bumps one environment-scoped revision
    // in the same Lua invocation as the record write. Redis runs a script
    // atomically, so a stored change without its revision (or a revision without
    // its change) cannot be observed.

    private const string HashAndBumpScript = """
        if #ARGV > 0 then
          redis.call('HSET', KEYS[1], unpack(ARGV))
        end
        redis.call('INCR', KEYS[2])
        return 1
        """;

    private const string DeleteAndBumpScript = """
        local existed = redis.call('DEL', KEYS[1])
        if existed == 1 then
          redis.call('INCR', KEYS[2])
        end
        return existed
        """;

    private const string StringSetAndBumpScript = """
        redis.call('SET', KEYS[1], ARGV[1])
        redis.call('INCR', KEYS[2])
        return 1
        """;

    private const string AcknowledgeScript = """
        local current = redis.call('GET', KEYS[1])
        if not current then current = '0' end
        if current == ARGV[1] then
          redis.call('SET', KEYS[2], ARGV[1])
          return 1
        end
        return 0
        """;

    /// <summary>The key of the shared committed configuration revision.</summary>
    protected string ConfigurationRevisionKey => RedisKeyHelper.ConfigurationRevision(Environment);

    /// <summary>The key of the revision the last Snapshot captured.</summary>
    protected string LastCapturedRevisionKey => RedisKeyHelper.LastCapturedRevision(Environment);

    /// <summary>Reads the committed configuration revision.</summary>
    protected async Task<ConfigurationRevision> GetConfigurationRevisionAsync()
    {
        var value = await Database.StringGetAsync(ConfigurationRevisionKey);
        return value.IsNull
            ? ConfigurationRevision.Initial
            : ConfigurationRevision.From((long)value);
    }

    /// <summary>Reads the revision the last Snapshot captured.</summary>
    protected async Task<ConfigurationRevision> GetLastCapturedRevisionAsync()
    {
        var value = await Database.StringGetAsync(LastCapturedRevisionKey);
        return value.IsNull
            ? ConfigurationRevision.Initial
            : ConfigurationRevision.From((long)value);
    }

    /// <summary>
    /// Writes a hash record and bumps the configuration revision atomically.
    /// </summary>
    protected async Task SetHashAndBumpRevisionAsync(string key, HashEntry[] entries)
    {
        if (entries.Length == 0) return;

        var arguments = entries
            .SelectMany(entry => new[] { entry.Name, entry.Value })
            .ToArray();

        await Database.ScriptEvaluateAsync(
            HashAndBumpScript,
            [key, ConfigurationRevisionKey],
            arguments);
    }

    /// <summary>
    /// Deletes a record and bumps the configuration revision atomically when a
    /// record existed.
    /// </summary>
    protected async Task DeleteAndBumpRevisionAsync(string key)
    {
        await Database.ScriptEvaluateAsync(
            DeleteAndBumpScript,
            [key, ConfigurationRevisionKey]);
    }

    /// <summary>
    /// Writes a string record and bumps the configuration revision atomically.
    /// </summary>
    protected async Task StringSetAndBumpRevisionAsync(string key, string value)
    {
        await Database.ScriptEvaluateAsync(
            StringSetAndBumpScript,
            [key, ConfigurationRevisionKey],
            [value]);
    }

    /// <summary>
    /// Records that <paramref name="captured"/> was published, but only if it is
    /// still the committed revision.
    /// </summary>
    /// <remarks>
    /// A concurrent edit after the capture advances the revision, so the stale
    /// capture cannot acknowledge it and the newer change stays pending.
    /// </remarks>
    /// <returns><see langword="true"/> when the captured revision was acknowledged.</returns>
    protected async Task<bool> AcknowledgeCapturedRevisionAsync(ConfigurationRevision captured)
    {
        var result = await Database.ScriptEvaluateAsync(
            AcknowledgeScript,
            [ConfigurationRevisionKey, LastCapturedRevisionKey],
            [captured.Value]);

        return (long)result == 1;
    }

    protected async Task<bool> SetHashAsync(string key, HashEntry[] entries, TimeSpan? expiry = null)
    {
        if (entries.Length == 0) return true;

        await Database.HashSetAsync(key, entries);

        if (expiry.HasValue)
        {
            await Database.KeyExpireAsync(key, expiry);
        }

        return true;
    }

    protected async Task<HashEntry[]> GetHashAsync(string key)
    {
        return await Database.HashGetAllAsync(key);
    }

    protected async Task<bool> HashExistsAsync(string key)
    {
        return await Database.KeyExistsAsync(key);
    }

    protected async Task DeleteAsync(string key)
    {
        await Database.KeyDeleteAsync(key);
    }

    protected async Task<long> SetAddAsync(string setKey, params RedisValue[] values)
    {
        return await Database.SetAddAsync(setKey, values);
    }

    protected async Task<long> SetRemoveAsync(string setKey, params RedisValue[] values)
    {
        return await Database.SetRemoveAsync(setKey, values);
    }

    protected async Task<RedisValue[]> SetMembersAsync(string setKey)
    {
        return await Database.SetMembersAsync(setKey);
    }

    protected async Task<bool> SetContainsAsync(string setKey, RedisValue value)
    {
        return await Database.SetContainsAsync(setKey, value);
    }

    protected async Task<bool> SortedSetAddAsync(string key, RedisValue value, double score)
    {
        return await Database.SortedSetAddAsync(key, value, score);
    }

    protected async Task<bool> SortedSetRemoveAsync(string key, RedisValue value)
    {
        return await Database.SortedSetRemoveAsync(key, value);
    }

    protected async Task<RedisValue[]> SortedSetRangeByScoreAsync(
        string key,
        double start = double.NegativeInfinity,
        double stop = double.PositiveInfinity,
        long skip = 0,
        long take = 100)
    {
        return await Database.SortedSetRangeByScoreAsync(key, start, stop, Exclude.None, Order.Ascending, skip, take);
    }

    protected async Task<string?> StringGetAsync(string key)
    {
        return await Database.StringGetAsync(key);
    }

    protected async Task<bool> StringSetAsync(string key, string value, TimeSpan? expiry = null)
    {
        return await Database.StringSetAsync(key, value, expiry);
    }

    /// <summary>
    /// Writes only when the key is absent, in one round trip.
    /// </summary>
    /// <remarks>
    /// Check-then-write would leave a window in which two first-run attempts both
    /// see an empty key and both apply their choice. Redis decides the winner
    /// atomically, and the loser is told so.
    /// </remarks>
    protected async Task<bool> StringSetIfNotExistsAsync(string key, string value)
    {
        return await Database.StringSetAsync(key, value, null, false, When.NotExists);
    }

    protected static string GetEntry(HashEntry[] entries, string name)
    {
        var entry = entries.FirstOrDefault(e => e.Name == name);
        return entry.Value.IsNullOrEmpty ? "" : entry.Value.ToString();
    }
}
