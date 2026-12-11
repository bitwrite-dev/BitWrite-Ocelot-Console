using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// Resolves the effective activation state of a Plugin from the approved scope
/// hierarchy.
/// </summary>
/// <remarks>
/// The hierarchy is <c>Global → Gateway</c> for Gateway Plugins and
/// <c>Global → Gateway → Service → Route</c> for ServiceRoute Plugins. The
/// nearest explicit state wins; installation, the Plugin aggregate's
/// <c>IsEnabled</c> flag, and package availability never activate a Plugin.
/// Activation is resolved independently of Configuration and of reference
/// availability (<c>PluginBinding.Required</c>).
/// </remarks>
public static class PluginActivationResolver
{
    /// <summary>
    /// Whether a scope is applicable to a Plugin group.
    /// </summary>
    public static bool IsScopeSupported(PluginGroup group, PluginActivationScope scope) =>
        scope switch
        {
            PluginActivationScope.Global => true,
            PluginActivationScope.Gateway => true,
            PluginActivationScope.Service => group == PluginGroup.ServiceRoute,
            PluginActivationScope.Route => group == PluginGroup.ServiceRoute,
            _ => false,
        };

    /// <summary>
    /// Throws when a binding targets a scope the Plugin group does not support.
    /// </summary>
    public static void EnsureScopeSupported(PluginGroup group, PluginActivationScope scope)
    {
        if (!IsScopeSupported(group, scope))
        {
            throw new DomainException(
                $"Plugin group '{group}' does not support activation scope '{scope}'",
                "UNSUPPORTED_ACTIVATION_SCOPE");
        }
    }

    /// <summary>
    /// Resolves the effective activation state.
    /// </summary>
    /// <param name="group">The Plugin group.</param>
    /// <param name="pluginId">The Plugin identity.</param>
    /// <param name="profile">The Global/Gateway activation profile.</param>
    /// <param name="serviceBindings">The Service bindings, when a Service applies.</param>
    /// <param name="routeBindings">The Route bindings, when a Route applies.</param>
    /// <returns>
    /// The nearest explicit state, or <see cref="PluginActivation.Disabled"/>
    /// when nothing is explicit.
    /// </returns>
    public static PluginActivation Resolve(
        PluginGroup group,
        Domain.ValueObjects.Identity.PluginId pluginId,
        PluginActivationProfile profile,
        IReadOnlyList<PluginBinding>? serviceBindings = null,
        IReadOnlyList<PluginBinding>? routeBindings = null)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(profile);

        if (group == PluginGroup.ServiceRoute)
        {
            var route = Find(routeBindings, pluginId);
            if (route is not null && route.Activation != PluginActivation.Inherit)
            {
                return route.Activation;
            }

            var service = Find(serviceBindings, pluginId);
            if (service is not null && service.Activation != PluginActivation.Inherit)
            {
                return service.Activation;
            }
        }

        var gateway = profile.Find(PluginActivationScope.Gateway, pluginId);
        if (gateway is not null && gateway.Activation != PluginActivation.Inherit)
        {
            return gateway.Activation;
        }

        var global = profile.Find(PluginActivationScope.Global, pluginId);
        if (global is not null && global.Activation != PluginActivation.Inherit)
        {
            return global.Activation;
        }

        return PluginActivation.Disabled;
    }

    private static PluginBinding? Find(
        IReadOnlyList<PluginBinding>? bindings,
        Domain.ValueObjects.Identity.PluginId pluginId) =>
        bindings?.FirstOrDefault(binding =>
            binding is not null &&
            binding.PluginId is not null &&
            string.Equals(binding.PluginId.Value, pluginId.Value, StringComparison.Ordinal));
}
