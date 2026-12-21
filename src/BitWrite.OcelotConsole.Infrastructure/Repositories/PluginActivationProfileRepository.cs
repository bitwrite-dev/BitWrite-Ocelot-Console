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
        if keyType(KEYS[1]) ~= 'none' and keyType(KEYS[1]) ~= 'string' then return -7 end
        if keyType(KEYS[2]) ~= 'none' and keyType(KEYS[2]) ~= 'string' then return -7 end
        if keyType(KEYS[3]) ~= 'none' and keyType(KEYS[3]) ~= 'string' then return -7 end
        if ARGV[4] == '1' then
          if keyType(KEYS[4]) ~= 'hash' then return -7 end
          if redis.call('GET', KEYS[3]) ~= ARGV[5] then return -3 end
          local incarnation = redis.call('HGET', KEYS[4], 'RegistrationIncarnation')
          local registrationRevision = redis.call('HGET', KEYS[4], 'RegistrationRevision')
          if not incarnation or incarnation ~= ARGV[6] then return -4 end
          if not registrationRevision or registrationRevision ~= ARGV[7] then return -5 end
        end
        if ARGV[3] == '1' and not validCounter(redis.call('GET', KEYS[2])) then return -6 end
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

    public async Task<bool> TryUpdateFencedAsync(
        Domain.ValueObjects.Identity.PluginId pluginId,
        PluginActivationProfile profile,
        long expectedRevision,
        string lockToken,
        long expectedIncarnation,
        long expectedRegistrationRevision,
        CancellationToken cancellationToken = default) =>
        await ReplaceAsync(
            profile,
            expectedRevision,
            bumpConfigurationRevision: true,
            cancellationToken,
            pluginId,
            lockToken,
            expectedIncarnation,
            expectedRegistrationRevision);

    public Task<bool> TryUpdateGatewayConfigurationFencedAsync(
        Domain.ValueObjects.Identity.PluginId pluginId,
        PluginActivationProfile profile,
        long expectedRevision,
        string lockToken,
        long expectedIncarnation,
        long expectedRegistrationRevision,
        CancellationToken cancellationToken = default) =>
        TryUpdateFencedAsync(
            pluginId,
            profile,
            expectedRevision,
            lockToken,
            expectedIncarnation,
            expectedRegistrationRevision,
            cancellationToken);

    private async Task<bool> ReplaceAsync(
        PluginActivationProfile profile,
        long expectedRevision,
        bool bumpConfigurationRevision,
        CancellationToken cancellationToken,
        Domain.ValueObjects.Identity.PluginId? pluginId = null,
        string? lockToken = null,
        long? expectedIncarnation = null,
        long? expectedRegistrationRevision = null)
    {
        var fenced = pluginId is not null;
        if (fenced)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(lockToken);
            _ = expectedIncarnation ?? throw new ArgumentNullException(nameof(expectedIncarnation));
            _ = expectedRegistrationRevision ?? throw new ArgumentNullException(nameof(expectedRegistrationRevision));
        }

        var registrationKey = fenced
            ? RedisKeyHelper.Plugin(pluginId!)
            : RedisKeyHelper.PluginActivationProfile(Environment);

        var result = await Database.ScriptEvaluateAsync(
            CompareAndSetScript,
            [
                RedisKeyHelper.PluginActivationProfile(Environment),
                ConfigurationRevisionKey,
                fenced ? RedisKeyHelper.DistributedLock($"plugin-reference:{pluginId!.Value}") : RedisKeyHelper.PluginActivationProfile(Environment),
                registrationKey,
            ],
            [
                expectedRevision,
                RedisSerializer.Serialize(ToDocument(profile)),
                bumpConfigurationRevision ? "1" : "0",
                fenced ? "1" : "0",
                lockToken ?? string.Empty,
                expectedIncarnation?.ToString() ?? string.Empty,
                expectedRegistrationRevision?.ToString() ?? string.Empty,
            ]);

        return (long)result switch
        {
            1 => true,
            0 => false,
            -3 => throw new DomainException(
                "The Plugin fencing token is no longer current.",
                "PLUGIN_FENCED_OUT"),
            -4 => throw new DomainException(
                "The Plugin registration incarnation is no longer current.",
                "PLUGIN_INCARNATION_CONFLICT"),
            -5 => throw new DomainException(
                "The Plugin registration revision is no longer current.",
                "PLUGIN_REVISION_CONFLICT"),
            -6 => throw new DomainException(
                "The Environment configuration revision is not a valid incrementable Redis integer.",
                "PLUGIN_REGISTRATION_COUNTER_INVALID"),
            -7 => throw new DomainException(
                "Plugin settings storage contains an invalid key type.",
                "PLUGIN_SETTINGS_INVALID_STATE"),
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
