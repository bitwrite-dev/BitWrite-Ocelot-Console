using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Exceptions;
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

    private const string FencedHashAndBumpScript = """
        local function keyType(key)
          local result = redis.call('TYPE', key)
          return result['ok']
        end
        local function validCounter(value)
          if not value then return true end
          if string.match(value, '^%d+$') == nil then return false end
          if string.len(value) > 1 and string.sub(value, 1, 1) == '0' then return false end
          if string.len(value) > 19 then return false end
          if string.len(value) == 19 and value >= '9223372036854775807' then return false end
          return true
        end
        if keyType(KEYS[1]) ~= 'none' and keyType(KEYS[1]) ~= 'hash' then return -7 end
        if keyType(KEYS[2]) ~= 'none' and keyType(KEYS[2]) ~= 'string' then return -7 end
        local rawRevision = redis.call('GET', KEYS[2])
        if not validCounter(rawRevision) then return -6 end
        local currentRevision = 0
        if rawRevision then currentRevision = tonumber(rawRevision) end
        if currentRevision ~= tonumber(ARGV[2]) then return -8 end
        local count = tonumber(ARGV[1])
        for i = 1, count do
          local lockKey = KEYS[2 + i * 2 - 1]
          local registrationKey = KEYS[2 + i * 2]
          local token = ARGV[3 + (i - 1) * 3]
          local incarnation = ARGV[4 + (i - 1) * 3]
          local registrationRevision = ARGV[5 + (i - 1) * 3]
          if keyType(lockKey) ~= 'none' and keyType(lockKey) ~= 'string' then return -7 end
          if keyType(registrationKey) ~= 'hash' then return -7 end
          if redis.call('GET', lockKey) ~= token then return -3 end
          local currentIncarnation = redis.call('HGET', registrationKey, 'RegistrationIncarnation')
          local currentRevision = redis.call('HGET', registrationKey, 'RegistrationRevision')
          if not currentIncarnation or currentIncarnation ~= incarnation then return -4 end
          if not currentRevision or currentRevision ~= registrationRevision then return -5 end
        end
        local base = 3 + count * 3
        local entryCount = tonumber(ARGV[base])
        for i = 0, entryCount - 1 do
          redis.call('HSET', KEYS[1], ARGV[base + 1 + i * 2], ARGV[base + 2 + i * 2])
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
    /// Writes a hash record and bumps the configuration revision atomically,
    /// after validating every Plugin fence in the same Redis script.
    /// </summary>
    protected async Task SetHashAndBumpRevisionFencedAsync(
        string key,
        HashEntry[] entries,
        FencedPluginWrite fence,
        CancellationToken cancellationToken)
    {
        if (entries.Length == 0) return;

        if (fence.PluginIds.Count != fence.LockTokens.Count ||
            fence.PluginIds.Count != fence.Incarnations.Count ||
            fence.PluginIds.Count != fence.RegistrationRevisions.Count)
        {
            throw new DomainException(
                "Plugin binding fencing data is inconsistent.",
                "PLUGIN_INVALID_PRECONDITION");
        }

        var keys = new List<RedisKey> { key, ConfigurationRevisionKey };
        foreach (var pluginId in fence.PluginIds)
        {
            keys.Add(RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId.Value}"));
            keys.Add(RedisKeyHelper.Plugin(pluginId));
        }

        var arguments = new List<RedisValue>
        {
            fence.PluginIds.Count,
            fence.ExpectedConfigurationRevision,
        };
        for (var index = 0; index < fence.PluginIds.Count; index++)
        {
            arguments.Add(fence.LockTokens[index]);
            arguments.Add(fence.Incarnations[index]);
            arguments.Add(fence.RegistrationRevisions[index]);
        }

        arguments.Add(entries.Length);
        foreach (var entry in entries)
        {
            arguments.Add(entry.Name);
            arguments.Add(entry.Value);
        }

        var result = await Database.ScriptEvaluateAsync(
            FencedHashAndBumpScript,
            keys.ToArray(),
            arguments.ToArray());

        switch ((long)result)
        {
            case 1:
                return;
            case -3:
                throw new DomainException(
                    "The Plugin fencing token is no longer current.",
                    "PLUGIN_FENCED_OUT");
            case -4:
                throw new DomainException(
                    "The Plugin registration incarnation is no longer current.",
                    "PLUGIN_INCARNATION_CONFLICT");
            case -5:
                throw new DomainException(
                    "The Plugin registration revision is no longer current.",
                    "PLUGIN_REVISION_CONFLICT");
            case -6:
                throw new DomainException(
                    "The Environment configuration revision is not a valid incrementable Redis integer.",
                    "PLUGIN_REGISTRATION_COUNTER_INVALID");
            case -7:
                throw new DomainException(
                    "Plugin binding storage contains an invalid key type.",
                    "PLUGIN_SETTINGS_INVALID_STATE");
            case -8:
                throw new DomainException(
                    "The Environment configuration revision is no longer current.",
                    "PLUGIN_REVISION_CONFLICT");
            default:
                throw new DomainException(
                    "Plugin bindings could not be persisted.",
                    "PLUGIN_SETTINGS_INVALID_STATE");
        }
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
