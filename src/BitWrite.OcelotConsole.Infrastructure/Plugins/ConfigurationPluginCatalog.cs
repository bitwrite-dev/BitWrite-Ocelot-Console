using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;
using Microsoft.Extensions.Logging;

namespace BitWrite.OcelotConsole.Infrastructure.Plugins;

public sealed class ConfigurationPluginCatalog : IConfigurationPluginCatalog
{
    private readonly Dictionary<string, IConfigurationPlugin> _plugins;
    private readonly IReadOnlyList<PluginManifest> _manifests;
    private readonly PluginDiscoveryResult _discovery;

    public ConfigurationPluginCatalog(
        IEnumerable<IConfigurationPlugin> plugins,
        ILogger<ConfigurationPluginCatalog>? logger = null)
        : this(
            plugins.Select(plugin => new DiscoveredConfigurationPlugin(
                plugin,
                null,
                Array.Empty<PluginDiagnostic>())),
            Array.Empty<PluginDiagnostic>(),
            logger)
    {
    }

    public ConfigurationPluginCatalog(
        ConfigurationPluginDiscovery discovery,
        ILogger<ConfigurationPluginCatalog>? logger = null)
        : this(discovery.Plugins, discovery.Diagnostics, logger)
    {
    }

    public ConfigurationPluginCatalog(
        IEnumerable<DiscoveredConfigurationPlugin> discovered,
        IReadOnlyList<PluginDiagnostic> discoveryDiagnostics,
        ILogger<ConfigurationPluginCatalog>? logger = null)
    {
        _plugins = new Dictionary<string, IConfigurationPlugin>(StringComparer.Ordinal);

        var entries = new List<PluginDiscoveryEntry>();
        var accepted = new List<AcceptedPlugin>();
        var pluginIds = new Dictionary<string, string>(StringComparer.Ordinal);
        var capabilityIds = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var candidate in discovered
            .OrderBy(plugin => plugin.AssemblyPath ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(plugin => plugin.Plugin?.GetType().FullName ?? string.Empty, StringComparer.Ordinal))
        {
            if (candidate.Plugin is null)
            {
                entries.Add(new PluginDiscoveryEntry(
                    null,
                    candidate.AssemblyPath,
                    PluginDiscoveryState.LoadFailed,
                    candidate.Diagnostics));
                continue;
            }

            var validation = PluginManifestValidator.Validate(candidate.Plugin.Manifest);
            if (!validation.IsValid)
            {
                entries.Add(new PluginDiscoveryEntry(
                    candidate.Plugin.Manifest,
                    candidate.AssemblyPath,
                    PluginDiscoveryState.Rejected,
                    validation.Diagnostics));
                continue;
            }

            var manifest = candidate.Plugin.Manifest;
            var pluginId = manifest.Id!;

            if (pluginIds.TryGetValue(pluginId, out var existingAssembly))
            {
                entries.Add(new PluginDiscoveryEntry(
                    manifest,
                    candidate.AssemblyPath,
                    PluginDiscoveryState.Rejected,
                    new[]
                    {
                        new PluginDiagnostic(
                            PluginDiscoveryDiagnosticCodes.DuplicatePluginId,
                            DiagnosticSeverity.Error,
                            DiagnosticStage.Discovery,
                            $"Plugin ID '{pluginId}' is already declared by '{existingAssembly}'.",
                            PluginId.Create(pluginId),
                            path: "id")
                    }));
                continue;
            }

            var duplicateCapability = FindDuplicateCapability(manifest, capabilityIds);
            if (duplicateCapability is not null)
            {
                entries.Add(new PluginDiscoveryEntry(
                    manifest,
                    candidate.AssemblyPath,
                    PluginDiscoveryState.Rejected,
                    new[] { duplicateCapability }));
                continue;
            }

            pluginIds[pluginId] = candidate.AssemblyPath ?? string.Empty;
            foreach (var capability in manifest.Capabilities ?? Array.Empty<PluginCapabilityDescriptor>())
            {
                if (capability.Id is not null)
                {
                    capabilityIds[capability.Id] = pluginId;
                }
            }

            accepted.Add(new AcceptedPlugin(
                candidate.Plugin,
                manifest,
                candidate.AssemblyPath,
                candidate.Diagnostics));
        }

        accepted = RejectUnavailableDependencies(accepted, entries);

        var availableIds = accepted
            .Select(plugin => plugin.Manifest.Id!)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var plugin in accepted)
        {
            var diagnostics = plugin.DiscoveryDiagnostics
                .Concat(CreateOptionalDependencyWarnings(plugin.Manifest, availableIds))
                .ToArray();

            entries.Add(new PluginDiscoveryEntry(
                plugin.Manifest,
                plugin.AssemblyPath,
                PluginDiscoveryState.Available,
                diagnostics));

            _plugins[plugin.Manifest.Id!] = plugin.Plugin;
        }

        _manifests = _plugins.Values
            .Select(plugin => plugin.Manifest)
            .OrderBy(manifest => manifest.Id, StringComparer.Ordinal)
            .ToArray();

        _discovery = new PluginDiscoveryResult(
            entries
                .OrderBy(entry => entry.PluginId ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(entry => entry.AssemblyPath ?? string.Empty, StringComparer.Ordinal)
                .ThenBy(entry => entry.State)
                .ToArray(),
            discoveryDiagnostics);

        LogDiscovery(logger);
    }

    public IReadOnlyList<PluginManifest> Manifests => _manifests;

    public PluginDiscoveryResult Discovery => _discovery;

    public IConfigurationPlugin? Find(string pluginId) =>
        _plugins.TryGetValue(pluginId, out var plugin) ? plugin : null;

    public static ConfigurationPluginCatalog FromDirectory(
        string directory,
        string contentRoot,
        ILogger<ConfigurationPluginCatalog>? logger = null)
    {
        var resolved = Path.IsPathRooted(directory)
            ? directory
            : Path.Combine(contentRoot, directory);

        var discovery = new ConfigurationPluginAssemblyLoader().DiscoverFromDirectory(resolved);
        return new ConfigurationPluginCatalog(discovery, logger);
    }

    private static List<AcceptedPlugin> RejectUnavailableDependencies(
        List<AcceptedPlugin> accepted,
        List<PluginDiscoveryEntry> entries)
    {
        while (true)
        {
            var availableIds = accepted
                .Select(plugin => plugin.Manifest.Id!)
                .ToHashSet(StringComparer.Ordinal);

            var next = new List<AcceptedPlugin>();
            var removed = false;

            foreach (var plugin in accepted)
            {
                var missing = CreateMissingRequiredDependencies(plugin.Manifest, availableIds);
                if (missing.Count == 0)
                {
                    next.Add(plugin);
                    continue;
                }

                removed = true;
                entries.Add(new PluginDiscoveryEntry(
                    plugin.Manifest,
                    plugin.AssemblyPath,
                    PluginDiscoveryState.Rejected,
                    missing));
            }

            accepted = next;
            if (!removed)
            {
                return accepted;
            }
        }
    }

    private static IReadOnlyList<PluginDiagnostic> CreateMissingRequiredDependencies(
        PluginManifest manifest,
        IReadOnlySet<string> availableIds)
    {
        var diagnostics = new List<PluginDiagnostic>();
        var dependencies = manifest.Dependencies ?? Array.Empty<PluginDependency>();

        for (var index = 0; index < dependencies.Count; index++)
        {
            var dependency = dependencies[index];
            if (dependency.IsOptional ||
                string.IsNullOrWhiteSpace(dependency.PluginId) ||
                availableIds.Contains(dependency.PluginId))
            {
                continue;
            }

            diagnostics.Add(new PluginDiagnostic(
                PluginDiscoveryDiagnosticCodes.RequiredDependencyMissing,
                DiagnosticSeverity.Error,
                DiagnosticStage.Discovery,
                $"Required Plugin dependency '{dependency.PluginId}' is not available.",
                PluginId.Create(manifest.Id!),
                path: $"dependencies[{index}].pluginId"));
        }

        return diagnostics;
    }

    private static IReadOnlyList<PluginDiagnostic> CreateOptionalDependencyWarnings(
        PluginManifest manifest,
        IReadOnlySet<string> availableIds)
    {
        var diagnostics = new List<PluginDiagnostic>();
        var dependencies = manifest.Dependencies ?? Array.Empty<PluginDependency>();

        for (var index = 0; index < dependencies.Count; index++)
        {
            var dependency = dependencies[index];
            if (!dependency.IsOptional ||
                string.IsNullOrWhiteSpace(dependency.PluginId) ||
                availableIds.Contains(dependency.PluginId))
            {
                continue;
            }

            diagnostics.Add(new PluginDiagnostic(
                PluginDiscoveryDiagnosticCodes.OptionalDependencyMissing,
                DiagnosticSeverity.Warning,
                DiagnosticStage.Discovery,
                $"Optional Plugin dependency '{dependency.PluginId}' is not available.",
                PluginId.Create(manifest.Id!),
                path: $"dependencies[{index}].pluginId"));
        }

        return diagnostics;
    }

    private static PluginDiagnostic? FindDuplicateCapability(
        PluginManifest manifest,
        IReadOnlyDictionary<string, string> capabilityIds)
    {
        foreach (var capability in manifest.Capabilities ?? Array.Empty<PluginCapabilityDescriptor>())
        {
            if (capability.Id is null ||
                !capabilityIds.TryGetValue(capability.Id, out var existingPluginId))
            {
                continue;
            }

            return new PluginDiagnostic(
                PluginDiscoveryDiagnosticCodes.DuplicateCapabilityId,
                DiagnosticSeverity.Error,
                DiagnosticStage.Discovery,
                $"Capability ID '{capability.Id}' is already declared by Plugin '{existingPluginId}'.",
                PluginId.Create(manifest.Id!),
                CapabilityId.Create(capability.Id),
                "capabilities");
        }

        return null;
    }

    private void LogDiscovery(ILogger<ConfigurationPluginCatalog>? logger)
    {
        if (logger is null)
        {
            return;
        }

        foreach (var diagnostic in _discovery.Diagnostics)
        {
            Log(logger, diagnostic);
        }

        foreach (var entry in _discovery.Entries)
        {
            foreach (var diagnostic in entry.Diagnostics)
            {
                Log(logger, diagnostic);
            }
        }

        logger.LogInformation(
            "Configuration plugin discovery completed: {Available} available, {Rejected} rejected, {LoadFailed} load failures.",
            _discovery.Available.Count,
            _discovery.Rejected.Count,
            _discovery.LoadFailed.Count);
    }

    private static void Log(ILogger logger, PluginDiagnostic diagnostic)
    {
        var level = diagnostic.Severity switch
        {
            DiagnosticSeverity.Error => LogLevel.Error,
            DiagnosticSeverity.Warning => LogLevel.Warning,
            _ => LogLevel.Information
        };

        logger.Log(level, "{Code}: {Message}", diagnostic.Code, diagnostic.Message);
    }

    private sealed record AcceptedPlugin(
        IConfigurationPlugin Plugin,
        PluginManifest Manifest,
        string? AssemblyPath,
        IReadOnlyList<PluginDiagnostic> DiscoveryDiagnostics);
}
