using System.Text.Json;
using System.Text.Json.Serialization;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.GlobalConfiguration;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

/// <summary>
/// Global configuration is a singleton, so it lives under one fixed key.
///
/// Stored as a **JSON string**, matching how snapshots are persisted (#430) and
/// the shape already present under `ocelot:global` in Redis. It used to be
/// written as a Redis hash while the existing key held a string, so every read
/// failed with WRONGTYPE — which also made `POST /api/v1/snapshots` return 500,
/// because snapshot creation composes its content from this configuration.
///
/// The nested configuration objects use public setters, so System.Text.Json
/// handles them directly; no mapping is needed for them.
/// </summary>
public class RedisGlobalConfigurationRepository : RedisRepositoryBase, IGlobalConfigurationRepository
{
    /// <summary>
    /// Identifier used when the stored value is not a Guid. The configuration is a
    /// singleton held under one key, so a constant keeps its id stable across
    /// reads. The next write persists it, after which the stored value parses.
    /// </summary>
    private static readonly Guid SingletonId = new("00000000-0000-0000-0000-000000000001");

    public RedisGlobalConfigurationRepository(IConnectionMultiplexer connectionMultiplexer, IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<GlobalConfiguration> GetAsync(CancellationToken cancellationToken = default)
    {
        var json = await StringGetAsync(RedisKeyHelper.GlobalConfig(Environment));

        if (string.IsNullOrWhiteSpace(json))
        {
            // No configuration stored yet: fall back to the domain defaults.
            return GlobalConfiguration.Create();
        }

        var document = RedisSerializer.Deserialize<GlobalConfigurationDocument>(json);
        if (document == null)
        {
            return GlobalConfiguration.Create();
        }

        return GlobalConfiguration.Reconstitute(
            // The id was historically the literal string "default", which is not a
            // Guid. This is a singleton under a single fixed key, so the fallback
            // is a constant rather than a fresh Guid: a random one would change on
            // every read, since a read never writes.
            Guid.TryParse(document.Id, out var id) ? id : SingletonId,
            document.BaseUrl,
            document.RequestIdKey,
            document.DownstreamScheme,
            document.Timeout,
            document.RateLimit?.ToDomain(),
            document.QoS,
            document.HttpHandler,
            document.ServiceDiscovery,
            // A stored document without the field deserialises it as false, which
            // reads as captured — see the route repository's note on the same field.
            document.UpdatedAt,
            document.IsDraft);
    }

    public async Task AddAsync(GlobalConfiguration globalConfiguration, CancellationToken cancellationToken = default)
    {
        var document = new GlobalConfigurationDocument
        {
            Id = globalConfiguration.Id.ToString(),
            BaseUrl = globalConfiguration.BaseUrl,
            RequestIdKey = globalConfiguration.RequestIdKey,
            DownstreamScheme = globalConfiguration.DownstreamScheme,
            Timeout = globalConfiguration.Timeout,
            RateLimit = RateLimitDocument.FromDomain(globalConfiguration.RateLimit),
            QoS = globalConfiguration.QoS,
            HttpHandler = globalConfiguration.HttpHandler,
            ServiceDiscovery = globalConfiguration.ServiceDiscovery,
            IsDraft = globalConfiguration.IsDraft,
            UpdatedAt = globalConfiguration.UpdatedAt,
        };

        await StringSetAndBumpRevisionAsync(
            RedisKeyHelper.GlobalConfig(Environment),
            RedisSerializer.Serialize(document));
    }

    public async Task UpdateAsync(GlobalConfiguration globalConfiguration, CancellationToken cancellationToken = default)
    {
        await AddAsync(globalConfiguration, cancellationToken);
    }

    public async Task MarkCapturedAsync(CancellationToken cancellationToken = default)
    {
        var current = await GetAsync(cancellationToken);
        var document = new GlobalConfigurationDocument
        {
            Id = current.Id.ToString(),
            BaseUrl = current.BaseUrl,
            RequestIdKey = current.RequestIdKey,
            DownstreamScheme = current.DownstreamScheme,
            Timeout = current.Timeout,
            RateLimit = RateLimitDocument.FromDomain(current.RateLimit),
            QoS = current.QoS,
            HttpHandler = current.HttpHandler,
            ServiceDiscovery = current.ServiceDiscovery,
            IsDraft = false,
            UpdatedAt = current.UpdatedAt,
        };

        // A capture acknowledgement is not a configuration change: no revision bump.
        await StringSetAsync(RedisKeyHelper.GlobalConfig(Environment), RedisSerializer.Serialize(document));
    }

    /// <summary>
    /// Persisted shape. Mirrors the aggregate but drops <c>DomainEvents</c>,
    /// which are already-recorded facts and would otherwise be replayed on every
    /// read.
    /// </summary>
    private sealed class GlobalConfigurationDocument
    {
        public string? Id { get; set; }
        public string? BaseUrl { get; set; }
        public string? RequestIdKey { get; set; }
        public string? DownstreamScheme { get; set; }
        public int? Timeout { get; set; }
        public RateLimitDocument? RateLimit { get; set; }
        public QoSConfig? QoS { get; set; }
        public HttpHandlerConfig? HttpHandler { get; set; }
        public ServiceDiscoveryConfig? ServiceDiscovery { get; set; }
        public bool IsDraft { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
    }

    /// <summary>
    /// Persisted shape for the native Ocelot GlobalConfiguration RateLimitOptions.
    /// The previous custom EnableRateLimiting flag was not a global Ocelot option
    /// and is intentionally ignored when reading older Redis documents.
    /// </summary>
    private sealed class RateLimitDocument
    {
        public bool DisableRateLimitHeaders { get; set; }
        public string? QuotaExceededMessage { get; set; }

        // Older Redis documents may contain this value as either a JSON number
        // or a string. New writes always use the numeric Ocelot contract.
        [JsonConverter(typeof(StringOrNumberIntConverter))]
        public int? HttpStatusCode { get; set; }

        public string? ClientIdHeader { get; set; }

        public static RateLimitDocument? FromDomain(RateLimitConfig? config) =>
            config is null
                ? null
                : new RateLimitDocument
                {
                    DisableRateLimitHeaders = config.DisableRateLimitHeaders,
                    QuotaExceededMessage = config.QuotaExceededMessage,
                    HttpStatusCode = config.HttpStatusCode,
                    ClientIdHeader = config.ClientIdHeader,
                };

        public RateLimitConfig ToDomain() => new()
        {
            DisableRateLimitHeaders = DisableRateLimitHeaders,
            QuotaExceededMessage = QuotaExceededMessage,
            HttpStatusCode = HttpStatusCode,
            ClientIdHeader = ClientIdHeader,
        };
    }

    /// <summary>
    /// Accepts the historical numeric-string representation and normalizes it
    /// to the numeric value required by Ocelot's JSON configuration.
    /// </summary>
    private sealed class StringOrNumberIntConverter : JsonConverter<int?>
    {
        public override int? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType switch
            {
                JsonTokenType.Number => reader.GetInt32(),
                JsonTokenType.String when int.TryParse(reader.GetString(), out var value) => value,
                JsonTokenType.Null => null,
                _ => throw new JsonException($"Unexpected token {reader.TokenType} for an HTTP status code"),
            };

        public override void Write(Utf8JsonWriter writer, int? value, JsonSerializerOptions options)
        {
            if (value.HasValue) writer.WriteNumberValue(value.Value);
            else writer.WriteNullValue();
        }
    }
}
