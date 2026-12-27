using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Domain.Aggregates.Plugin;

/// <summary>
/// The activation state of a Plugin at one scope.
/// </summary>
/// <remarks>
/// Activation is independent of Configuration and of reference availability
/// (<c>PluginBinding.Required</c>). <see cref="Inherit"/> means the scope makes
/// no explicit decision and the nearest applicable parent decision applies.
/// </remarks>
public enum PluginActivation
{
    /// <summary>The scope has no explicit decision; the parent decision applies.</summary>
    Inherit = 0,

    /// <summary>The Plugin is enabled at this scope.</summary>
    Enabled = 1,

    /// <summary>The Plugin is disabled at this scope.</summary>
    Disabled = 2,
}

/// <summary>
/// A scope in the approved activation hierarchy.
/// </summary>
/// <remarks>
/// The hierarchy is <c>Gateway → Service → Route</c>. Gateway Plugins
/// use only <c>Gateway</c>; ServiceRoute Plugins use all applicable scopes.
/// <c>Gateway</c> is the Environment-wide activation root, not an
/// individual Gateway Node identity and not Ocelot's <c>GlobalConfiguration</c>.
/// </remarks>
public enum PluginActivationScope
{
    /// <summary>No scope is selected. This is not a valid scope.</summary>
    Unspecified = 0,

    /// <summary>
    /// The Environment-wide root activation scope for the managed Gateway deployment.
    /// Numeric value 1 is reserved for the retired Global scope to preserve stored enum values.
    /// </summary>
    Gateway = 2,

    /// <summary>A Service.</summary>
    Service = 3,

    /// <summary>A Route.</summary>
    Route = 4,
}

/// <summary>
/// An explicit activation decision for one Plugin at one scope.
/// </summary>
public sealed record PluginActivationBinding(PluginId PluginId, PluginActivation Activation);
