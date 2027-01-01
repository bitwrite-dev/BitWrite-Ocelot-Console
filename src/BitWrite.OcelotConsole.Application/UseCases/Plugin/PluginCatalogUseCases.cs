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
    private readonly IPluginManifestCatalog _manifests;
    private readonly IPluginRepository _registrations;

    public GetPluginCatalogQueryHandler(
        IPluginManifestCatalog manifests,
        IPluginRepository registrations)
    {
        _manifests = manifests;
        _registrations = registrations;
    }

    public async Task<PluginCatalogResponse> HandleAsync(
        PluginCatalogQuery query,
        CancellationToken cancellationToken = default)
    {
        if (query.Page < 1 || query.PageSize is < 1 or > 100)
            throw new DomainException("Page must be positive and pageSize must be 1-100", "INVALID_PAGINATION");

        if (!string.IsNullOrWhiteSpace(query.State) &&
            !Enum.TryParse<PluginDiscoveryState>(query.State, ignoreCase: true, out var parsedState))
            throw new DomainException($"Unknown discovery state '{query.State}'", "INVALID_DISCOVERY_STATE");

        var manifests = await _manifests.ListAsync(cancellationToken);
        var entries = new List<PluginCatalogEntryResponse>(manifests.Count);
        foreach (var manifest in manifests)
        {
            if (string.IsNullOrWhiteSpace(manifest.Id))
                continue;

            var registered = await _registrations.GetAsync(
                Domain.ValueObjects.Identity.PluginId.From(manifest.Id),
                cancellationToken) is not null;
            entries.Add(new PluginCatalogEntryResponse(
                manifest.Id,
                manifest,
                PluginDiscoveryState.Available.ToString(),
                registered,
                []));
        }

        var ordered = entries
            .Where(entry => string.IsNullOrWhiteSpace(query.State) ||
                string.Equals(entry.DiscoveryState, query.State, StringComparison.OrdinalIgnoreCase))
            .Where(entry => query.Registered is null || entry.Registered == query.Registered)
            .OrderBy(entry => entry.PluginId, StringComparer.Ordinal)
            .ToArray();

        return new PluginCatalogResponse(
            ordered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToArray(),
            ordered.Length,
            query.Page,
            query.PageSize);
    }
}

public sealed class GetPluginCatalogEntryQueryHandler
{
    private readonly IPluginManifestCatalog _manifests;
    private readonly IPluginRepository _registrations;

    public GetPluginCatalogEntryQueryHandler(
        IPluginManifestCatalog manifests,
        IPluginRepository registrations)
    {
        _manifests = manifests;
        _registrations = registrations;
    }

    public async Task<PluginCatalogEntryResponse> HandleAsync(
        GetPluginCatalogEntryQuery query,
        CancellationToken cancellationToken = default)
    {
        var manifest = await _manifests.FindAsync(query.PluginId, cancellationToken);
        if (manifest is null)
            throw new DomainException(
                $"Plugin '{query.PluginId}' is not present in the imported package catalog",
                "PLUGIN_NOT_DISCOVERED");

        var registered = await _registrations.GetAsync(
            Domain.ValueObjects.Identity.PluginId.From(query.PluginId),
            cancellationToken) is not null;

        return new PluginCatalogEntryResponse(
            manifest.Id,
            manifest,
            PluginDiscoveryState.Available.ToString(),
            registered,
            []);
    }
}
