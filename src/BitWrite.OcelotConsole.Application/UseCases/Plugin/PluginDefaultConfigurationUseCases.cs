using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using PluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using PluginRegistrationGroup = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public sealed record GetPluginDefaultConfigurationQuery(string PluginId);

public sealed record SavePluginDefaultConfigurationCommand(
    string PluginId,
    long RegistrationIncarnation,
    long ExpectedRevision,
    string Configuration);

public sealed record DeletePluginDefaultConfigurationCommand(
    string PluginId,
    long RegistrationIncarnation,
    long ExpectedRevision);

public sealed record PluginDefaultConfigurationResponse(
    string PluginId,
    int SchemaVersion,
    long RegistrationIncarnation,
    long Revision,
    string Configuration);

public sealed class PluginDefaultConfigurationUseCases
{
    private readonly IPluginRepository _plugins;
    private readonly IPluginDefaultConfigurationRepository _defaults;
    private readonly IPluginConfigurationSchemaProvider _schemas;
    private readonly IFencedDistributedLock _locks;

    public PluginDefaultConfigurationUseCases(
        IPluginRepository plugins,
        IPluginDefaultConfigurationRepository defaults,
        IPluginConfigurationSchemaProvider schemas,
        IFencedDistributedLock locks)
    {
        _plugins = plugins;
        _defaults = defaults;
        _schemas = schemas;
        _locks = locks;
    }

    public async Task<PluginDefaultConfigurationResponse> GetAsync(
        GetPluginDefaultConfigurationQuery query,
        CancellationToken cancellationToken = default)
    {
        var id = PluginId.From(query.PluginId);
        var plugin = await RequirePlugin(id, cancellationToken);
        EnsureServiceRoute(plugin);

        var stored = await _defaults.GetAsync(id.Value, cancellationToken);
        if (stored is null || stored.RegistrationIncarnation != plugin.RegistrationIncarnation)
        {
            var schema = await GetSchema(plugin, cancellationToken);
            return new PluginDefaultConfigurationResponse(
                id.Value,
                1,
                plugin.RegistrationIncarnation!.Value,
                0,
                string.IsNullOrWhiteSpace(schema.DefaultConfiguration)
                    ? "{}"
                    : schema.DefaultConfiguration);
        }

        return new PluginDefaultConfigurationResponse(
            id.Value,
            stored.SchemaVersion,
            stored.RegistrationIncarnation,
            stored.Revision,
            stored.Configuration);
    }

    public async Task<PluginDefaultConfigurationResponse> SaveAsync(
        SavePluginDefaultConfigurationCommand command,
        CancellationToken cancellationToken = default)
    {
        var id = PluginId.From(command.PluginId);
        var plugin = await RequirePlugin(id, cancellationToken);
        EnsureServiceRoute(plugin);

        if (plugin.RegistrationIncarnation != command.RegistrationIncarnation)
        {
            throw new DomainException(
                "Plugin registration changed.",
                "PLUGIN_INCARNATION_CONFLICT");
        }

        var schema = await GetSchema(plugin, cancellationToken);
        if (!ConfigurationDocument.TryFromJson(command.Configuration, out var document, out _) ||
            document is null ||
            document.Root?.ValueKind != System.Text.Json.JsonValueKind.Object)
        {
            throw new DomainException(
                "Configuration must be a valid JSON object.",
                "PLUGIN_CONFIGURATION_INVALID");
        }

        var validation = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            document,
            schema.Scope,
            BitWrite.OcelotConsole.Plugin.Abstractions.PluginId.Create(id.Value));
        if (!validation.IsValid)
        {
            throw new DomainException(
                string.Join("; ", validation.Diagnostics.Select(item => $"{item.Code}: {item.Message}")),
                "PLUGIN_CONFIGURATION_INVALID");
        }

        var resource = $"plugin-reference:{id.Value}";
        var lease = await _locks.AcquireFencedAsync(
            resource,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            cancellationToken);
        if (!lease.Success || string.IsNullOrWhiteSpace(lease.Token))
        {
            throw new DomainException(
                "Plugin registration lock is unavailable.",
                "PLUGIN_LOCK_UNAVAILABLE");
        }

        try
        {
            if (await _plugins.GetAsync(id, cancellationToken) is not { } current ||
                current.RegistrationIncarnation != command.RegistrationIncarnation)
            {
                throw new DomainException(
                    "Plugin registration changed.",
                    "PLUGIN_INCARNATION_CONFLICT");
            }

            var saved = await _defaults.TrySaveAsync(
                id.Value,
                command.RegistrationIncarnation,
                command.ExpectedRevision,
                lease.Token,
                document.Json ?? "{}",
                cancellationToken);
            if (!saved)
            {
                throw new DomainException(
                    "Plugin default configuration was changed by another operation.",
                    "PLUGIN_DEFAULT_CONFIGURATION_REVISION_CONFLICT");
            }

            return await GetAsync(
                new GetPluginDefaultConfigurationQuery(id.Value),
                cancellationToken);
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lease.Token, CancellationToken.None);
        }
    }

    public async Task DeleteAsync(
        DeletePluginDefaultConfigurationCommand command,
        CancellationToken cancellationToken = default)
    {
        var id = PluginId.From(command.PluginId);
        var plugin = await RequirePlugin(id, cancellationToken);
        EnsureServiceRoute(plugin);

        if (plugin.RegistrationIncarnation != command.RegistrationIncarnation)
        {
            throw new DomainException(
                "Plugin registration changed.",
                "PLUGIN_INCARNATION_CONFLICT");
        }

        var resource = $"plugin-reference:{id.Value}";
        var lease = await _locks.AcquireFencedAsync(
            resource,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            cancellationToken);
        if (!lease.Success || string.IsNullOrWhiteSpace(lease.Token))
        {
            throw new DomainException(
                "Plugin registration lock is unavailable.",
                "PLUGIN_LOCK_UNAVAILABLE");
        }

        try
        {
            var stored = await _defaults.GetAsync(id.Value, cancellationToken);
            if (stored is null ||
                stored.RegistrationIncarnation != command.RegistrationIncarnation ||
                stored.Revision != command.ExpectedRevision)
            {
                throw new DomainException(
                    "Plugin default configuration revision conflict.",
                    "PLUGIN_DEFAULT_CONFIGURATION_REVISION_CONFLICT");
            }

            if (await _plugins.GetAsync(id, cancellationToken) is not { } current ||
                current.RegistrationIncarnation != command.RegistrationIncarnation)
            {
                throw new DomainException(
                    "Plugin registration changed.",
                    "PLUGIN_INCARNATION_CONFLICT");
            }

            var deleted = await _defaults.TryDeleteFencedAsync(
                id.Value,
                command.RegistrationIncarnation,
                command.ExpectedRevision,
                lease.Token,
                cancellationToken);
            if (!deleted)
            {
                throw new DomainException(
                    "Plugin default configuration revision conflict.",
                    "PLUGIN_DEFAULT_CONFIGURATION_REVISION_CONFLICT");
            }
        }
        finally
        {
            await _locks.ReleaseAsync(resource, lease.Token, CancellationToken.None);
        }
    }

    private async Task<DomainPlugin> RequirePlugin(
        PluginId id,
        CancellationToken cancellationToken)
    {
        return await _plugins.GetAsync(id, cancellationToken)
            ?? throw new DomainException(
                $"Plugin '{id.Value}' is not registered.",
                "PLUGIN_NOT_REGISTERED");
    }

    private static void EnsureServiceRoute(DomainPlugin plugin)
    {
        if (plugin.Metadata.Group != PluginRegistrationGroup.ServiceRoute)
        {
            throw new DomainException(
                "Plugin Default Configuration is available only for ServiceRoute Plugins.",
                "PLUGIN_DEFAULT_CONFIGURATION_GROUP_INVALID");
        }
    }

    private async Task<ConfigurationSchema> GetSchema(
        DomainPlugin plugin,
        CancellationToken cancellationToken)
    {
        var schema = await _schemas.GetSchemaAsync(
            plugin.Id.Value,
            plugin.Metadata.PackageId!,
            plugin.Metadata.Version,
            plugin.Metadata.PackageDigest!,
            ConfigurationScope.Service,
            cancellationToken);

        return schema
            ?? throw new DomainException(
                "Plugin configuration schema is unavailable.",
                "PLUGIN_CONFIGURATION_SCHEMA_UNAVAILABLE");
    }
}
