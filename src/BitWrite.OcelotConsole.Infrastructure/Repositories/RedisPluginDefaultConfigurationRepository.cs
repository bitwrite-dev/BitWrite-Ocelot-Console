using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public sealed class RedisPluginDefaultConfigurationRepository : IPluginDefaultConfigurationRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IDatabase _database;

    private const string DeleteScript = """
        local lockKey = KEYS[1]
        local registrationKey = KEYS[2]
        local valueKey = KEYS[3]
        if redis.call('GET', lockKey) ~= ARGV[1] then return -1 end
        local registrationType = redis.call('TYPE', registrationKey)['ok']
        if registrationType ~= 'hash' then return -2 end
        local valueType = redis.call('TYPE', valueKey)['ok']
        if valueType ~= 'none' and valueType ~= 'string' then return -5 end
        if redis.call('HGET', registrationKey, 'RegistrationIncarnation') ~= ARGV[2] then return -3 end
        local current = redis.call('GET', valueKey)
        if not current then return 0 end
        local ok, decoded = pcall(cjson.decode, current)
        if not ok or decoded['registrationIncarnation'] ~= tonumber(ARGV[2]) then return -4 end
        if decoded['revision'] ~= tonumber(ARGV[3]) then return 0 end
        redis.call('DEL', valueKey)
        return 1
        """;

    private const string SaveScript = """
        local lockKey = KEYS[1]
        local registrationKey = KEYS[2]
        local valueKey = KEYS[3]
        if redis.call('GET', lockKey) ~= ARGV[1] then return -1 end
        local registrationType = redis.call('TYPE', registrationKey)['ok']
        if registrationType ~= 'hash' then return -2 end
        local valueType = redis.call('TYPE', valueKey)['ok']
        if valueType ~= 'none' and valueType ~= 'string' then return -5 end
        if redis.call('HGET', registrationKey, 'RegistrationIncarnation') ~= ARGV[2] then return -3 end
        local current = redis.call('GET', valueKey)
        local revision = 0
        if current then
          local ok, decoded = pcall(cjson.decode, current)
          if not ok or decoded['registrationIncarnation'] ~= tonumber(ARGV[2]) then return -4 end
          revision = tonumber(decoded['revision']) or 0
        end
        if revision ~= tonumber(ARGV[3]) then return 0 end
        local next = {
          schemaVersion = 1,
          registrationIncarnation = tonumber(ARGV[2]),
          revision = revision + 1,
          configuration = ARGV[4]
        }
        redis.call('SET', valueKey, cjson.encode(next))
        return revision + 1
        """;

    public RedisPluginDefaultConfigurationRepository(IConnectionMultiplexer connectionMultiplexer)
    {
        _database = connectionMultiplexer.GetDatabase();
    }

    public async Task<PluginDefaultConfigurationRecord?> GetAsync(
        string pluginId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = await _database.StringGetAsync(RedisKeyHelper.PluginDefaultConfiguration(
            BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId.From(pluginId)));
        if (value.IsNull) return null;
        return JsonSerializer.Deserialize<PluginDefaultConfigurationRecord>(value.ToString(), JsonOptions)
            ?? throw new InvalidOperationException("Stored Plugin default configuration is unreadable.");
    }

    public async Task<bool> TrySaveAsync(
        string pluginId,
        long registrationIncarnation,
        long expectedRevision,
        string lockToken,
        string configuration,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId.From(pluginId);
        var result = (long)await _database.ScriptEvaluateAsync(
            SaveScript,
            [
                RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}"),
                RedisKeyHelper.Plugin(id),
                RedisKeyHelper.PluginDefaultConfiguration(id),
            ],
            [lockToken, registrationIncarnation, expectedRevision, configuration]);
        if (result == -1) throw new DomainException("Plugin registration lock was lost.", "PLUGIN_LOCK_FENCED_OUT");
        if (result == -2 || result == -3) throw new DomainException("Plugin registration changed while saving its default configuration.", "PLUGIN_INCARNATION_CONFLICT");
        if (result == -4) throw new DomainException("Stored Plugin default configuration belongs to another registration.", "PLUGIN_DEFAULT_CONFIGURATION_STALE");
        return result > 0;
    }

    public async Task<bool> TryDeleteFencedAsync(
        string pluginId,
        long registrationIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId.From(pluginId);
        var result = (long)await _database.ScriptEvaluateAsync(
            DeleteScript,
            [
                RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId}"),
                RedisKeyHelper.Plugin(id),
                RedisKeyHelper.PluginDefaultConfiguration(id),
            ],
            [lockToken, registrationIncarnation, expectedRevision]);
        if (result == -1) throw new DomainException("Plugin registration lock was lost.", "PLUGIN_LOCK_FENCED_OUT");
        if (result == -2 || result == -3) throw new DomainException("Plugin registration changed while deleting its default configuration.", "PLUGIN_INCARNATION_CONFLICT");
        if (result == -4) throw new DomainException("Stored Plugin default configuration belongs to another registration.", "PLUGIN_DEFAULT_CONFIGURATION_STALE");
        if (result == -5) throw new DomainException("Plugin default configuration Redis key has an invalid type.", "PLUGIN_DEFAULT_CONFIGURATION_INVALID_STATE");
        return result == 1;
    }
}
