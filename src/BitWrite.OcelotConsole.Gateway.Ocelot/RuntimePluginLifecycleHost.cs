using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.Extensions.Hosting;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Runs the Runtime Plugin lifecycle as a Gateway host service.
/// </summary>
/// <remarks>
/// The host configures and starts every registered Runtime Capability before
/// the Gateway begins serving traffic and stops started Capabilities in reverse
/// activation order during graceful shutdown, observing the host's cancellation
/// tokens throughout. Registration failures surface as
/// <see cref="RuntimePluginRegistrationException"/> and fail host startup with
/// structured diagnostics.
/// </remarks>
internal sealed class RuntimePluginLifecycleHost : IHostedService
{
    private readonly RuntimePluginLifecycle _lifecycle;

    /// <summary>
    /// Initializes the lifecycle host service.
    /// </summary>
    /// <param name="lifecycle">The Runtime Plugin lifecycle to run.</param>
    /// <exception cref="ArgumentNullException"><paramref name="lifecycle"/> is <see langword="null"/>.</exception>
    public RuntimePluginLifecycleHost(RuntimePluginLifecycle lifecycle)
    {
        ArgumentNullException.ThrowIfNull(lifecycle);
        _lifecycle = lifecycle;
    }

    /// <inheritdoc />
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _lifecycle.ConfigureAsync(cancellationToken).ConfigureAwait(false);
        await _lifecycle.StartAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) =>
        _lifecycle.StopAsync(cancellationToken).AsTask();
}
