namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A Runtime Capability health report.
/// </summary>
/// <remarks>
/// Reports must not contain secrets or raw configuration values. Use
/// <see cref="Description"/> for an operator-safe summary and
/// <see cref="Data"/> only for non-sensitive status fields.
/// </remarks>
public sealed record RuntimeHealthReport
{
    /// <summary>
    /// A healthy report with no additional data.
    /// </summary>
    public static RuntimeHealthReport Healthy { get; } = new(RuntimeHealthStatus.Healthy);

    /// <summary>
    /// A degraded report with no additional data.
    /// </summary>
    public static RuntimeHealthReport Degraded { get; } = new(RuntimeHealthStatus.Degraded);

    /// <summary>
    /// An unhealthy report with no additional data.
    /// </summary>
    public static RuntimeHealthReport Unhealthy { get; } = new(RuntimeHealthStatus.Unhealthy);

    /// <summary>
    /// Initializes a health report.
    /// </summary>
    /// <param name="status">The health status.</param>
    /// <param name="description">An optional operator-safe summary.</param>
    /// <param name="data">Optional non-sensitive status fields.</param>
    /// <exception cref="ArgumentException"><paramref name="status"/> is not defined.</exception>
    public RuntimeHealthReport(
        RuntimeHealthStatus status,
        string? description = null,
        IReadOnlyDictionary<string, string>? data = null)
    {
        if (!Enum.IsDefined(typeof(RuntimeHealthStatus), status))
        {
            throw new ArgumentException("A supported health status is required.", nameof(status));
        }

        Status = status;
        Description = description;
        Data = data is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : new Dictionary<string, string>(data, StringComparer.Ordinal);
    }

    /// <summary>
    /// The health status.
    /// </summary>
    public RuntimeHealthStatus Status { get; }

    /// <summary>
    /// An optional operator-safe summary.
    /// </summary>
    public string? Description { get; }

    /// <summary>
    /// Optional non-sensitive status fields.
    /// </summary>
    public IReadOnlyDictionary<string, string> Data { get; }
}
