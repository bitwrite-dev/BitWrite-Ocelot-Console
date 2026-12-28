using System.Text.Json;
using System.Text.Json.Serialization;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public class RedisPluginRepository : RedisRepositoryBase, IPluginRepository
{
    private const string PluginsIndexKey = "ocelot:index:plugins";

    private const string CreatePluginScript = """
        if redis.call('EXISTS', KEYS[1]) == 1 then return 0 end
        redis.call('HSET', KEYS[1], unpack(ARGV, 2))
        redis.call('SADD', KEYS[2], ARGV[1])
        redis.call('INCR', KEYS[3])
        return 1
        """;

    private const string CreateFencedPluginScript = """
        local function keyType(key)
          local result = redis.call('TYPE', key)
          return result['ok']
        end

        local function validCounter(value)
          if not value then return true end
          if string.match(value, '^%d+$') == nil then return false end
          if string.len(value) > 1 and string.sub(value, 1, 1) == '0' then return false end
          local normalized = string.gsub(value, '^0+', '')
          if normalized == '' then normalized = '0' end
          if string.len(normalized) > 19 then return false end
          if string.len(normalized) == 19 and normalized >= '9223372036854775807' then
            return false
          end
          return true
        end

        local lockType = keyType(KEYS[1])
        if lockType ~= 'none' and lockType ~= 'string' then return 'INVALID_KEY_TYPE' end
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 'FENCED_OUT' end
        if keyType(KEYS[2]) ~= 'none' and keyType(KEYS[2]) ~= 'string' then return 'INVALID_KEY_TYPE' end
        if keyType(KEYS[3]) ~= 'none' and keyType(KEYS[3]) ~= 'hash' then return 'INVALID_KEY_TYPE' end
        if keyType(KEYS[4]) ~= 'none' and keyType(KEYS[4]) ~= 'set' then return 'INVALID_KEY_TYPE' end
        if keyType(KEYS[5]) ~= 'none' and keyType(KEYS[5]) ~= 'string' then return 'INVALID_KEY_TYPE' end
        if redis.call('EXISTS', KEYS[3]) == 1 then return 'ALREADY_REGISTERED' end
        if not validCounter(redis.call('GET', KEYS[2])) then return 'INVALID_COUNTER' end
        if not validCounter(redis.call('GET', KEYS[5])) then return 'INVALID_COUNTER' end

        local incarnation = redis.call('INCR', KEYS[2])
        redis.call('HSET', KEYS[3], unpack(ARGV, 3))
        redis.call('HSET', KEYS[3],
          'RegistrationIncarnation', incarnation,
          'RegistrationRevision', 1)
        redis.call('SADD', KEYS[4], ARGV[2])
        redis.call('INCR', KEYS[5])
        return 'OK|' .. incarnation .. '|1'
        """;

    private const string UpdatePluginScript = """
        if redis.call('EXISTS', KEYS[1]) == 0 then return -1 end
        local current = tonumber(redis.call('HGET', KEYS[1], 'RegistrationRevision') or '1')
        if current ~= tonumber(ARGV[1]) then return 0 end
        redis.call('HSET', KEYS[1], unpack(ARGV, 3))
        redis.call('INCR', KEYS[2])
        return 1
        """;

    private const string UpdateFencedPluginScript = """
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

        local lockType = keyType(KEYS[1])
        if lockType ~= 'none' and lockType ~= 'string' then return 'INVALID_KEY_TYPE' end
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 'FENCED_OUT' end
        if keyType(KEYS[2]) ~= 'hash' then return 'INVALID_KEY_TYPE' end
        if keyType(KEYS[3]) ~= 'none' and keyType(KEYS[3]) ~= 'string' then return 'INVALID_KEY_TYPE' end
        local incarnation = redis.call('HGET', KEYS[2], 'RegistrationIncarnation')
        local revision = redis.call('HGET', KEYS[2], 'RegistrationRevision')
        if not incarnation or incarnation ~= ARGV[2] then return 'INCARNATION_CONFLICT' end
        if not revision or revision ~= ARGV[3] then return 'REVISION_CONFLICT' end
        if not validCounter(redis.call('GET', KEYS[3])) then return 'INVALID_COUNTER' end
        redis.call('HSET', KEYS[2], unpack(ARGV, 4))
        redis.call('INCR', KEYS[3])
        return 1
        """;

    private const string ValidateFencedLifecycleScript = """
        local function keyType(key)
          local result = redis.call('TYPE', key)
          return result['ok']
        end
        local lockType = keyType(KEYS[1])
        if lockType ~= 'none' and lockType ~= 'string' then return 'INVALID_KEY_TYPE' end
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 'FENCED_OUT' end
        if keyType(KEYS[2]) ~= 'hash' then return 'INVALID_KEY_TYPE' end
        local incarnation = redis.call('HGET', KEYS[2], 'RegistrationIncarnation')
        local revision = redis.call('HGET', KEYS[2], 'RegistrationRevision')
        if not incarnation or incarnation ~= ARGV[2] then return 'INCARNATION_CONFLICT' end
        if not revision or revision ~= ARGV[3] then return 'REVISION_CONFLICT' end
        return 1
        """;

    private const string DeleteFencedPluginScript = """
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
        local lockType = keyType(KEYS[1])
        if lockType ~= 'none' and lockType ~= 'string' then return 'INVALID_KEY_TYPE' end
        if redis.call('GET', KEYS[1]) ~= ARGV[1] then return 'FENCED_OUT' end
        if keyType(KEYS[2]) ~= 'hash' then return 'INVALID_KEY_TYPE' end
        if keyType(KEYS[3]) ~= 'none' and keyType(KEYS[3]) ~= 'set' then return 'INVALID_KEY_TYPE' end
        if keyType(KEYS[4]) ~= 'none' and keyType(KEYS[4]) ~= 'string' then return 'INVALID_KEY_TYPE' end
        local incarnation = redis.call('HGET', KEYS[2], 'RegistrationIncarnation')
        local revision = redis.call('HGET', KEYS[2], 'RegistrationRevision')
        if not incarnation or incarnation ~= ARGV[2] then return 'INCARNATION_CONFLICT' end
        if not revision or revision ~= ARGV[3] then return 'REVISION_CONFLICT' end
        if not validCounter(redis.call('GET', KEYS[4])) then return 'INVALID_COUNTER' end
        redis.call('DEL', KEYS[2])
        redis.call('DEL', KEYS[5])
        redis.call('SREM', KEYS[3], ARGV[4])
        redis.call('INCR', KEYS[4])
        return 1
        """;

    private const string DeletePluginScript = """
        if redis.call('EXISTS', KEYS[1]) == 0 then return -1 end
        local current = tonumber(redis.call('HGET', KEYS[1], 'RegistrationRevision') or '1')
        if current ~= tonumber(ARGV[1]) then return 0 end
        redis.call('DEL', KEYS[1])
        redis.call('SREM', KEYS[2], ARGV[2])
        redis.call('INCR', KEYS[3])
        return 1
        """;

    private static readonly JsonSerializerOptions MetadataJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public RedisPluginRepository(IConnectionMultiplexer connectionMultiplexer, IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<DomainPlugin?> GetAsync(PluginId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Plugin(id);
        var entries = await GetHashAsync(key);

        if (entries.Length == 0)
            return null;

        var storedId = GetEntry(entries, "Id");
        if (!string.Equals(storedId, id.Value, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Plugin record key '{id.Value}' does not match its stored PluginId. " +
                "Reset or remove the invalid development record; no legacy record conversion is performed.");
        }

        var metadataJson = GetEntry(entries, "Metadata");
        if (string.IsNullOrWhiteSpace(metadataJson))
        {
            throw new InvalidOperationException(
                $"Plugin '{id.Value}' uses the obsolete registration shape. " +
                "Reset development Redis before running the Plugin-first schema.");
        }

        PluginRegistrationMetadata metadata;
        try
        {
            metadata = JsonSerializer.Deserialize<PluginRegistrationMetadata>(
                metadataJson,
                MetadataJson)
                ?? throw new InvalidOperationException(
                    $"Plugin '{id.Value}' has unreadable registration metadata.");
        }
        catch (JsonException exception)
        {
            throw new InvalidOperationException(
                $"Plugin '{id.Value}' has malformed registration metadata. " +
                "Reset or remove the invalid development record; no legacy conversion is performed.",
                exception);
        }

        if (!long.TryParse(GetEntry(entries, "RegistrationIncarnation"), out var incarnation) ||
            incarnation <= 0)
        {
            throw new InvalidOperationException(
                $"Plugin '{id.Value}' has no valid persisted RegistrationIncarnation. " +
                "Reset development Redis before running the lifecycle-aware schema.");
        }

        if (!long.TryParse(GetEntry(entries, "RegistrationRevision"), out var revision) ||
            revision <= 0)
        {
            throw new InvalidOperationException(
                $"Plugin '{id.Value}' has no valid persisted RegistrationRevision. " +
                "Reset development Redis before running the lifecycle-aware schema.");
        }

        return DomainPlugin.Reconstitute(
            id,
            metadata,
            ParseRequiredTimestamp(GetEntry(entries, "RegisteredAt"), id, "RegisteredAt"),
            ParseRequiredTimestamp(GetEntry(entries, "UpdatedAt"), id, "UpdatedAt"),
            incarnation,
            revision);
    }

    public async Task<List<DomainPlugin>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var pluginIds = await Database.SetMembersAsync(PluginsIndexKey);
        var plugins = new List<DomainPlugin>();

        foreach (var id in pluginIds)
        {
            var plugin = await GetAsync(PluginId.From(id.ToString()), cancellationToken);
            if (plugin is not null)
                plugins.Add(plugin);
        }

        return plugins;
    }

    public async Task AddAsync(DomainPlugin plugin, CancellationToken cancellationToken = default)
    {
        var result = await Database.ScriptEvaluateAsync(
            CreatePluginScript,
            [RedisKeyHelper.Plugin(plugin.Id), PluginsIndexKey, ConfigurationRevisionKey],
            Arguments(plugin).ToArray());

        if ((long)result != 1)
        {
            throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Plugin '{plugin.Id.Value}' is already registered.",
                "PLUGIN_ALREADY_REGISTERED");
        }
    }

    public async Task<PluginRegistrationLifecycleToken> AddFencedAsync(
        DomainPlugin plugin,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentException.ThrowIfNullOrWhiteSpace(lockToken);

        var result = await Database.ScriptEvaluateAsync(
            CreateFencedPluginScript,
            [
                RedisKeyHelper.DistributedLock($"plugin-reference:{plugin.Id.Value}"),
                $"ocelot:plugin-incarnation:{plugin.Id.Value}",
                RedisKeyHelper.Plugin(plugin.Id),
                PluginsIndexKey,
                ConfigurationRevisionKey,
            ],
            FencedArguments(plugin, lockToken).ToArray());

        var response = result.ToString();
        if (response.StartsWith("OK|", StringComparison.Ordinal))
        {
            var parts = response.Split('|');
            return new PluginRegistrationLifecycleToken(
                long.Parse(parts[1]),
                long.Parse(parts[2]));
        }

        throw response switch
        {
            "FENCED_OUT" => new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Plugin fencing token is no longer current.",
                "PLUGIN_FENCED_OUT"),
            "ALREADY_REGISTERED" => new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Plugin '{plugin.Id.Value}' is already registered.",
                "PLUGIN_ALREADY_REGISTERED"),
            "INVALID_COUNTER" => new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "A registration lifecycle counter is not a valid incrementable Redis integer.",
                "PLUGIN_REGISTRATION_COUNTER_INVALID"),
            _ => new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Fenced registration creation failed: {response}.",
                "PLUGIN_REGISTRATION_PERSISTENCE_FAILED"),
        };
    }

    public async Task UpdateAsync(DomainPlugin plugin, CancellationToken cancellationToken = default)
    {
        var current = await GetAsync(plugin.Id, cancellationToken)
            ?? throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Plugin '{plugin.Id.Value}' is not registered.",
                "PLUGIN_NOT_REGISTERED");

        if (plugin.RegistrationRevision == current.RegistrationRevision)
            return;

        if (plugin.RegistrationRevision < current.RegistrationRevision ||
            !await TryUpdateAsync(plugin, current.RegistrationRevision, cancellationToken))
        {
            throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Plugin '{plugin.Id.Value}' was updated by another operation.",
                "PLUGIN_REVISION_CONFLICT");
        }
    }

    public async Task<bool> TryUpdateAsync(
        DomainPlugin plugin,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        var arguments = new List<RedisValue> { expectedRevision };
        arguments.AddRange(Arguments(plugin));

        var result = await Database.ScriptEvaluateAsync(
            UpdatePluginScript,
            [RedisKeyHelper.Plugin(plugin.Id), ConfigurationRevisionKey],
            arguments.ToArray());

        return (long)result switch
        {
            1 => true,
            0 => false,
            _ => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Plugin '{plugin.Id.Value}' is not registered.",
                "PLUGIN_NOT_REGISTERED"),
        };
    }

    public async Task<bool> TryUpdateFencedAsync(
        DomainPlugin plugin,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        var incarnation = plugin.RegistrationIncarnation
            ?? throw new InvalidOperationException("Registration incarnation is required.");
        var arguments = new List<RedisValue> { lockToken, incarnation, expectedRevision };
        arguments.AddRange(Arguments(plugin).Skip(1));
        var result = await Database.ScriptEvaluateAsync(
            UpdateFencedPluginScript,
            [RedisKeyHelper.DistributedLock($"plugin-reference:{plugin.Id.Value}"), RedisKeyHelper.Plugin(plugin.Id), ConfigurationRevisionKey],
            arguments.ToArray());
        return result.ToString() switch
        {
            "1" => true,
            "FENCED_OUT" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Plugin fencing token is no longer current.", "PLUGIN_FENCED_OUT"),
            "INCARNATION_CONFLICT" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Plugin registration incarnation is no longer current.", "PLUGIN_INCARNATION_CONFLICT"),
            "REVISION_CONFLICT" => false,
            "INVALID_COUNTER" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Environment configuration revision is not a valid incrementable Redis integer.",
                "PLUGIN_REGISTRATION_COUNTER_INVALID"),
            _ => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "Fenced registration replacement failed.", "PLUGIN_REGISTRATION_PERSISTENCE_FAILED"),
        };
    }

    public async Task<bool> ValidateFencedLifecycleAsync(
        PluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        var result = await Database.ScriptEvaluateAsync(
            ValidateFencedLifecycleScript,
            [RedisKeyHelper.DistributedLock($"plugin-reference:{id.Value}"), RedisKeyHelper.Plugin(id)],
            [lockToken, expectedIncarnation, expectedRevision]);
        return result.ToString() switch
        {
            "1" => true,
            "FENCED_OUT" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Plugin fencing token is no longer current.", "PLUGIN_FENCED_OUT"),
            "INCARNATION_CONFLICT" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Plugin registration incarnation is no longer current.", "PLUGIN_INCARNATION_CONFLICT"),
            "REVISION_CONFLICT" => false,
            _ => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "Fenced lifecycle validation failed.", "PLUGIN_REGISTRATION_PERSISTENCE_FAILED"),
        };
    }

    public async Task DeleteAsync(PluginId id, CancellationToken cancellationToken = default)
    {
        var plugin = await GetAsync(id, cancellationToken);
        if (plugin is null)
            return;

        if (!await TryDeleteAsync(id, plugin.RegistrationRevision, cancellationToken))
        {
            throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Plugin '{id.Value}' was updated by another operation.",
                "PLUGIN_REVISION_CONFLICT");
        }
    }

    public async Task<bool> TryDeleteAsync(
        PluginId id,
        long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        var result = await Database.ScriptEvaluateAsync(
            DeletePluginScript,
            [RedisKeyHelper.Plugin(id), PluginsIndexKey, ConfigurationRevisionKey],
            [expectedRevision, id.Value]);

        return (long)result switch
        {
            1 => true,
            0 => false,
            _ => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                $"Plugin '{id.Value}' is not registered.",
                "PLUGIN_NOT_REGISTERED"),
        };
    }

    public async Task<bool> TryDeleteFencedAsync(
        PluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        var result = await Database.ScriptEvaluateAsync(
            DeleteFencedPluginScript,
            [
                RedisKeyHelper.DistributedLock($"plugin-reference:{id.Value}"),
                RedisKeyHelper.Plugin(id),
                PluginsIndexKey,
                ConfigurationRevisionKey,
                RedisKeyHelper.PluginDefaultConfiguration(id),
            ],
            [lockToken, expectedIncarnation, expectedRevision, id.Value]);

        return result.ToString() switch
        {
            "1" => true,
            "FENCED_OUT" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Plugin fencing token is no longer current.", "PLUGIN_FENCED_OUT"),
            "INCARNATION_CONFLICT" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Plugin registration incarnation is no longer current.", "PLUGIN_INCARNATION_CONFLICT"),
            "REVISION_CONFLICT" => false,
            "INVALID_COUNTER" => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "The Environment configuration revision is not a valid incrementable Redis integer.",
                "PLUGIN_REGISTRATION_COUNTER_INVALID"),
            _ => throw new BitWrite.OcelotConsole.Domain.Exceptions.DomainException(
                "Fenced registration deletion failed.", "PLUGIN_REGISTRATION_PERSISTENCE_FAILED"),
        };
    }

    private static List<RedisValue> FencedArguments(
        DomainPlugin plugin,
        string lockToken) =>
    [
        lockToken,
        plugin.Id.Value,
        "Id", plugin.Id.Value,
        "Metadata", JsonSerializer.Serialize(plugin.Metadata, MetadataJson),
        "RegisteredAt", plugin.RegisteredAt.ToString("O"),
        "UpdatedAt", plugin.UpdatedAt.ToString("O"),
    ];

    private static List<RedisValue> Arguments(DomainPlugin plugin)
    {
        if (plugin.RegistrationIncarnation is not { } incarnation)
        {
            throw new InvalidOperationException(
                "A registration incarnation must be assigned before persistence.");
        }

        return
        [
            plugin.Id.Value,
            "Id", plugin.Id.Value,
            "Metadata", JsonSerializer.Serialize(plugin.Metadata, MetadataJson),
            "RegisteredAt", plugin.RegisteredAt.ToString("O"),
            "UpdatedAt", plugin.UpdatedAt.ToString("O"),
            "RegistrationIncarnation", incarnation.ToString(),
            "RegistrationRevision", plugin.RegistrationRevision.ToString(),
        ];
    }

    private static DateTimeOffset ParseRequiredTimestamp(string value, PluginId id, string field)
    {
        if (DateTimeOffset.TryParse(value, out var parsed))
            return parsed;

        throw new InvalidOperationException(
            $"Plugin '{id.Value}' has no valid persisted {field}. " +
            "Reset or remove the invalid development record; no legacy record repair is performed.");
    }

    private static DateTimeOffset? ParseNullableTimestamp(string? value)
    {
        if (string.IsNullOrEmpty(value)) return null;
        return DateTimeOffset.TryParse(value, out var parsed) ? parsed : null;
    }
}

public interface IPluginRepository
{
    Task<DomainPlugin?> GetAsync(PluginId id, CancellationToken cancellationToken = default);
    Task<List<DomainPlugin>> GetAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(DomainPlugin plugin, CancellationToken cancellationToken = default);
    Task<PluginRegistrationLifecycleToken> AddFencedAsync(
        DomainPlugin plugin,
        string lockToken,
        CancellationToken cancellationToken = default);
    Task UpdateAsync(DomainPlugin plugin, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateAsync(DomainPlugin plugin, long expectedRevision, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateFencedAsync(
        DomainPlugin plugin,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Read-only validation that a no-op replacement still owns the current
    /// lifecycle and fencing identity.
    /// </summary>
    Task<bool> ValidateFencedLifecycleAsync(
        PluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default);
    Task DeleteAsync(PluginId id, CancellationToken cancellationToken = default);
    Task<bool> TryDeleteAsync(PluginId id, long expectedRevision, CancellationToken cancellationToken = default);
    Task<bool> TryDeleteFencedAsync(
        PluginId id,
        long expectedIncarnation,
        long expectedRevision,
        string lockToken,
        CancellationToken cancellationToken = default);
}
