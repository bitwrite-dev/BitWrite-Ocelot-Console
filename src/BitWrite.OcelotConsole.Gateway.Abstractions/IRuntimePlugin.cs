using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A Gateway Runtime Plugin.
/// </summary>
/// <remarks>
/// <para>
/// Runtime Plugin packages are referenced by the Gateway application at compile
/// time and registered explicitly by the Gateway owner. The Control Plane does
/// not deploy Runtime assemblies dynamically.
/// </para>
/// <para>
/// The Plugin is the unit of registration. Its Middleware, Handlers, services,
/// clients, and other components are internal implementation details owned by the
/// Plugin and are not independently registered or activated. An implementation
/// may also implement <see cref="IRuntimeLifecycle"/> and
/// <see cref="IRuntimeHealthContributor"/>.
/// </para>
/// <para>
/// Implementations may be invoked concurrently by the host. They should be
/// stateless or thread-safe, and must not perform hidden blocking on async work.
/// </para>
/// </remarks>
public interface IRuntimePlugin
{
    /// <summary>
    /// The Plugin Manifest.
    /// </summary>
    PluginManifest Manifest { get; }

    /// <summary>
    /// Registers the Plugin's supported services and extension points.
    /// </summary>
    /// <param name="context">The controlled registration context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The explicit registration result.</returns>
    ValueTask<RuntimeOperationResult> ConfigureAsync(
        RuntimePluginRegistrationContext context,
        CancellationToken cancellationToken);
}
