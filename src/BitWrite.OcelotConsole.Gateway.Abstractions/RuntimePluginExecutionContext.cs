using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// The immutable context supplied to one Plugin's Runtime components for one
/// execution chain.
/// </summary>
/// <remarks>
/// <para>
/// A chain belongs to exactly one Plugin and one plan entry: the Gateway entry
/// for Gateway-scope middleware, or one Route plan entry for ServiceRoute
/// middleware. The context carries that entry's effective
/// <see cref="RuntimeConfiguration"/> so middleware construction can capture it
/// without reading shared mutable state.
/// </para>
/// <para>
/// Route-specific configuration must never be passed through
/// <c>RequestServices</c>, a scoped service, <c>AsyncLocal</c>, or singleton
/// state: Ocelot Aggregate branches can share <c>RequestServices</c>.
/// </para>
/// </remarks>
public sealed record RuntimePluginExecutionContext
{
    /// <summary>
    /// Initializes an execution context.
    /// </summary>
    /// <param name="pluginId">The owning Plugin identity.</param>
    /// <param name="configuration">The effective configuration of the plan entry.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public RuntimePluginExecutionContext(
        PluginId pluginId,
        RuntimeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(configuration);

        PluginId = pluginId;
        Configuration = configuration;
    }

    /// <summary>The owning Plugin identity.</summary>
    public PluginId PluginId { get; }

    /// <summary>The effective configuration of the plan entry.</summary>
    public RuntimeConfiguration Configuration { get; }
}
