using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public sealed record PluginCatalogQuery(
    int Page = 1,
    int PageSize = 20,
    string? State = null,
    bool? Registered = null);

public sealed record GetPluginCatalogEntryQuery(string PluginId);

public sealed record PluginCatalogEntryResponse(
    string? PluginId,
    PluginManifest? Manifest,
    string DiscoveryState,
    bool? Registered,
    IReadOnlyList<PluginDiagnostic> Diagnostics);

public sealed record PluginCatalogResponse(
    IReadOnlyList<PluginCatalogEntryResponse> Plugins,
    int TotalCount,
    int Page,
    int PageSize);

public sealed class GetPluginCatalogQueryHandler
{
    private readonly IConfigurationPluginCatalog _catalog;
    private readonly IPluginManifestCatalog _manifests;
    private readonly IPluginRepository _registrations;

    public GetPluginCatalogQueryHandler(
        IConfigurationPluginCatalog catalog,
        IPluginManifestCatalog manifests,
        IPluginRepository registrations)
    {
        _catalog = catalog;
        _manifests = manifests;
        _registrations = registrations;
    }

    public async Task<PluginCatalogResponse> HandleAsync(
        PluginCatalogQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100)
            throw new DomainException("Page must be positive and pageSize must be 1-100", "INVALID_PAGINATION");

        PluginDiscoveryState? state = null;
        if (!string.IsNullOrWhiteSpace(query.State))
        {
            if (!Enum.TryParse<PluginDiscoveryState>(query.State, ignoreCase: true, out var parsed))
                throw new DomainException($"Unknown discovery state '{query.State}'", "INVALID_DISCOVERY_STATE");
            state = parsed;
        }

        var entriesById = new Dictionary<string, PluginCatalogEntryResponse>(StringComparer.Ordinal);
        foreach (var entry in _catalog.Discovery.Entries)
        {
            bool? registered = null;
            if (!string.IsNullOrWhiteSpace(entry.PluginId))
            {
                registered = await _registrations.GetAsync(
                    Domain.ValueObjects.Identity.PluginId.From(entry.PluginId),
                    cancellationToken) is not null;
            }

            if (entry.PluginId is { Length: > 0 } pluginId)
            {
                entriesById[pluginId] = new PluginCatalogEntryResponse(
                    pluginId,
                    entry.Manifest,
                    entry.State.ToString(),
                    registered,
                    entry.Diagnostics);
            }
        }

        foreach (var manifest in await _manifests.ListAsync(cancellationToken))
        {
            if (string.IsNullOrWhiteSpace(manifest.Id))
                continue;

            var registered = await _registrations.GetAsync(
                Domain.ValueObjects.Identity.PluginId.From(manifest.Id),
                cancellationToken) is not null;
            entriesById[manifest.Id] = new PluginCatalogEntryResponse(
                manifest.Id,
                manifest,
                PluginDiscoveryState.Available.ToString(),
                registered,
                []);
        }

        var entries = entriesById.Values
            .Where(entry => state is null ||
                string.Equals(entry.DiscoveryState, state.Value.ToString(), StringComparison.Ordinal))
            .Where(entry => query.Registered is null || entry.Registered == query.Registered)
            .ToList();

        var ordered = entries
            .OrderBy(entry => entry.PluginId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(entry => entry.DiscoveryState, StringComparer.Ordinal)
            .ToArray();

        return new PluginCatalogResponse(
            ordered
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToArray(),
            ordered.Length,
            query.Page,
            query.PageSize);
    }
}

public sealed class GetPluginCatalogEntryQueryHandler
{
    private readonly IConfigurationPluginCatalog _catalog;
    private readonly IPluginManifestCatalog _manifests;
    private readonly IPluginRepository _registrations;

    public GetPluginCatalogEntryQueryHandler(
        IConfigurationPluginCatalog catalog,
        IPluginManifestCatalog manifests,
        IPluginRepository registrations)
    {
        _catalog = catalog;
        _manifests = manifests;
        _registrations = registrations;
    }

    public async Task<PluginCatalogEntryResponse> HandleAsync(
        GetPluginCatalogEntryQuery query,
        CancellationToken cancellationToken = default)
    {
        var manifest = await _manifests.FindAsync(query.PluginId, cancellationToken);
        if (manifest is not null)
        {
            var registeredPackage = await _registrations.GetAsync(
                Domain.ValueObjects.Identity.PluginId.From(query.PluginId),
                cancellationToken) is not null;
            return new PluginCatalogEntryResponse(
                manifest.Id,
                manifest,
                PluginDiscoveryState.Available.ToString(),
                registeredPackage,
                []);
        }

        var entry = _catalog.Discovery.Entries.FirstOrDefault(candidate =>
            string.Equals(candidate.PluginId, query.PluginId, StringComparison.Ordinal));

        if (entry is null)
            throw new DomainException(
                $"Plugin '{query.PluginId}' is not discovered",
                "PLUGIN_NOT_DISCOVERED");

        var registered = await _registrations.GetAsync(
            Domain.ValueObjects.Identity.PluginId.From(query.PluginId),
            cancellationToken) is not null;

        return new PluginCatalogEntryResponse(
            entry.PluginId,
            entry.Manifest,
            entry.State.ToString(),
            registered,
            entry.Diagnostics);
    }
}
