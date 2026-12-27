using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public sealed record ListPluginRegistrationsQuery(int Page = 1, int PageSize = 20);

public sealed record GetPluginRegistrationQuery(string PluginId);

public sealed record GetPluginReferencesQuery(string PluginId);

public sealed record PluginReferenceResponse(
    string Type,
    string Id,
    string? Environment,
    string? Location,
    string? State);

public sealed record PluginReferencesResponse(
    string PluginId,
    IReadOnlyList<PluginReferenceResponse> References);

public sealed class GetPluginReferencesQueryHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IPluginReferenceInspector _references;

    public GetPluginReferencesQueryHandler(
        IPluginRepository plugins,
        IPluginReferenceInspector references)
    {
        _plugins = plugins;
        _references = references;
    }

    public async Task<PluginReferencesResponse> HandleAsync(
        GetPluginReferencesQuery query,
        CancellationToken cancellationToken = default)
    {
        var id = DomainPluginId.From(query.PluginId);
        if (await _plugins.GetAsync(id, cancellationToken) is null)
        {
            throw new DomainException(
                $"Plugin '{query.PluginId}' is not registered.",
                "PLUGIN_NOT_REGISTERED");
        }

        var references = await _references.InspectAsync(id, cancellationToken);
        return new PluginReferencesResponse(
            id.Value,
            references
                .OrderBy(reference => reference.Environment, StringComparer.Ordinal)
                .ThenBy(reference => reference.Type, StringComparer.Ordinal)
                .ThenBy(reference => reference.Id, StringComparer.Ordinal)
                .Select(reference => new PluginReferenceResponse(
                    reference.Type,
                    reference.Id,
                    reference.Environment,
                    reference.Location,
                    reference.State))
                .ToArray());
    }
}


public sealed record RegisterPluginCommand(
    string PluginId,
    string InitiatedBy = "",
    string CorrelationId = "");

public sealed record ReplacePluginRegistrationCommand(
    string PluginId,
    long ExpectedIncarnation,
    long ExpectedRevision,
    string InitiatedBy = "",
    string CorrelationId = "");

public sealed record UnregisterPluginCommand(
    string PluginId,
    long ExpectedIncarnation,
    long ExpectedRevision,
    string InitiatedBy = "",
    string CorrelationId = "");

public sealed record PluginRegistrationResponse(
    string PluginId,
    long RegistrationIncarnation,
    long RegistrationRevision,
    PluginManifest Manifest,
    DateTimeOffset RegisteredAt,
    DateTimeOffset UpdatedAt,
    string CatalogAvailability,
    bool Deprecated);

public sealed record PluginRegistrationListResponse(
    IReadOnlyList<PluginRegistrationResponse> Plugins,
    int TotalCount,
    int Page,
    int PageSize);

public sealed class PluginReferencedException(
    DomainPluginId pluginId,
    IReadOnlyList<PluginReferenceInfo> references)
    : Exception($"Plugin '{pluginId.Value}' is still referenced.")
{
    public DomainPluginId PluginId { get; } = pluginId;
    public IReadOnlyList<PluginReferenceInfo> References { get; } = references;
}

public static class PluginRegistrationProjection
{
    public static PluginManifest ToManifest(
        DomainPluginId id,
        Domain.Aggregates.Plugin.PluginRegistrationMetadata metadata) =>
        new()
        {
            ManifestVersion = metadata.ManifestVersion,
            Id = id.Value,
            Name = metadata.Name,
            Version = metadata.Version,
            Description = metadata.Description,
            Publisher = metadata.Publisher,
            License = metadata.License,
            DocumentationUrl = metadata.DocumentationUrl,
            SourceRepository = metadata.SourceRepository,
            PackageId = metadata.PackageId,
            PackageDigest = metadata.PackageDigest,
            Group = metadata.Group == Domain.Aggregates.Plugin.PluginRegistrationGroup.Gateway
                ? PluginGroup.Gateway
                : PluginGroup.ServiceRoute,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = metadata.Compatibility.MinimumBitWriteVersion,
                SupportedTargetFrameworks = metadata.Compatibility.SupportedTargetFrameworks,
                SupportedOcelotVersions = metadata.Compatibility.SupportedOcelotVersions,
            },
            Provides = metadata.Provides,
            Requires = metadata.Requires,
            Dependencies = metadata.Dependencies
                .Select(dependency => new PluginDependency
                {
                    PluginId = dependency.PluginId,
                    MinimumVersion = dependency.MinimumVersion,
                    IsOptional = dependency.IsOptional,
                })
                .ToArray(),
            Deprecation = metadata.Deprecation is null
                ? null
                : new PluginDeprecation
                {
                    IsDeprecated = metadata.Deprecation.IsDeprecated,
                    Reason = metadata.Deprecation.Reason,
                    ReplacementPluginId = metadata.Deprecation.ReplacementPluginId,
                    RetireAfter = metadata.Deprecation.RetireAfter,
                },
        };
}

public sealed class RegisterPluginCommandHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IPluginManifestCatalog _manifests;
    private readonly IDomainEventDispatcher _events;
    private readonly IFencedDistributedLock _fencedLock;

    public RegisterPluginCommandHandler(
        IPluginRepository plugins,
        IPluginManifestCatalog manifests,
        IDomainEventDispatcher events,
        IFencedDistributedLock fencedLock)
    {
        _plugins = plugins;
        _manifests = manifests;
        _events = events;
        _fencedLock = fencedLock;
    }

    public async Task<PluginRegistrationResponse> HandleAsync(
        RegisterPluginCommand command,
        CancellationToken cancellationToken = default)
    {
        var manifest = await _manifests.FindAsync(command.PluginId, cancellationToken)
            ?? throw new DomainException(
                $"Plugin Manifest '{command.PluginId}' is not available.",
                "PLUGIN_MANIFEST_NOT_AVAILABLE");
        if (!string.Equals(command.PluginId, manifest.Id, StringComparison.Ordinal))
        {
            throw new DomainException(
                $"Requested PluginId '{command.PluginId}' does not match Manifest Id '{manifest.Id}'.",
                "PLUGIN_ID_MISMATCH");
        }

        var validation = PluginManifestValidator.Validate(manifest);
        if (!validation.IsValid)
        {
            throw new DomainException(
                "Plugin Manifest is invalid: " + string.Join(
                    "; ",
                    validation.Diagnostics.Select(d => $"{d.Code}: {d.Message}")),
                "INVALID_PLUGIN_MANIFEST");
        }

        var id = DomainPluginId.From(manifest.Id!);
        var resource = $"plugin-reference:{id.Value}";
        var acquired = await _fencedLock.AcquireFencedAsync(
            resource,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            cancellationToken);

        if (!acquired.Success || string.IsNullOrWhiteSpace(acquired.Token))
        {
            throw new DomainException(
                "The Plugin registration lock could not be acquired.",
                "PLUGIN_LOCK_UNAVAILABLE");
        }

        try
        {
            var plugin = DomainPlugin.Register(id, PluginRegistrationMapper.FromManifest(manifest));
            var lifecycle = await _plugins.AddFencedAsync(
                plugin,
                acquired.Token,
                cancellationToken);
            plugin.AssignRegistrationIncarnation(lifecycle.RegistrationIncarnation);

            foreach (var domainEvent in plugin.DomainEvents)
                await _events.DispatchAsync(domainEvent, cancellationToken);
            plugin.ClearDomainEvents();

            await _events.DispatchAsync(
                new AuditRecorded(
                    command.InitiatedBy,
                    "RegisterPlugin",
                    "Plugin",
                    plugin.Id.Value,
                    "Success"),
                cancellationToken);

            return ToResponse(plugin, "Available");
        }
        finally
        {
            await _fencedLock.ReleaseAsync(resource, acquired.Token, CancellationToken.None);
        }
    }

    internal static PluginRegistrationResponse ToResponse(
        DomainPlugin plugin,
        string availability) =>
        new(
            plugin.Id.Value,
            plugin.RegistrationIncarnation
                ?? throw new DomainException(
                    "Registration incarnation is not assigned.",
                    "INVALID_REGISTRATION_INCARNATION"),
            plugin.RegistrationRevision,
            PluginRegistrationProjection.ToManifest(plugin.Id, plugin.Metadata),
            plugin.RegisteredAt,
            plugin.UpdatedAt,
            availability,
            plugin.Metadata.Deprecation?.IsDeprecated == true);
}

public sealed class ReplacePluginRegistrationCommandHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IPluginManifestCatalog _manifests;
    private readonly IDomainEventDispatcher _events;
    private readonly IFencedDistributedLock _fencedLock;

    public ReplacePluginRegistrationCommandHandler(
        IPluginRepository plugins,
        IPluginManifestCatalog manifests,
        IDomainEventDispatcher events,
        IFencedDistributedLock fencedLock)
    {
        _plugins = plugins;
        _manifests = manifests;
        _events = events;
        _fencedLock = fencedLock;
    }

    public async Task<PluginRegistrationResponse> HandleAsync(
        ReplacePluginRegistrationCommand command,
        CancellationToken cancellationToken = default)
    {
        var id = DomainPluginId.From(command.PluginId);
        var manifest = await _manifests.FindAsync(command.PluginId, cancellationToken)
            ?? throw new DomainException(
                $"Plugin Manifest '{command.PluginId}' is not available.",
                "PLUGIN_MANIFEST_NOT_AVAILABLE");
        if (!string.Equals(manifest.Id, command.PluginId, StringComparison.Ordinal))
        {
            throw new DomainException(
                $"Requested PluginId '{command.PluginId}' does not match Manifest Id '{manifest.Id}'.",
                "PLUGIN_ID_MISMATCH");
        }

        var validation = PluginManifestValidator.Validate(manifest);
        if (!validation.IsValid)
        {
            throw new DomainException(
                "Plugin Manifest is invalid: " + string.Join(
                    "; ",
                    validation.Diagnostics.Select(d => $"{d.Code}: {d.Message}")),
                "INVALID_PLUGIN_MANIFEST");
        }

        var resource = $"plugin-reference:{id.Value}";
        var acquired = await _fencedLock.AcquireFencedAsync(
            resource,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            cancellationToken);
        if (!acquired.Success || string.IsNullOrWhiteSpace(acquired.Token))
        {
            throw new DomainException(
                "The Plugin registration lock could not be acquired.",
                "PLUGIN_LOCK_UNAVAILABLE");
        }

        try
        {
            var plugin = await _plugins.GetAsync(id, cancellationToken)
                ?? throw new DomainException(
                    $"Plugin '{command.PluginId}' is not registered.",
                    "PLUGIN_NOT_REGISTERED");
            if (plugin.RegistrationIncarnation != command.ExpectedIncarnation)
            {
                throw new DomainException(
                    $"Plugin '{command.PluginId}' incarnation is no longer {command.ExpectedIncarnation}.",
                    "PLUGIN_INCARNATION_CONFLICT");
            }

            if (plugin.RegistrationRevision != command.ExpectedRevision)
            {
                throw new DomainException(
                    $"Plugin '{command.PluginId}' revision is no longer {command.ExpectedRevision}.",
                    "PLUGIN_REVISION_CONFLICT");
            }

            var before = plugin.RegistrationRevision;
            plugin.ReplaceMetadata(PluginRegistrationMapper.FromManifest(manifest));
            if (plugin.RegistrationRevision == before)
            {
                if (!await _plugins.ValidateFencedLifecycleAsync(
                        plugin.Id,
                        command.ExpectedIncarnation,
                        command.ExpectedRevision,
                        acquired.Token,
                        cancellationToken))
                {
                    throw new DomainException(
                        $"Plugin '{command.PluginId}' revision is no longer {command.ExpectedRevision}.",
                        "PLUGIN_REVISION_CONFLICT");
                }

                return RegisterPluginCommandHandler.ToResponse(plugin, "Available");
            }

            if (!await _plugins.TryUpdateFencedAsync(
                    plugin,
                    command.ExpectedRevision,
                    acquired.Token,
                    cancellationToken))
            {
                throw new DomainException(
                    $"Plugin '{command.PluginId}' revision is no longer {command.ExpectedRevision}.",
                    "PLUGIN_REVISION_CONFLICT");
            }

            foreach (var domainEvent in plugin.DomainEvents)
                await _events.DispatchAsync(domainEvent, cancellationToken);
            plugin.ClearDomainEvents();

            await _events.DispatchAsync(
                new AuditRecorded(
                    command.InitiatedBy,
                    "UpdatePluginRegistration",
                    "Plugin",
                    plugin.Id.Value,
                    "Success"),
                cancellationToken);

            return RegisterPluginCommandHandler.ToResponse(plugin, "Available");
        }
        finally
        {
            await _fencedLock.ReleaseAsync(resource, acquired.Token, CancellationToken.None);
        }
    }
}

public sealed class UnregisterPluginCommandHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IPluginReferenceInspector _references;
    private readonly IDomainEventDispatcher _events;
    private readonly IFencedDistributedLock _fencedLock;

    public UnregisterPluginCommandHandler(
        IPluginRepository plugins,
        IPluginReferenceInspector references,
        IDomainEventDispatcher events,
        IFencedDistributedLock fencedLock)
    {
        _plugins = plugins;
        _references = references;
        _events = events;
        _fencedLock = fencedLock;
    }

    public async Task HandleAsync(
        UnregisterPluginCommand command,
        CancellationToken cancellationToken = default)
    {
        var id = DomainPluginId.From(command.PluginId);
        var resource = $"plugin-reference:{id.Value}";
        var acquired = await _fencedLock.AcquireFencedAsync(
            resource,
            TimeSpan.FromSeconds(30),
            TimeSpan.FromSeconds(10),
            cancellationToken);
        if (!acquired.Success || string.IsNullOrWhiteSpace(acquired.Token))
        {
            throw new DomainException(
                "The Plugin registration lock could not be acquired.",
                "PLUGIN_LOCK_UNAVAILABLE");
        }

        try
        {
            var plugin = await _plugins.GetAsync(id, cancellationToken)
                ?? throw new DomainException(
                    $"Plugin '{command.PluginId}' is not registered.",
                    "PLUGIN_NOT_REGISTERED");
            if (plugin.RegistrationIncarnation != command.ExpectedIncarnation)
            {
                throw new DomainException(
                    $"Plugin '{command.PluginId}' incarnation is no longer {command.ExpectedIncarnation}.",
                    "PLUGIN_INCARNATION_CONFLICT");
            }

            if (plugin.RegistrationRevision != command.ExpectedRevision)
            {
                throw new DomainException(
                    $"Plugin '{command.PluginId}' revision is no longer {command.ExpectedRevision}.",
                    "PLUGIN_REVISION_CONFLICT");
            }

            var references = await _references.InspectAsync(id, cancellationToken);
            if (references.Count > 0)
                throw new PluginReferencedException(id, references);

            if (!await _plugins.TryDeleteFencedAsync(
                    id,
                    command.ExpectedIncarnation,
                    command.ExpectedRevision,
                    acquired.Token,
                    cancellationToken))
            {
                throw new DomainException(
                    $"Plugin '{command.PluginId}' revision is no longer {command.ExpectedRevision}.",
                    "PLUGIN_REVISION_CONFLICT");
            }

            await _events.DispatchAsync(new PluginRegistrationRemoved(id), cancellationToken);
            await _events.DispatchAsync(
                new AuditRecorded(
                    command.InitiatedBy,
                    "UnregisterPlugin",
                    "Plugin",
                    id.Value,
                    "Success"),
                cancellationToken);
        }
        finally
        {
            await _fencedLock.ReleaseAsync(resource, acquired.Token, CancellationToken.None);
        }
    }
}

public sealed class ListPluginRegistrationsQueryHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IPluginManifestCatalog _manifests;

    public ListPluginRegistrationsQueryHandler(
        IPluginRepository plugins,
        IPluginManifestCatalog manifests)
    {
        _plugins = plugins;
        _manifests = manifests;
    }

    public async Task<PluginRegistrationListResponse> HandleAsync(
        ListPluginRegistrationsQuery query,
        CancellationToken cancellationToken = default)
    {
        var all = await _plugins.GetAllAsync(cancellationToken);
        var availableIds = (await _manifests.ListAsync(cancellationToken))
            .Where(manifest => !string.IsNullOrWhiteSpace(manifest.Id))
            .Select(manifest => manifest.Id!)
            .ToHashSet(StringComparer.Ordinal);
        var ordered = all
            .OrderBy(plugin => plugin.Id.Value, StringComparer.Ordinal)
            .ToArray();

        return new PluginRegistrationListResponse(
            ordered
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .Select(plugin => RegisterPluginCommandHandler.ToResponse(
                    plugin,
                    availableIds.Contains(plugin.Id.Value) ? "Available" : "Unavailable"))
                .ToArray(),
            ordered.Length,
            query.Page,
            query.PageSize);
    }
}

public sealed class GetPluginRegistrationQueryHandler
{
    private readonly IPluginRepository _plugins;
    private readonly IPluginManifestCatalog _manifests;

    public GetPluginRegistrationQueryHandler(
        IPluginRepository plugins,
        IPluginManifestCatalog manifests)
    {
        _plugins = plugins;
        _manifests = manifests;
    }

    public async Task<PluginRegistrationResponse?> HandleAsync(
        GetPluginRegistrationQuery query,
        CancellationToken cancellationToken = default)
    {
        var plugin = await _plugins.GetAsync(
            DomainPluginId.From(query.PluginId),
            cancellationToken);
        if (plugin is null)
            return null;

        var available = await _manifests.FindAsync(plugin.Id.Value, cancellationToken) is not null;
        return RegisterPluginCommandHandler.ToResponse(
            plugin,
            available ? "Available" : "Unavailable");
    }
}
