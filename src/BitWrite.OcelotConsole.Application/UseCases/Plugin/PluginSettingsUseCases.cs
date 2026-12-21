using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using PluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public enum PluginOrderList
{
    Gateway,
    ServiceRoute,
}

public sealed record GetPluginSettingsQuery();

public sealed record SetPluginActivationCommand(
    PluginActivationScope Scope,
    PluginId PluginId,
    PluginActivation Activation,
    long ExpectedRevision,
    string InitiatedBy = "",
    string CorrelationId = "");

public sealed record RemovePluginActivationCommand(
    PluginActivationScope Scope,
    PluginId PluginId,
    long ExpectedRevision,
    string InitiatedBy = "",
    string CorrelationId = "");

public sealed record SetGatewayPluginConfigurationCommand(
    PluginId PluginId,
    string? Configuration,
    long ExpectedRevision,
    string InitiatedBy = "",
    string CorrelationId = "");

public sealed record SetPluginOrderCommand(
    PluginOrderList List,
    IReadOnlyList<PluginId> PluginIds,
    long ExpectedRevision,
    string InitiatedBy = "",
    string CorrelationId = "");

public sealed record PluginActivationEntryResponse(string PluginId, string Activation);

public sealed record GatewayPluginConfigurationResponse(string PluginId, string Configuration);

public sealed record PluginSettingsResponse(
    long Revision,
    IReadOnlyList<PluginActivationEntryResponse> GlobalActivation,
    IReadOnlyList<PluginActivationEntryResponse> GatewayActivation,
    IReadOnlyList<GatewayPluginConfigurationResponse> GatewayConfiguration,
    IReadOnlyList<string> GatewayPluginOrder,
    IReadOnlyList<string> ServiceRoutePluginOrder,
    bool IsDraft,
    DateTimeOffset UpdatedAt);

public sealed class GetPluginSettingsQueryHandler
{
    private readonly IPluginActivationProfileRepository _profiles;

    public GetPluginSettingsQueryHandler(IPluginActivationProfileRepository profiles)
    {
        _profiles = profiles;
    }

    public async Task<PluginSettingsResponse> HandleAsync(
        GetPluginSettingsQuery query,
        CancellationToken cancellationToken = default) =>
        Map(await _profiles.GetAsync(cancellationToken));

    internal static PluginSettingsResponse Map(PluginActivationProfile profile) =>
        new(
            profile.Revision,
            profile.GlobalBindings
                .Select(binding => new PluginActivationEntryResponse(
                    binding.PluginId.Value,
                    binding.Activation.ToString()))
                .ToArray(),
            profile.GatewayBindings
                .Select(binding => new PluginActivationEntryResponse(
                    binding.PluginId.Value,
                    binding.Activation.ToString()))
                .ToArray(),
            profile.GatewayPluginConfigurations
                .OrderBy(pair => pair.Key.Value, StringComparer.Ordinal)
                .Select(pair => new GatewayPluginConfigurationResponse(
                    pair.Key.Value,
                    pair.Value))
                .ToArray(),
            profile.GatewayPluginOrder.Select(id => id.Value).ToArray(),
            profile.ServiceRoutePluginOrder.Select(id => id.Value).ToArray(),
            profile.IsDraft,
            profile.UpdatedAt);
}

public sealed class PluginSettingsCommandHandler
{
    private enum FencedProfileWrite
    {
        Activation,
        GatewayConfiguration,
    }

    private readonly IPluginRepository _plugins;
    private readonly IPluginActivationProfileRepository _profiles;
    private readonly IConfigurationPluginCatalog _catalog;
    private readonly IDomainEventDispatcher _events;
    private readonly IFencedDistributedLock _fencedLock;

    public PluginSettingsCommandHandler(
        IPluginRepository plugins,
        IPluginActivationProfileRepository profiles,
        IConfigurationPluginCatalog catalog,
        IDomainEventDispatcher events,
        IFencedDistributedLock fencedLock)
    {
        _plugins = plugins;
        _profiles = profiles;
        _catalog = catalog;
        _events = events;
        _fencedLock = fencedLock;
    }

    public Task<PluginSettingsResponse> HandleAsync(
        SetPluginActivationCommand command,
        CancellationToken cancellationToken = default) =>
        MutateSinglePluginFencedAsync(
            command.PluginId,
            command.ExpectedRevision,
            null,
            profile => profile.SetActivation(command.Scope, command.PluginId, command.Activation),
            FencedProfileWrite.Activation,
            "SetPluginActivation",
            command.CorrelationId,
            cancellationToken);

    public Task<PluginSettingsResponse> HandleAsync(
        RemovePluginActivationCommand command,
        CancellationToken cancellationToken = default) =>
        MutateSinglePluginFencedAsync(
            command.PluginId,
            command.ExpectedRevision,
            null,
            profile => profile.RemoveActivation(command.Scope, command.PluginId),
            FencedProfileWrite.Activation,
            "RemovePluginActivation",
            command.CorrelationId,
            cancellationToken);

    public Task<PluginSettingsResponse> HandleAsync(
        SetGatewayPluginConfigurationCommand command,
        CancellationToken cancellationToken = default) =>
        MutateSinglePluginFencedAsync(
            command.PluginId,
            command.ExpectedRevision,
            plugin =>
            {
                if (plugin.Metadata.Group != PluginRegistrationGroup.Gateway)
                {
                    throw new DomainException(
                        $"Plugin '{command.PluginId.Value}' is not a Gateway Plugin.",
                        "GATEWAY_PLUGIN_CONFIGURATION_SCOPE_INVALID");
                }

                ValidateGatewayConfiguration(plugin, command.Configuration);
                return Task.CompletedTask;
            },
            profile => profile.SetGatewayPluginConfiguration(
                command.PluginId,
                command.Configuration),
            FencedProfileWrite.GatewayConfiguration,
            "SetGatewayPluginConfiguration",
            command.CorrelationId,
            cancellationToken);

    public Task<PluginSettingsResponse> HandleAsync(
        SetPluginOrderCommand command,
        CancellationToken cancellationToken = default) =>
        MutateAsync(
            async () =>
            {
                var requiredGroup = command.List == PluginOrderList.Gateway
                    ? PluginRegistrationGroup.Gateway
                    : PluginRegistrationGroup.ServiceRoute;
                foreach (var pluginId in command.PluginIds)
                {
                    var plugin = await RequireRegistrationAsync(pluginId, cancellationToken);
                    if (plugin.Metadata.Group != requiredGroup)
                    {
                        throw new DomainException(
                            $"Plugin '{pluginId.Value}' belongs to group '{plugin.Metadata.Group}' and cannot appear in the {command.List} order.",
                            "PLUGIN_ORDER_GROUP_INVALID");
                    }
                }
            },
            profile =>
            {
                if (command.List == PluginOrderList.Gateway)
                    profile.SetGatewayPluginOrder(command.PluginIds);
                else
                    profile.SetServiceRoutePluginOrder(command.PluginIds);
            },
            "SetPluginOrder",
            command.ExpectedRevision,
            "",
            cancellationToken);

    private async Task<PluginSettingsResponse> MutateSinglePluginFencedAsync(
        PluginId pluginId,
        long expectedRevision,
        Func<Domain.Aggregates.Plugin.Plugin, Task>? validatePlugin,
        Action<PluginActivationProfile> mutate,
        FencedProfileWrite writeKind,
        string action,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var resource = $"plugin-reference:{pluginId.Value}";
        var acquired = await _fencedLock.AcquireFencedAsync(
            resource,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            cancellationToken);
        if (!acquired.Success || string.IsNullOrWhiteSpace(acquired.Token))
        {
            throw new DomainException(
                "The Plugin lock could not be acquired.",
                "PLUGIN_LOCK_UNAVAILABLE");
        }

        try
        {
            var plugin = await RequireRegistrationAsync(pluginId, cancellationToken);
            if (validatePlugin is not null)
                await validatePlugin(plugin);

            var profile = await _profiles.GetAsync(cancellationToken);
            if (profile.Revision != expectedRevision)
            {
                throw new DomainException(
                    $"Plugin settings revision is no longer {expectedRevision}.",
                    "PLUGIN_REVISION_CONFLICT");
            }

            var expected = profile.Revision;
            mutate(profile);
            if (profile.Revision == expected)
                return GetPluginSettingsQueryHandler.Map(profile);

            var incarnation = plugin.RegistrationIncarnation
                ?? throw new DomainException(
                    "Registration incarnation is not assigned.",
                    "INVALID_REGISTRATION_INCARNATION");
            var updated = writeKind == FencedProfileWrite.GatewayConfiguration
                ? await _profiles.TryUpdateGatewayConfigurationFencedAsync(
                    plugin.Id,
                    profile,
                    expected,
                    acquired.Token,
                    incarnation,
                    plugin.RegistrationRevision,
                    cancellationToken)
                : await _profiles.TryUpdateFencedAsync(
                    plugin.Id,
                    profile,
                    expected,
                    acquired.Token,
                    incarnation,
                    plugin.RegistrationRevision,
                    cancellationToken);
            if (!updated)
            {
                throw new DomainException(
                    "Plugin settings were updated by another operation.",
                    "PLUGIN_REVISION_CONFLICT");
            }

            await _events.DispatchAsync(
                new AuditRecorded(
                    "api",
                    action,
                    "PluginSettings",
                    expected.ToString(),
                    "Success"),
                cancellationToken);
            return GetPluginSettingsQueryHandler.Map(profile);
        }
        finally
        {
            await _fencedLock.ReleaseAsync(resource, acquired.Token, CancellationToken.None);
        }
    }

    private async Task<PluginSettingsResponse> MutateAsync(
        Func<Task> validate,
        Action<PluginActivationProfile> mutate,
        string action,
        long expectedRevision,
        string correlationId,
        CancellationToken cancellationToken)
    {
        await validate();
        var profile = await _profiles.GetAsync(cancellationToken);
        if (profile.Revision != expectedRevision)
        {
            throw new DomainException(
                $"Plugin settings revision is no longer {expectedRevision}.",
                "PLUGIN_REVISION_CONFLICT");
        }

        var expected = profile.Revision;
        mutate(profile);

        if (profile.Revision == expected)
            return GetPluginSettingsQueryHandler.Map(profile);

        if (!await _profiles.TryUpdateAsync(profile, expected, cancellationToken))
        {
            throw new DomainException(
                "Plugin settings were updated by another operation.",
                "PLUGIN_REVISION_CONFLICT");
        }

        await _events.DispatchAsync(
            new AuditRecorded(
                "api",
                action,
                "PluginSettings",
                expected.ToString(),
                "Success"),
            cancellationToken);

        return GetPluginSettingsQueryHandler.Map(profile);
    }

    private async Task<Domain.Aggregates.Plugin.Plugin> RequireRegistrationAsync(
        PluginId pluginId,
        CancellationToken cancellationToken) =>
        await _plugins.GetAsync(pluginId, cancellationToken)
        ?? throw new DomainException(
            $"Plugin '{pluginId.Value}' is not registered.",
            "PLUGIN_NOT_REGISTERED");

    private void ValidateGatewayConfiguration(
        Domain.Aggregates.Plugin.Plugin plugin,
        string? configuration)
    {
        if (string.IsNullOrWhiteSpace(configuration))
            return;

        var schema = _catalog.Find(plugin.Id.Value)
            ?.GetSchema(ConfigurationScope.Gateway);
        if (schema is null)
        {
            throw new DomainException(
                $"Gateway configuration schema for '{plugin.Id.Value}' is unavailable.",
                "PLUGIN_CONFIGURATION_SCHEMA_UNAVAILABLE");
        }

        if (!ConfigurationDocument.TryFromJson(configuration, out var document, out var error))
        {
            throw new DomainException(
                $"Gateway configuration is not valid JSON: {error}",
                "PLUGIN_CONFIGURATION_INVALID");
        }

        var validation = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            document,
            ConfigurationScope.Gateway,
            BitWrite.OcelotConsole.Plugin.Abstractions.PluginId.Create(plugin.Id.Value));
        if (!validation.IsValid)
        {
            throw new DomainException(
                string.Join("; ", validation.Diagnostics.Select(d => $"{d.Code}: {d.Message}")),
                "PLUGIN_CONFIGURATION_INVALID");
        }
    }
}
