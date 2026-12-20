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
    string? AssemblyPath,
    IReadOnlyList<PluginDiagnostic> Diagnostics);

public sealed record PluginCatalogResponse(
    IReadOnlyList<PluginCatalogEntryResponse> Plugins,
    int TotalCount,
    int Page,
    int PageSize);

public sealed class GetPluginCatalogQueryHandler
{
    private readonly IConfigurationPluginCatalog _catalog;
    private readonly IPluginRepository _registrations;

    public GetPluginCatalogQueryHandler(
        IConfigurationPluginCatalog catalog,
        IPluginRepository registrations)
    {
        _catalog = catalog;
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

        var entries = new List<PluginCatalogEntryResponse>();
        foreach (var entry in _catalog.Discovery.Entries)
        {
            if (state is not null && entry.State != state)
                continue;

            bool? registered = null;
            if (!string.IsNullOrWhiteSpace(entry.PluginId))
            {
                registered = await _registrations.GetAsync(
                    Domain.ValueObjects.Identity.PluginId.From(entry.PluginId),
                    cancellationToken) is not null;
            }

            if (query.Registered is { } required && registered != required)
                continue;

            entries.Add(new PluginCatalogEntryResponse(
                entry.PluginId,
                entry.Manifest,
                entry.State.ToString(),
                registered,
                entry.AssemblyPath,
                entry.Diagnostics));
        }

        var ordered = entries
            .OrderBy(entry => entry.PluginId ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(entry => entry.AssemblyPath ?? string.Empty, StringComparer.Ordinal)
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
    private readonly IPluginRepository _registrations;

    public GetPluginCatalogEntryQueryHandler(
        IConfigurationPluginCatalog catalog,
        IPluginRepository registrations)
    {
        _catalog = catalog;
        _registrations = registrations;
    }

    public async Task<PluginCatalogEntryResponse> HandleAsync(
        GetPluginCatalogEntryQuery query,
        CancellationToken cancellationToken = default)
    {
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
            entry.AssemblyPath,
            entry.Diagnostics);
    }
}
