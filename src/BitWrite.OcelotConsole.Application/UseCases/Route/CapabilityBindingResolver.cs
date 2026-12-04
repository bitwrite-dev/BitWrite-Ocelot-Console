using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Plugin.Configuration;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.UseCases.Route;

public sealed record ResolvedCapabilityBinding(
    CapabilityBinding Binding,
    DomainPlugin InstalledPlugin,
    IConfigurationPlugin Plugin,
    IConfigurationCapability? Capability);

public sealed record CapabilityBindingResolution(
    IReadOnlyList<ResolvedCapabilityBinding> Resolved,
    IReadOnlyList<RouteValidationError> Errors,
    IReadOnlyList<RouteValidationError> Warnings);

/// <summary>
/// Resolves route capability bindings against the installed Plugin state and the
/// available Plugin catalog.
/// </summary>
/// <remarks>
/// A binding names a capability, not a Plugin. Missing, disabled and unavailable
/// targets are resolved here once so validation and configuration generation
/// cannot disagree about whether a binding is usable.
/// </remarks>
public static class CapabilityBindingResolver
{
    public static CapabilityBindingResolution Resolve(
        IReadOnlyList<CapabilityBinding>? bindings,
        IReadOnlyList<DomainPlugin>? plugins,
        IConfigurationPluginCatalog catalog)
    {
        var resolved = new List<ResolvedCapabilityBinding>();
        var errors = new List<RouteValidationError>();
        var warnings = new List<RouteValidationError>();

        if (bindings is null || bindings.Count == 0)
        {
            return new CapabilityBindingResolution(resolved, errors, warnings);
        }

        var installedPlugins = plugins ?? Array.Empty<DomainPlugin>();
        var manifests = catalog.Manifests;

        for (var index = 0; index < bindings.Count; index++)
        {
            var binding = bindings[index];
            var field = $"capabilityBindings[{index}]";
            var capabilityId = binding.CapabilityId.Value;

            var installedCandidates = installedPlugins
                .Where(plugin => plugin.Capabilities.Any(capability =>
                    string.Equals(capability.Key, capabilityId, StringComparison.Ordinal)))
                .ToList();

            if (installedCandidates.Count == 0)
            {
                var declared = manifests.Any(manifest => manifest.Capabilities?.Any(capability =>
                    string.Equals(capability.Id, capabilityId, StringComparison.Ordinal)) == true);

                if (!declared)
                {
                    errors.Add(Unknown(field, capabilityId));
                }
                else if (binding.Required)
                {
                    errors.Add(RequiredMissing(field, capabilityId));
                }
                else
                {
                    warnings.Add(OptionalMissing(field, capabilityId));
                }

                continue;
            }

            if (installedCandidates.Count > 1)
            {
                errors.Add(new RouteValidationError(
                    field,
                    "CAPABILITY_BINDING_AMBIGUOUS",
                    $"Capability '{capabilityId}' is provided by more than one installed Plugin."));
                continue;
            }

            var installed = installedCandidates[0];
            var manifest = manifests.FirstOrDefault(candidate =>
                string.Equals(candidate.Id, installed.Id.Value, StringComparison.Ordinal));

            var declaredByManifest = manifest?.Capabilities?.Any(capability =>
                string.Equals(capability.Id, capabilityId, StringComparison.Ordinal)) == true;

            if (!declaredByManifest)
            {
                errors.Add(Unknown(field, capabilityId));
                continue;
            }

            if (!installed.IsEnabled)
            {
                if (binding.Required)
                {
                    errors.Add(new RouteValidationError(
                        field,
                        "CAPABILITY_BINDING_REQUIRED_DISABLED",
                        $"Required capability '{capabilityId}' is provided by Plugin '{installed.Id.Value}', but the Plugin is disabled."));
                }
                else
                {
                    warnings.Add(new RouteValidationError(
                        field,
                        "CAPABILITY_BINDING_OPTIONAL_DISABLED",
                        $"Optional capability '{capabilityId}' is provided by disabled Plugin '{installed.Id.Value}'; the binding will be omitted."));
                }

                continue;
            }

            var implementation = catalog.Find(installed.Id.Value);
            if (implementation is null)
            {
                if (binding.Required)
                {
                    errors.Add(new RouteValidationError(
                        field,
                        "CAPABILITY_BINDING_REQUIRED_UNAVAILABLE",
                        $"Required capability '{capabilityId}' is declared by Plugin '{installed.Id.Value}', but the Plugin is not available on this host."));
                }
                else
                {
                    warnings.Add(new RouteValidationError(
                        field,
                        "CAPABILITY_BINDING_OPTIONAL_UNAVAILABLE",
                        $"Optional capability '{capabilityId}' is declared by Plugin '{installed.Id.Value}', but the Plugin is not available on this host; the binding will be omitted."));
                }

                continue;
            }

            var configurationCapability = implementation.ConfigurationCapabilities
                .FirstOrDefault(capability =>
                    string.Equals(capability.Id.Value, capabilityId, StringComparison.Ordinal));

            resolved.Add(new ResolvedCapabilityBinding(
                binding,
                installed,
                implementation,
                configurationCapability));
        }

        return new CapabilityBindingResolution(resolved, errors, warnings);
    }

    private static RouteValidationError Unknown(string field, string capabilityId) =>
        new(
            field,
            "CAPABILITY_BINDING_UNKNOWN",
            $"Capability '{capabilityId}' is not declared by any available Plugin.");

    private static RouteValidationError RequiredMissing(string field, string capabilityId) =>
        new(
            field,
            "CAPABILITY_BINDING_REQUIRED_MISSING",
            $"Required capability '{capabilityId}' is not installed.");

    private static RouteValidationError OptionalMissing(string field, string capabilityId) =>
        new(
            field,
            "CAPABILITY_BINDING_OPTIONAL_MISSING",
            $"Optional capability '{capabilityId}' is not installed; the binding will be omitted.");
}
