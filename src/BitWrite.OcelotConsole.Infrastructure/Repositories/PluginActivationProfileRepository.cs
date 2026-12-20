using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Repositories;

/// <summary>
/// Redis persistence for the singleton Plugin activation profile.
/// </summary>
/// <remarks>
/// Stored as one JSON document under an environment-scoped key, like
/// <c>SystemSettings</c>. Plugin IDs are stored as strings because the domain
/// value objects have private constructors and no serialization attributes.
/// </remarks>
public class RedisPluginActivationProfileRepository :
    RedisRepositoryBase,
    IPluginActivationProfileRepository
{
    private const string CompareAndSetScript = """
        local raw = redis.call('GET', KEYS[1])
        if not raw then
          if tonumber(ARGV[1]) ~= 1 then return -1 end
          redis.call('SET', KEYS[1], ARGV[2])
          if ARGV[3] == '1' then redis.call('INCR', KEYS[2]) end
          return 1
        end
        local ok, document = pcall(cjson.decode, raw)
        if not ok then return -2 end
        local current = tonumber(document.revision or 0)
        if current ~= tonumber(ARGV[1]) then return 0 end
        redis.call('SET', KEYS[1], ARGV[2])
        if ARGV[3] == '1' then redis.call('INCR', KEYS[2]) end
        return 1
        """;

    public RedisPluginActivationProfileRepository(
        IConnectionMultiplexer connectionMultiplexer,
        IEnvironmentContext environmentContext)
        : base(connectionMultiplexer, environmentContext)
    {
    }

    public async Task<PluginActivationProfile> GetAsync(CancellationToken cancellationToken = default)
    {
        var json = await StringGetAsync(RedisKeyHelper.PluginActivationProfile(Environment));

        if (string.IsNullOrWhiteSpace(json))
        {
            return PluginActivationProfile.Create();
        }

        var document = RedisSerializer.Deserialize<ActivationProfileDocument>(json);
        if (document is null)
        {
            return PluginActivationProfile.Create();
        }

        return PluginActivationProfile.Reconstitute(
            ToBindings(document.GlobalBindings),
            ToBindings(document.GatewayBindings),
            ToPluginIds(document.GatewayPluginOrder),
            ToPluginIds(document.ServiceRoutePluginOrder),
            document.IsDraft,
            DateTimeOffset.Parse(document.CreatedAt),
            DateTimeOffset.Parse(document.UpdatedAt),
            (document.GatewayPluginConfigurations ?? [])
                .Where(pair => !string.IsNullOrWhiteSpace(pair.Value))
                .Select(pair => new KeyValuePair<PluginId, string>(
                    PluginId.From(pair.Key),
                    pair.Value)),
            document.Revision);
    }

    public async Task MarkCapturedAsync(CancellationToken cancellationToken = default)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var profile = await GetAsync(cancellationToken);
            if (!profile.IsDraft)
                return;

            var expected = profile.Revision;
            profile.MarkAsCaptured();
            if (await ReplaceAsync(profile, expected, bumpConfigurationRevision: false, cancellationToken))
                return;
        }
    }

    public async Task UpdateAsync(
        PluginActivationProfile profile,
        CancellationToken cancellationToken = default)
    {
        var current = await GetAsync(cancellationToken);
        if (profile.Revision == current.Revision)
            return;

        if (profile.Revision < current.Revision ||
            !await TryUpdateAsync(profile, current.Revision, cancellationToken))
        {
            throw new DomainException(
                "Plugin settings were updated by another operation.",
                "PLUGIN_REVISION_CONFLICT");
        }
    }

    public async Task<bool> TryUpdateAsync(
        PluginActivationProfile profile,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        await ReplaceAsync(profile, expectedRevision, bumpConfigurationRevision: true, cancellationToken);

    private async Task<bool> ReplaceAsync(
        PluginActivationProfile profile,
        long expectedRevision,
        bool bumpConfigurationRevision,
        CancellationToken cancellationToken)
    {
        var result = await Database.ScriptEvaluateAsync(
            CompareAndSetScript,
            [
                RedisKeyHelper.PluginActivationProfile(Environment),
                ConfigurationRevisionKey,
            ],
            [
                expectedRevision,
                RedisSerializer.Serialize(ToDocument(profile)),
                bumpConfigurationRevision ? "1" : "0",
            ]);

        return (long)result switch
        {
            1 => true,
            0 => false,
            _ => throw new DomainException(
                "Plugin settings could not be read for compare-and-set.",
                "PLUGIN_SETTINGS_INVALID_STATE"),
        };
    }

    private static ActivationProfileDocument ToDocument(PluginActivationProfile profile)
    {
        return new ActivationProfileDocument(
            profile.GlobalBindings
                .Select(binding => new ActivationBindingDocument(binding.PluginId.Value, binding.Activation.ToString()))
                .ToList(),
            profile.GatewayBindings
                .Select(binding => new ActivationBindingDocument(binding.PluginId.Value, binding.Activation.ToString()))
                .ToList(),
            profile.GatewayPluginOrder.Select(pluginId => pluginId.Value).ToList(),
            profile.ServiceRoutePluginOrder.Select(pluginId => pluginId.Value).ToList(),
            profile.IsDraft,
            profile.CreatedAt.ToString("O"),
            profile.UpdatedAt.ToString("O"),
            profile.GatewayPluginConfigurations.ToDictionary(
                pair => pair.Key.Value,
                pair => pair.Value),
            profile.Revision);
    }

    private static IEnumerable<PluginActivationBinding> ToBindings(
        IReadOnlyList<ActivationBindingDocument>? documents) =>
        (documents ?? [])
            .Where(document => !string.IsNullOrWhiteSpace(document.PluginId))
            .Select(document => new PluginActivationBinding(
                PluginId.From(document.PluginId!),
                Enum.TryParse<PluginActivation>(document.Activation, out var activation)
                    ? activation
                    : PluginActivation.Inherit));

    private static IEnumerable<PluginId> ToPluginIds(IReadOnlyList<string>? ids) =>
        (ids ?? [])
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => PluginId.From(id));

    private sealed record ActivationBindingDocument(string? PluginId, string? Activation);

    private sealed record ActivationProfileDocument(
        List<ActivationBindingDocument>? GlobalBindings,
        List<ActivationBindingDocument>? GatewayBindings,
        List<string>? GatewayPluginOrder,
        List<string>? ServiceRoutePluginOrder,
        bool IsDraft,
        string CreatedAt,
        string UpdatedAt,
        Dictionary<string, string>? GatewayPluginConfigurations = null,
        long Revision = 0);
}
