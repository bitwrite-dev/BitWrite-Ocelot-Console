using Microsoft.Extensions.Configuration;

namespace ocelot.gateway.node3.Activation;

/// <summary>
/// The Request Gate and its activation policy.
/// </summary>
/// <param name="Gate">The admission gate shared by the middleware and activation.</param>
/// <param name="DrainTimeout">
/// How long activation waits for admitted requests. When it expires, activation
/// aborts, reopens the gate, and keeps the previous release. Long-lived
/// connections (streaming, WebSocket) are not terminated; they can delay
/// activation only up to this bound.
/// </param>
public sealed record RequestGateOptions(RequestGate Gate, TimeSpan DrainTimeout)
{
    /// <summary>Configuration section for the activation policy.</summary>
    public const string SectionName = "Gateway:Activation";

    /// <summary>
    /// Reads the policy from configuration, using the documented defaults:
    /// queue capacity 100, wait timeout 30 s, drain timeout 60 s.
    /// </summary>
    public static RequestGateOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var capacity = configuration.GetValue($"{SectionName}:QueueCapacity", RequestGate.DefaultCapacity);
        var waitTimeout = configuration.GetValue(
            $"{SectionName}:WaitTimeoutSeconds",
            (int)RequestGate.DefaultWaitTimeout.TotalSeconds);
        var drainTimeout = configuration.GetValue(
            $"{SectionName}:DrainTimeoutSeconds",
            (int)RequestGate.DefaultDrainTimeout.TotalSeconds);

        return new RequestGateOptions(
            new RequestGate(capacity, TimeSpan.FromSeconds(waitTimeout)),
            TimeSpan.FromSeconds(drainTimeout));
    }
}
