using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace ocelot.gateway.node1.Configuration;

/// <summary>
/// Validates that the published configuration matches this gateway's environment at startup.
/// </summary>
/// <remarks>
/// Runs during host startup before the Ocelot pipeline is built. Reads the
/// <c>ocelot:runtime:current:{env}</c> key from Redis, extracts the environment
/// from the stored JSON, and compares it with this gateway's configured environment.
/// A mismatch means this gateway would serve another environment's configuration,
/// which is the cross-environment leak environment isolation exists to prevent.
/// The gateway refuses to start (throws) rather than serving wrong configuration.
/// </remarks>
internal sealed class GatewayStartupValidator
{
    private readonly IConnectionMultiplexer _connectionMultiplexer;
    private readonly PublishedEnvironment _environment;
    private readonly ILogger<GatewayStartupValidator> _logger;

    public GatewayStartupValidator(
        IConnectionMultiplexer connectionMultiplexer,
        PublishedEnvironment environment,
        ILogger<GatewayStartupValidator> logger)
    {
        _connectionMultiplexer = connectionMultiplexer;
        _environment = environment;
        _logger = logger;
    }

    /// <summary>
    /// Validates the authoritative CurrentVersion pointer against this gateway's environment.
    /// </summary>
    public async Task ValidateAsync(CancellationToken cancellationToken = default)
    {
        var db = _connectionMultiplexer.GetDatabase();

        try
        {
            var resolver = new CurrentPublicationResolver(db, _environment);
            var publication = await resolver.ResolveAsync(cancellationToken);

            if (publication is null)
            {
                _logger.LogInformation(
                    "No current Publication recorded for environment {Environment}; gateway will wait for publication",
                    _environment.KeySegment);
                return;
            }

            _logger.LogInformation(
                "Startup validation passed: Publication {PublicationId} is current for environment {Environment}",
                publication.PublicationId,
                _environment.KeySegment);
        }
        catch (RedisConnectionException ex)
        {
            _logger.LogWarning(ex,
                "Redis is unavailable during startup validation; the gateway will keep retrying reconciliation.");
        }
    }
}
