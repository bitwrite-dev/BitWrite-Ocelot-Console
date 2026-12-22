using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Aggregates.Service;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

public class RedisServiceRepository : RedisRepositoryBase, IServiceRepository
{
    public RedisServiceRepository(IConnectionMultiplexer connectionMultiplexer, IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<Service?> GetAsync(ServiceId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Service(id, Environment);
        var entries = await GetHashAsync(key);

        if (entries.Length == 0)
            return null;

        var endpointsJson = GetEntry(entries, "Endpoints");
        var endpoints = !string.IsNullOrEmpty(endpointsJson)
            ? DeserializeEndpoints(endpointsJson)
            : new List<ServiceEndpoint>();

        // Reconstitute, not Create: Create mints a new ServiceId, so reading a
        // service twice returned two different ids and any route referencing it
        // could no longer be resolved.
        return Service.Reconstitute(
            id,
            GetEntry(entries, "Name"),
            GetEntry(entries, "Description"),
            DateTimeOffset.Parse(GetEntry(entries, "CreatedAt")),
            DateTimeOffset.Parse(GetEntry(entries, "UpdatedAt")),
            // Stored before the flag existed reads as captured — see the route
            // repository's note on the same field.
            bool.TryParse(GetEntry(entries, "IsDraft"), out var isDraft) && isDraft,
            endpoints,
            DeserializePluginBindings(GetEntry(entries, "PluginBindings")));
    }

    public async Task<List<Service>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var serviceIds = await SetMembersAsync(RedisKeyHelper.IndexServices(Environment));
        var services = new List<Service>();

        foreach (var id in serviceIds)
        {
            try
            {
                var serviceId = ServiceId.From(id.ToString());
                var service = await GetAsync(serviceId, cancellationToken);
                if (service != null)
                    services.Add(service);
            }
            catch
            {
                // Skip invalid IDs
            }
        }

        return services;
    }

    public async Task AddAsync(Service service, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Service(service.Id, Environment);
        await SetHashAndBumpRevisionAsync(key, BuildEntries(service));
        await SetAddAsync(RedisKeyHelper.IndexServices(Environment), service.Id.Value.ToString());
    }

    public Task UpdateFencedAsync(
        Service service,
        FencedPluginWrite fence,
        CancellationToken cancellationToken = default) =>
        SetHashAndBumpRevisionFencedAsync(
            RedisKeyHelper.Service(service.Id, Environment),
            BuildEntries(service),
            fence,
            cancellationToken);

    public async Task<long> GetConfigurationRevisionAsync(CancellationToken cancellationToken = default)
    {
        var revision = await base.GetConfigurationRevisionAsync();
        return revision.Value;
    }

    private static HashEntry[] BuildEntries(Service service) =>
    [
        new("Id", service.Id.Value.ToString()),
        new("Name", service.Name),
        new("Description", service.Description ?? ""),
        new("CreatedAt", service.CreatedAt.ToString("O")),
        new("UpdatedAt", service.UpdatedAt.ToString("O")),
        new("IsDraft", service.IsDraft.ToString()),
        // Endpoints were never persisted, so they could not survive a reload.
        new("Endpoints", RedisSerializer.Serialize(SerializeEndpoints(service.Endpoints))),
        new("PluginBindings", RedisSerializer.Serialize(service.PluginBindings
            .Select(binding => new PluginBindingRecord(
                binding.PluginId.Value,
                binding.Required,
                binding.Configuration,
                binding.Activation.ToString()))
            .ToList()))
    ];

    public async Task MarkCapturedAsync(ServiceId id, CancellationToken cancellationToken = default)
    {
        await SetHashAsync(
            RedisKeyHelper.Service(id, Environment),
            [new("IsDraft", "False")]);
    }

    public async Task UpdateAsync(Service service, CancellationToken cancellationToken = default)
    {
        await AddAsync(service, cancellationToken);
    }

    public async Task DeleteAsync(ServiceId id, CancellationToken cancellationToken = default)
    {
        var key = RedisKeyHelper.Service(id, Environment);
        await DeleteAndBumpRevisionAsync(key);
        await SetRemoveAsync(RedisKeyHelper.IndexServices(Environment), id.Value.ToString());
    }

    /// <summary>
    /// Persisted shape of <see cref="ServiceEndpoint"/>.
    ///
    /// The domain type has `internal` setters, which System.Text.Json will not
    /// write to — deserializing it directly produced objects with empty host and
    /// port 0. The domain deliberately carries no serialization attributes, so the
    /// mapping lives here instead.
    /// </summary>
    private sealed record EndpointRecord(string Host, int Port, int Weight, bool IsActive);

    private static List<ServiceEndpoint> DeserializeEndpoints(string json)
    {
        var records = RedisSerializer.Deserialize<List<EndpointRecord>>(json) ?? new List<EndpointRecord>();

        // Built via Service.Create/AddHost so the domain invariants still apply.
        var carrier = Service.Create("__endpoints__");
        foreach (var record in records)
        {
            if (string.IsNullOrWhiteSpace(record.Host)) continue;
            carrier.AddHost(record.Host, record.Port, weight: record.Weight <= 0 ? 1 : record.Weight);
        }

        return carrier.Endpoints.ToList();
    }

    private static List<EndpointRecord> SerializeEndpoints(IReadOnlyList<ServiceEndpoint> endpoints) =>
        endpoints
            .Select(e => new EndpointRecord(e.Host, e.Port, e.Weight, e.IsActive))
            .ToList();

    private sealed record PluginBindingRecord(
        string PluginId,
        bool Required,
        string? Configuration,
        string? Activation);

    private static List<PluginBinding> DeserializePluginBindings(string json)
    {
        var records = RedisSerializer.Deserialize<List<PluginBindingRecord>>(json)
            ?? new List<PluginBindingRecord>();

        var bindings = new List<PluginBinding>();
        foreach (var record in records)
        {
            if (string.IsNullOrWhiteSpace(record.PluginId))
            {
                continue;
            }

            bindings.Add(new PluginBinding(
                PluginId.From(record.PluginId),
                record.Required,
                record.Configuration,
                Enum.TryParse<PluginActivation>(record.Activation, out var activation)
                    ? activation
                    : PluginActivation.Inherit));
        }

        return bindings;
    }
}
