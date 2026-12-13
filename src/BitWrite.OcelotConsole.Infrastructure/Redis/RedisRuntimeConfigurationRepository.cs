using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Redis;

/// <summary>
/// Redis-based implementation of <see cref="IRuntimeConfigurationRepository"/>.
/// </summary>
public class RedisRuntimeConfigurationRepository : IRuntimeConfigurationRepository
{
    private readonly IDatabase _database;

    public RedisRuntimeConfigurationRepository(IConnectionMultiplexer connectionMultiplexer)
    {
        _database = connectionMultiplexer.GetDatabase();
    }

    public async Task SetCurrentVersionAsync(
        string environment,
        string version,
        CancellationToken cancellationToken = default)
    {
        var env = EnvironmentName.From(environment);
        var key = RedisKeyHelper.RuntimeCurrent(env);
        await _database.StringSetAsync(key, version);
    }

    public async Task<string?> GetCurrentVersionAsync(
        string environment,
        CancellationToken cancellationToken = default)
    {
        var env = EnvironmentName.From(environment);
        var key = RedisKeyHelper.RuntimeCurrent(env);
        var version = await _database.StringGetAsync(key);
        if (version.IsNullOrEmpty)
            return null;

        // The desired-state pointer is authoritative, not a cache. Clearing any
        // pre-existing expiry is part of reading it: a pointer from an older write
        // must not disappear while it is still in use.
        await _database.KeyPersistAsync(key);
        return version.ToString();
    }

    public async Task SetCurrentPublicationAsync(
        string environment,
        PublicationId publicationId,
        CancellationToken cancellationToken = default)
    {
        var env = EnvironmentName.From(environment);
        await _database.StringSetAsync(
            RedisKeyHelper.RuntimeCurrent(env),
            publicationId.Value.ToString());
    }

    public async Task<PublicationId?> GetCurrentPublicationAsync(
        string environment,
        CancellationToken cancellationToken = default)
    {
        var value = await GetCurrentVersionAsync(environment, cancellationToken);
        return Guid.TryParse(value, out var id) ? PublicationId.From(id) : null;
    }
}
