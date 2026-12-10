namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Optional health reporting for a Runtime Plugin.
/// </summary>
/// <remarks>
/// The host may call this concurrently with request processing. Implementations
/// must be thread-safe, must not block, and must not expose secrets or raw
/// configuration values in the report.
/// </remarks>
public interface IRuntimeHealthContributor
{
    /// <summary>
    /// Gets the current Plugin health.
    /// </summary>
    /// <param name="context">The controlled health context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The health report.</returns>
    ValueTask<RuntimeHealthReport> GetHealthAsync(
        RuntimeHealthContext context,
        CancellationToken cancellationToken);
}
