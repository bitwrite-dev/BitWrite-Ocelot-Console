using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

/// <summary>
/// Redis-backed configuration revision. Mutations bump the revision in the same
/// Lua invocation as their record write; this class exposes the read and the
/// compare-and-acknowledge side.
/// </summary>
public class RedisConfigurationRevisionStore :
    RedisRepositoryBase,
    IConfigurationRevisionStore
{
    public RedisConfigurationRevisionStore(
        IConnectionMultiplexer connectionMultiplexer,
        IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<ConfigurationRevision> GetCurrentAsync(CancellationToken cancellationToken = default) =>
        await GetConfigurationRevisionAsync();

    public async Task<ConfigurationRevision> GetLastCapturedAsync(CancellationToken cancellationToken = default) =>
        await GetLastCapturedRevisionAsync();

    public async Task<bool> AcknowledgeAsync(
        ConfigurationRevision captured,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(captured);
        return await AcknowledgeCapturedRevisionAsync(captured);
    }
}
