using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using Microsoft.Extensions.Logging;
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
    private readonly IPluginConfigurationSchemaProvider? _packageSchemas;
    private readonly IDomainEventDispatcher _events;
    private readonly IFencedDistributedLock _fencedLock;
    private readonly ILogger<PluginSettingsCommandHandler>? _logger;

    public PluginSettingsCommandHandler(
        IPluginRepository plugins,
        IPluginActivationProfileRepository profiles,
        IConfigurationPluginCatalog catalog,
        IDomainEventDispatcher events,
        IFencedDistributedLock fencedLock,
        ILogger<PluginSettingsCommandHandler>? logger = null,
        IPluginConfigurationSchemaProvider? packageSchemas = null)
    {
        _plugins = plugins;
        _profiles = profiles;
        _catalog = catalog;
        _packageSchemas = packageSchemas;
        _events = events;
        _fencedLock = fencedLock;
        _logger = logger;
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

                return ValidateGatewayConfigurationAsync(plugin, command.Configuration, cancellationToken);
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
        command.List == PluginOrderList.Gateway
            ? MutateGatewayOrderFencedAsync(command, cancellationToken)
            : MutateAsync(
                async () =>
                {
                    foreach (var pluginId in command.PluginIds)
                    {
                        var plugin = await RequireRegistrationAsync(pluginId, cancellationToken);
                        if (plugin.Metadata.Group != PluginRegistrationGroup.ServiceRoute)
                        {
                            throw new DomainException(
                                $"Plugin '{pluginId.Value}' belongs to group '{plugin.Metadata.Group}' and cannot appear in the {command.List} order.",
                                "PLUGIN_ORDER_GROUP_INVALID");
                        }
                    }
                },
                profile => profile.SetServiceRoutePluginOrder(command.PluginIds),
                "SetPluginOrder",
                command.ExpectedRevision,
                "",
                cancellationToken);

    private async Task<PluginSettingsResponse> MutateGatewayOrderFencedAsync(
        SetPluginOrderCommand command,
        CancellationToken cancellationToken)
    {
        var orderedPluginIds = command.PluginIds
            .DistinctBy(pluginId => pluginId.Value, StringComparer.Ordinal)
            .OrderBy(pluginId => pluginId.Value, StringComparer.Ordinal)
            .ToArray();
        var heldLocks = new List<(string Resource, string Token)>();

        try
        {
            foreach (var pluginId in orderedPluginIds)
            {
                var resource = PluginLockResource(pluginId);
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

                heldLocks.Add((resource, acquired.Token));
            }

            var plugins = new Dictionary<string, Domain.Aggregates.Plugin.Plugin>(StringComparer.Ordinal);
            foreach (var pluginId in command.PluginIds)
            {
                var plugin = await RequireRegistrationAsync(pluginId, cancellationToken);
                if (plugin.Metadata.Group != PluginRegistrationGroup.Gateway)
                {
                    throw new DomainException(
                        $"Plugin '{pluginId.Value}' belongs to group '{plugin.Metadata.Group}' and cannot appear in the {command.List} order.",
                        "PLUGIN_ORDER_GROUP_INVALID");
                }

                plugins[pluginId.Value] = plugin;
            }

            var profile = await _profiles.GetAsync(cancellationToken);
            if (profile.Revision != command.ExpectedRevision)
            {
                throw new DomainException(
                    $"Plugin settings revision is no longer {command.ExpectedRevision}.",
                    "PLUGIN_REVISION_CONFLICT");
            }

            var expected = profile.Revision;
            profile.SetGatewayPluginOrder(command.PluginIds);
            if (profile.Revision == expected)
                return GetPluginSettingsQueryHandler.Map(profile);

            var incarnations = orderedPluginIds
                .Select(pluginId => plugins[pluginId.Value].RegistrationIncarnation
                    ?? throw new DomainException(
                        "Registration incarnation is not assigned.",
                        "INVALID_REGISTRATION_INCARNATION"))
                .ToArray();
            var revisions = orderedPluginIds
                .Select(pluginId => plugins[pluginId.Value].RegistrationRevision)
                .ToArray();
            var tokens = heldLocks.Select(held => held.Token).ToArray();

            var updated = await _profiles.TryUpdateGatewayOrderFencedAsync(
                orderedPluginIds,
                tokens,
                incarnations,
                revisions,
                profile,
                expected,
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
                    "SetPluginOrder",
                    "PluginSettings",
                    expected.ToString(),
                    "Success"),
                cancellationToken);
            return GetPluginSettingsQueryHandler.Map(profile);
        }
        finally
        {
            for (var index = heldLocks.Count - 1; index >= 0; index--)
            {
                var held = heldLocks[index];
                try
                {
                    await _fencedLock.ReleaseAsync(
                        held.Resource,
                        held.Token,
                        CancellationToken.None);
                }
                catch (Exception exception)
                {
                    _logger?.LogWarning(
                        exception,
                        "Failed to release Plugin lock {LockResource} with token {LockToken} after Gateway ordering operation.",
                        held.Resource,
                        held.Token);
                }
            }
        }
    }

    private static string PluginLockResource(PluginId pluginId) =>
        $"plugin-reference:{pluginId.Value}";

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
        var resource = PluginLockResource(pluginId);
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

    private async Task ValidateGatewayConfigurationAsync(
        Domain.Aggregates.Plugin.Plugin plugin,
        string? configuration,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(configuration))
            return;

        var schema = await GetConfigurationSchemaAsync(plugin, ConfigurationScope.Gateway, cancellationToken);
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

    private async Task<ConfigurationSchema?> GetConfigurationSchemaAsync(
        Domain.Aggregates.Plugin.Plugin plugin,
        ConfigurationScope scope,
        CancellationToken cancellationToken)
    {
        if (_packageSchemas is not null &&
            !string.IsNullOrWhiteSpace(plugin.Metadata.PackageId) &&
            !string.IsNullOrWhiteSpace(plugin.Metadata.PackageDigest))
        {
            return await _packageSchemas.GetSchemaAsync(
                plugin.Id.Value,
                plugin.Metadata.PackageId,
                plugin.Metadata.Version,
                plugin.Metadata.PackageDigest,
                scope,
                cancellationToken);
        }

        return _catalog.Find(plugin.Id.Value)?.GetSchema(scope);
    }
}


/// <summary>
/// Reads a Plugin's declared configuration schema for one supported scope.
/// </summary>
public sealed record GetPluginConfigurationSchemaQuery(string PluginId, ConfigurationScope Scope);

public sealed record PluginConfigurationSchemaResponse(
    string PluginId,
    string Scope,
    string? SchemaVersion,
    string JsonSchema,
    string? DefaultConfiguration,
    string ConfigurationRequirement,
    bool IsValid,
    IReadOnlyList<BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics.PluginDiagnostic> Diagnostics);

public sealed class GetPluginConfigurationSchemaQueryHandler
{
    private readonly IConfigurationPluginCatalog _catalog;
    private readonly IPluginRepository? _plugins;
    private readonly IPluginConfigurationSchemaProvider? _packageSchemas;

    public GetPluginConfigurationSchemaQueryHandler(
        IConfigurationPluginCatalog catalog,
        IPluginRepository? plugins = null,
        IPluginConfigurationSchemaProvider? packageSchemas = null)
    {
        _catalog = catalog;
        _plugins = plugins;
        _packageSchemas = packageSchemas;
    }

    public async Task<PluginConfigurationSchemaResponse> HandleAsync(
        GetPluginConfigurationSchemaQuery query,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        ConfigurationSchema? schema;
        if (_plugins is not null && _packageSchemas is not null)
        {
            var registration = await _plugins.GetAsync(
                PluginId.From(query.PluginId), cancellationToken)
                ?? throw new DomainException(
                    $"Plugin '{query.PluginId}' is not registered.",
                    "PLUGIN_NOT_REGISTERED");

            var expectedScope = registration.Metadata.Group switch
            {
                PluginRegistrationGroup.Gateway when query.Scope == ConfigurationScope.Gateway => true,
                PluginRegistrationGroup.ServiceRoute when query.Scope is ConfigurationScope.Service or ConfigurationScope.Route => true,
                _ => false,
            };
            if (!expectedScope)
            {
                throw new DomainException(
                    $"Configuration scope '{query.Scope}' is not supported for Plugin '{query.PluginId}'.",
                    "PLUGIN_CONFIGURATION_SCOPE_INVALID");
            }

            if (string.IsNullOrWhiteSpace(registration.Metadata.PackageId) ||
                string.IsNullOrWhiteSpace(registration.Metadata.PackageDigest))
            {
                throw new DomainException(
                    $"Registered Plugin '{query.PluginId}' has no immutable package identity.",
                    "PLUGIN_PACKAGE_NOT_AVAILABLE");
            }

            schema = await _packageSchemas.GetSchemaAsync(
                query.PluginId,
                registration.Metadata.PackageId,
                registration.Metadata.Version,
                registration.Metadata.PackageDigest,
                query.Scope,
                cancellationToken);
        }
        else
        {
            var plugin = _catalog.Find(query.PluginId)
                ?? throw new DomainException(
                    $"Configuration Plugin '{query.PluginId}' was not found.",
                    "PLUGIN_NOT_FOUND");

            var expectedScope = plugin.Manifest.Group switch
            {
                PluginGroup.Gateway when query.Scope == ConfigurationScope.Gateway => true,
                PluginGroup.ServiceRoute when query.Scope is ConfigurationScope.Service or ConfigurationScope.Route => true,
                _ => false,
            };
            if (!expectedScope)
            {
                throw new DomainException(
                    $"Configuration scope '{query.Scope}' is not supported for Plugin '{query.PluginId}'.",
                    "PLUGIN_CONFIGURATION_SCOPE_INVALID");
            }

            schema = plugin.GetSchema(query.Scope);
        }

        if (schema is null)
        {
            throw new DomainException(
                $"Configuration schema for Plugin '{query.PluginId}' at scope '{query.Scope}' is unavailable.",
                "PLUGIN_CONFIGURATION_SCHEMA_UNAVAILABLE");
        }

        var validation = ConfigurationSchemaValidator.Validate(
            schema,
            query.Scope,
            BitWrite.OcelotConsole.Plugin.Abstractions.PluginId.Create(query.PluginId));

        return new PluginConfigurationSchemaResponse(
            query.PluginId,
            query.Scope.ToString(),
            schema.SchemaVersion,
            schema.JsonSchema ?? "{}",
            schema.DefaultConfiguration,
            schema.ConfigurationRequirement.ToString(),
            validation.IsValid,
            validation.Diagnostics);
    }
}
