using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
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
                    pair.Value)));
    }

    public async Task MarkCapturedAsync(CancellationToken cancellationToken = default)
    {
        var profile = await GetAsync(cancellationToken);
        if (!profile.IsDraft)
        {
            return;
        }

        profile.MarkAsCaptured();

        // Capture acknowledgement does not bump the revision.
        await StringSetAsync(
            RedisKeyHelper.PluginActivationProfile(Environment),
            RedisSerializer.Serialize(ToDocument(profile)));
    }

    public async Task UpdateAsync(
        PluginActivationProfile profile,
        CancellationToken cancellationToken = default)
    {
        await StringSetAndBumpRevisionAsync(
            RedisKeyHelper.PluginActivationProfile(Environment),
            RedisSerializer.Serialize(ToDocument(profile)));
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
                pair => pair.Value));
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
        Dictionary<string, string>? GatewayPluginConfigurations = null);
}
