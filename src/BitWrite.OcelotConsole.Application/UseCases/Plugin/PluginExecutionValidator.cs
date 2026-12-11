using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Stable diagnostic codes produced while validating one execution plan's order
/// and Manifest <c>Provides</c>/<c>Requires</c> constraints.
/// </summary>
public static class PluginPlanDiagnosticCodes
{
    public const string OrderDuplicate = "PLUGIN_ORDER_DUPLICATE";
    public const string OrderUnknown = "PLUGIN_ORDER_UNKNOWN";
    public const string OrderWrongGroup = "PLUGIN_ORDER_WRONG_GROUP";
    public const string OrderMissingActive = "PLUGIN_ORDER_MISSING_ACTIVE";
    public const string ProviderMissing = "PLUGIN_PROVIDER_MISSING";
    public const string ProviderAmbiguous = "PLUGIN_PROVIDER_AMBIGUOUS";
    public const string ProviderAfterConsumer = "PLUGIN_PROVIDER_AFTER_CONSUMER";
    public const string ProviderSelf = "PLUGIN_PROVIDER_SELF";
}

/// <summary>
/// One validation diagnostic for a plan.
/// </summary>
public sealed record PluginPlanDiagnostic(
    string Code,
    string Message,
    PluginId? PluginId = null);

/// <summary>
/// An active Plugin in one plan, with its declared generic runtime metadata.
/// </summary>
public sealed record PluginPlanEntry(
    PluginId PluginId,
    IReadOnlyList<string> Provides,
    IReadOnlyList<string> Requires);

/// <summary>
/// A Plugin known to the deployment, used to validate order entries.
/// </summary>
public sealed record KnownPlugin(PluginId PluginId, PluginGroup Group);

/// <summary>
/// The result of validating one plan.
/// </summary>
public sealed record PluginPlanValidationResult(
    IReadOnlyList<PluginId> EffectiveOrder,
    IReadOnlyList<PluginPlanDiagnostic> Diagnostics)
{
    public bool IsValid => Diagnostics.Count == 0;
}

/// <summary>
/// Validates the administrator-selected order and Manifest
/// <c>Provides</c>/<c>Requires</c> constraints for one execution plan.
/// </summary>
/// <remarks>
/// <para>
/// A plan is either the single Gateway Plugin section or one Route's
/// ServiceRoute Plugin list. Plans are validated independently: a provider in
/// another section or another Route does not satisfy a requirement.
/// </para>
/// <para>
/// The validator never creates a dependency graph, reorders Plugins, appends
/// missing entries, or derives an order from Plugin ID, package installation
/// order, catalog enumeration, Manifest dependencies, or
/// <c>Provides</c>/<c>Requires</c>. It only checks declarations and the order
/// the administrator selected.
/// </para>
/// </remarks>
public static class PluginExecutionValidator
{
    public static PluginPlanValidationResult Validate(
        PluginGroup section,
        IReadOnlyList<PluginId> configuredOrder,
        IReadOnlyList<PluginPlanEntry> activePlugins,
        IReadOnlyList<KnownPlugin> knownPlugins)
    {
        ArgumentNullException.ThrowIfNull(configuredOrder);
        ArgumentNullException.ThrowIfNull(activePlugins);
        ArgumentNullException.ThrowIfNull(knownPlugins);

        var diagnostics = new List<PluginPlanDiagnostic>();
        var known = knownPlugins
            .Where(plugin => plugin is not null && plugin.PluginId is not null)
            .GroupBy(plugin => plugin.PluginId.Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Group, StringComparer.Ordinal);
        var activeById = activePlugins
            .Where(entry => entry is not null && entry.PluginId is not null)
            .GroupBy(entry => entry.PluginId.Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var filtered = new List<PluginId>();

        foreach (var pluginId in configuredOrder)
        {
            if (pluginId is null)
            {
                continue;
            }

            if (!seen.Add(pluginId.Value))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanDiagnosticCodes.OrderDuplicate,
                    $"Plugin '{pluginId.Value}' appears more than once in the {section} Plugin order.",
                    pluginId));
                continue;
            }

            if (!known.TryGetValue(pluginId.Value, out var group))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanDiagnosticCodes.OrderUnknown,
                    $"Plugin order entry '{pluginId.Value}' is not a registered Plugin.",
                    pluginId));
                continue;
            }

            if (group != section)
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanDiagnosticCodes.OrderWrongGroup,
                    $"Plugin '{pluginId.Value}' belongs to group '{group}' and cannot appear in the {section} Plugin order.",
                    pluginId));
                continue;
            }

            if (activeById.ContainsKey(pluginId.Value))
            {
                filtered.Add(pluginId);
            }
        }

        foreach (var active in activeById.Values)
        {
            if (!seen.Contains(active.PluginId.Value))
            {
                diagnostics.Add(new PluginPlanDiagnostic(
                    PluginPlanDiagnosticCodes.OrderMissingActive,
                    $"Active Plugin '{active.PluginId.Value}' is missing from the {section} Plugin order.",
                    active.PluginId));
            }
        }

        var ordered = filtered
            .Select(pluginId => activeById[pluginId.Value])
            .ToList();

        ValidateFacts(ordered, diagnostics);

        return new PluginPlanValidationResult(filtered, diagnostics);
    }

    private static void ValidateFacts(
        IReadOnlyList<PluginPlanEntry> ordered,
        List<PluginPlanDiagnostic> diagnostics)
    {
        for (var consumerIndex = 0; consumerIndex < ordered.Count; consumerIndex++)
        {
            var consumer = ordered[consumerIndex];

            foreach (var fact in consumer.Requires ?? [])
            {
                if (string.IsNullOrWhiteSpace(fact))
                {
                    continue;
                }

                var providers = new List<int>();
                for (var index = 0; index < ordered.Count; index++)
                {
                    if ((ordered[index].Provides ?? []).Contains(fact, StringComparer.Ordinal))
                    {
                        providers.Add(index);
                    }
                }

                if (providers.Count == 0)
                {
                    diagnostics.Add(new PluginPlanDiagnostic(
                        PluginPlanDiagnosticCodes.ProviderMissing,
                        $"Plugin '{consumer.PluginId.Value}' requires '{fact}' but no active Plugin in this plan provides it.",
                        consumer.PluginId));
                }
                else if (providers.Count > 1)
                {
                    var names = string.Join(", ", providers.Select(index => ordered[index].PluginId.Value));
                    diagnostics.Add(new PluginPlanDiagnostic(
                        PluginPlanDiagnosticCodes.ProviderAmbiguous,
                        $"Plugin '{consumer.PluginId.Value}' requires '{fact}' but multiple active Plugins in this plan provide it: {names}.",
                        consumer.PluginId));
                }
                else if (providers[0] == consumerIndex)
                {
                    diagnostics.Add(new PluginPlanDiagnostic(
                        PluginPlanDiagnosticCodes.ProviderSelf,
                        $"Plugin '{consumer.PluginId.Value}' requires '{fact}' which it provides itself; a Plugin cannot satisfy its own requirement.",
                        consumer.PluginId));
                }
                else if (providers[0] > consumerIndex)
                {
                    diagnostics.Add(new PluginPlanDiagnostic(
                        PluginPlanDiagnosticCodes.ProviderAfterConsumer,
                        $"Plugin '{consumer.PluginId.Value}' requires '{fact}' but its provider '{ordered[providers[0]].PluginId.Value}' is ordered after it.",
                        consumer.PluginId));
                }
            }
        }
    }
}
