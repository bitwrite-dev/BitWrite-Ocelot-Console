using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.UseCases.Route;

public sealed record ResolvedPluginBinding(
    PluginBinding Binding,
    DomainPlugin InstalledPlugin,
    IConfigurationPlugin Plugin);

public sealed record PluginBindingResolution(
    IReadOnlyList<ResolvedPluginBinding> Resolved,
    IReadOnlyList<RouteValidationError> Errors,
    IReadOnlyList<RouteValidationError> Warnings);

/// <summary>
/// Resolves route Plugin bindings against the installed Plugin state and the
/// available Plugin catalog.
/// </summary>
/// <remarks>
/// A binding names a ServiceRoute Plugin by stable Plugin identity. Missing,
/// disabled, unavailable, and Gateway-group targets are resolved here once so
/// validation and configuration generation cannot disagree about whether a
/// binding is usable.
/// </remarks>
public static class PluginBindingResolver
{
    public static PluginBindingResolution Resolve(
        IReadOnlyList<PluginBinding>? bindings,
        IReadOnlyList<DomainPlugin>? plugins,
        IConfigurationPluginCatalog catalog)
    {
        var resolved = new List<ResolvedPluginBinding>();
        var errors = new List<RouteValidationError>();
        var warnings = new List<RouteValidationError>();

        if (bindings is null || bindings.Count == 0)
        {
            return new PluginBindingResolution(resolved, errors, warnings);
        }

        var installedPlugins = plugins ?? Array.Empty<DomainPlugin>();
        var manifests = catalog.Manifests;

        for (var index = 0; index < bindings.Count; index++)
        {
            var binding = bindings[index];
            var field = $"pluginBindings[{index}]";
            var pluginId = binding.PluginId.Value;

            var installed = installedPlugins
                .FirstOrDefault(plugin =>
                    string.Equals(plugin.Id.Value, pluginId, StringComparison.Ordinal));

            var manifest = manifests.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, pluginId, StringComparison.Ordinal));

            if (installed is null)
            {
                if (manifest is null)
                {
                    errors.Add(Unknown(field, pluginId));
                }
                else if (binding.Required)
                {
                    errors.Add(RequiredMissing(field, pluginId));
                }
                else
                {
                    warnings.Add(OptionalMissing(field, pluginId));
                }

                continue;
            }

            if (manifest is null)
            {
                errors.Add(Unknown(field, pluginId));
                continue;
            }

            if (manifest.Group != PluginGroup.ServiceRoute)
            {
                errors.Add(new RouteValidationError(
                    field,
                    "PLUGIN_BINDING_GATEWAY_GROUP",
                    $"Plugin '{pluginId}' is a Gateway Plugin and cannot be bound to a Route; configure it in Gateway settings."));
                continue;
            }

            if (!installed.IsEnabled)
            {
                if (binding.Required)
                {
                    errors.Add(new RouteValidationError(
                        field,
                        "PLUGIN_BINDING_REQUIRED_DISABLED",
                        $"Required Plugin '{pluginId}' is disabled."));
                }
                else
                {
                    warnings.Add(new RouteValidationError(
                        field,
                        "PLUGIN_BINDING_OPTIONAL_DISABLED",
                        $"Optional Plugin '{pluginId}' is disabled; the binding will be omitted."));
                }

                continue;
            }

            var implementation = catalog.Find(pluginId);
            if (implementation is null)
            {
                if (binding.Required)
                {
                    errors.Add(new RouteValidationError(
                        field,
                        "PLUGIN_BINDING_REQUIRED_UNAVAILABLE",
                        $"Required Plugin '{pluginId}' is not available on this host."));
                }
                else
                {
                    warnings.Add(new RouteValidationError(
                        field,
                        "PLUGIN_BINDING_OPTIONAL_UNAVAILABLE",
                        $"Optional Plugin '{pluginId}' is not available on this host; the binding will be omitted."));
                }

                continue;
            }

            resolved.Add(new ResolvedPluginBinding(binding, installed, implementation));
        }

        return new PluginBindingResolution(resolved, errors, warnings);
    }

    private static RouteValidationError Unknown(string field, string pluginId) =>
        new(
            field,
            "PLUGIN_BINDING_UNKNOWN",
            $"Plugin '{pluginId}' is not declared by any available Plugin.");

    private static RouteValidationError RequiredMissing(string field, string pluginId) =>
        new(
            field,
            "PLUGIN_BINDING_REQUIRED_MISSING",
            $"Required Plugin '{pluginId}' is not installed.");

    private static RouteValidationError OptionalMissing(string field, string pluginId) =>
        new(
            field,
            "PLUGIN_BINDING_OPTIONAL_MISSING",
            $"Optional Plugin '{pluginId}' is not installed; the binding will be omitted.");
}
