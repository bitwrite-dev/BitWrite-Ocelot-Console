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

    private const string UpdatePluginScript = """
        if redis.call('EXISTS', KEYS[1]) == 0 then return -1 end
        local current = tonumber(redis.call('HGET', KEYS[1], 'RegistrationRevision') or '1')
        if current ~= tonumber(ARGV[1]) then return 0 end
        redis.call('HSET', KEYS[1], unpack(ARGV, 3))
        redis.call('INCR', KEYS[2])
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

        var metadataJson = GetEntry(entries, "Metadata");
        if (string.IsNullOrWhiteSpace(metadataJson))
        {
            throw new InvalidOperationException(
                $"Plugin '{id.Value}' uses the obsolete registration shape. " +
                "Reset development Redis before running the Plugin-first schema.");
        }

        var metadata = JsonSerializer.Deserialize<PluginRegistrationMetadata>(
            metadataJson,
            MetadataJson)
            ?? throw new InvalidOperationException(
                $"Plugin '{id.Value}' has unreadable registration metadata.");

        if (!long.TryParse(GetEntry(entries, "RegistrationIncarnation"), out var incarnation) ||
            incarnation <= 0)
        {
            throw new InvalidOperationException(
                $"Plugin '{id.Value}' has no valid persisted RegistrationIncarnation. " +
                "Reset development Redis before running the lifecycle-aware schema.");
        }

        return DomainPlugin.Reconstitute(
            id,
            metadata,
            ParseTimestamp(GetEntry(entries, "RegisteredAt")),
            ParseTimestamp(GetEntry(entries, "UpdatedAt")),
            incarnation,
            long.TryParse(GetEntry(entries, "RegistrationRevision"), out var revision)
                ? revision
                : 1);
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

    public Task<PluginRegistrationLifecycleToken> AddFencedAsync(
        DomainPlugin plugin,
        string lockToken,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentException.ThrowIfNullOrWhiteSpace(lockToken);

        throw new NotSupportedException(
            "Fenced registration creation is implemented by the next PE-06.02 Phase 2A commit.");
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

    private static DateTimeOffset ParseTimestamp(string value) =>
        DateTimeOffset.TryParse(value, out var parsed) ? parsed : DateTimeOffset.UnixEpoch;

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
    Task DeleteAsync(PluginId id, CancellationToken cancellationToken = default);
    Task<bool> TryDeleteAsync(PluginId id, long expectedRevision, CancellationToken cancellationToken = default);
}
