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

        return DomainPlugin.Reconstitute(
            id,
            metadata,
            ParseTimestamp(GetEntry(entries, "RegisteredAt")),
            ParseTimestamp(GetEntry(entries, "UpdatedAt")));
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
        var key = RedisKeyHelper.Plugin(plugin.Id);
        var entries = new HashEntry[]
        {
            new("Id", plugin.Id.Value),
            new("Metadata", JsonSerializer.Serialize(plugin.Metadata, MetadataJson)),
            new("RegisteredAt", plugin.RegisteredAt.ToString("O")),
            new("UpdatedAt", plugin.UpdatedAt.ToString("O")),
        };

        await SetHashAndBumpRevisionAsync(key, entries);
        await Database.SetAddAsync(PluginsIndexKey, plugin.Id.Value);
    }

    public async Task UpdateAsync(DomainPlugin plugin, CancellationToken cancellationToken = default)
    {
        await AddAsync(plugin, cancellationToken);
    }

    public async Task DeleteAsync(PluginId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Plugin(id);
        await DeleteAndBumpRevisionAsync(key);
        await Database.SetRemoveAsync(PluginsIndexKey, id.Value);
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
    Task UpdateAsync(DomainPlugin plugin, CancellationToken cancellationToken = default);
    Task DeleteAsync(PluginId id, CancellationToken cancellationToken = default);
}
