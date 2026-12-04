using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public class RedisPluginRepository : RedisRepositoryBase, IPluginRepository
{
    private const string PluginsIndexKey = "ocelot:index:plugins";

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

        var scopeStr = GetEntry(entries, "Scope");
        var scope = !string.IsNullOrEmpty(scopeStr)
            ? PluginScope.From(scopeStr)
            : PluginScope.Global;

        var isEnabled = bool.TryParse(GetEntry(entries, "IsEnabled"), out var enabled) && enabled;
        var configuration = GetEntry(entries, "Configuration");
        var capabilitiesJson = GetEntry(entries, "Capabilities");
        var capabilities = string.IsNullOrWhiteSpace(capabilitiesJson)
            ? Array.Empty<PluginCapability>()
            : DeserializeCapabilities(capabilitiesJson).ToArray();

        return DomainPlugin.Reconstitute(
            id,
            GetEntry(entries, "Name"),
            GetEntry(entries, "Version"),
            GetEntry(entries, "Description"),
            scope,
            isEnabled,
            ParseTimestamp(GetEntry(entries, "InstalledAt")),
            ParseNullableTimestamp(GetEntry(entries, "LastUpdated")),
            ParseNullableTimestamp(GetEntry(entries, "LastEnabled")),
            ParseNullableTimestamp(GetEntry(entries, "LastDisabled")),
            configuration,
            capabilities);
    }

    private static List<PluginCapability> DeserializeCapabilities(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new List<PluginCapability>();

        try
        {
            var records = RedisSerializer.Deserialize<List<CapabilityRecord>>(json) ?? new List<CapabilityRecord>();
            var capabilities = new List<PluginCapability>();
            foreach (var record in records)
            {
                if (string.IsNullOrWhiteSpace(record.Key)) continue;
                try
                {
                    capabilities.Add(new PluginCapability
                    {
                        Key = record.Key.Trim(),
                        Name = record.Name?.Trim() ?? record.Key,
                        Description = record.Description?.Trim(),
                        Scope = CapabilityScope.Route
                    });
                }
                catch
                {
                    // Skip a capability the domain no longer accepts so the
                    // plugin stays readable instead of failing the whole list.
                }
            }
            return capabilities;
        }
        catch
        {
            return new List<PluginCapability>();
        }
    }

    private sealed record CapabilityRecord(string? Key, string? Name, string? Description);

    private static double ToUnixTimestamp(DateTimeOffset dateTime)
    {
        return dateTime.ToUnixTimeSeconds();
    }

    public async Task<List<DomainPlugin>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var pluginIds = await Database.SortedSetRangeByScoreAsync(
            PluginsIndexKey,
            double.NegativeInfinity,
            double.PositiveInfinity,
            Exclude.None,
            Order.Descending);

        var plugins = new List<DomainPlugin>();

        foreach (var id in pluginIds)
        {
            try
            {
                var pluginId = PluginId.From(id.ToString());
                var plugin = await GetAsync(pluginId, cancellationToken);
                if (plugin != null)
                    plugins.Add(plugin);
            }
            catch
            {
                // Skip invalid IDs
            }
        }

        return plugins;
    }

    public async Task AddAsync(DomainPlugin plugin, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Plugin(plugin.Id);
        var entries = new HashEntry[]
        {
            new("Id", plugin.Id.Value),
            new("Name", plugin.Name),
            new("Version", plugin.Version),
            new("Description", plugin.Description ?? ""),
            new("Configuration", plugin.Configuration ?? ""),
            new("Capabilities", RedisSerializer.Serialize(plugin.Capabilities
                .Select(c => new CapabilityRecord(c.Key, c.Name, c.Description)).ToList())),
            new("Scope", plugin.Scope.ToString()),
            new("IsEnabled", plugin.IsEnabled.ToString()),
            new("InstalledAt", plugin.InstalledAt.ToString("O")),
            new("LastUpdated", plugin.LastUpdated?.ToString("O") ?? ""),
            new("LastEnabled", plugin.LastEnabled?.ToString("O") ?? ""),
            new("LastDisabled", plugin.LastDisabled?.ToString("O") ?? "")
        };

        await SetHashAsync(key, entries);
        await Database.SortedSetAddAsync(PluginsIndexKey, plugin.Id.Value, ToUnixTimestamp(plugin.InstalledAt));
    }

    public async Task UpdateAsync(DomainPlugin plugin, CancellationToken cancellationToken = default)
    {
        await AddAsync(plugin, cancellationToken);
    }
    public async Task DeleteAsync(PluginId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Plugin(id);
        await DeleteAsync(key);
        await Database.SortedSetRemoveAsync(PluginsIndexKey, id.Value);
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
