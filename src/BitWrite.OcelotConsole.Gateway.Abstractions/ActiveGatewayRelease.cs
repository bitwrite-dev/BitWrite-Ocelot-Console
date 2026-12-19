namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// One complete, verified release active in the Gateway: the Snapshot identity,
/// its Ocelot configuration, and the exact immutable Plugin Execution Plan.
/// </summary>
/// <remarks>
/// This is the unit of publication. The Ocelot configuration and the plan are
/// carried by one object, so a reader can never observe a new plan with the old
/// configuration or the reverse.
/// </remarks>
public sealed class ActiveGatewayRelease : IEquatable<ActiveGatewayRelease>
{
    private ActiveGatewayRelease(
        string snapshotVersion,
        string ocelotConfiguration,
        PluginExecutionPlan pluginExecutionPlan,
        string? environmentId,
        string? publicationId,
        string? snapshotId)
    {
        SnapshotVersion = snapshotVersion;
        OcelotConfiguration = ocelotConfiguration;
        PluginExecutionPlan = pluginExecutionPlan;
        EnvironmentId = environmentId;
        PublicationId = publicationId;
        SnapshotId = snapshotId;
    }

    /// <summary>The Snapshot identity this release was activated from.</summary>
    public string SnapshotVersion { get; }

    /// <summary>The Environment that selected this Release, when known.</summary>
    public string? EnvironmentId { get; }

    /// <summary>The exact Publication identity, when known.</summary>
    public string? PublicationId { get; }

    /// <summary>The exact immutable Snapshot identity, when known.</summary>
    public string? SnapshotId { get; }

    /// <summary>The standard Ocelot configuration.</summary>
    public string OcelotConfiguration { get; }

    /// <summary>The exact verified Plugin Execution Plan.</summary>
    public PluginExecutionPlan PluginExecutionPlan { get; }

    /// <summary>
    /// Creates a release.
    /// </summary>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">An identity or configuration is empty.</exception>
    public static ActiveGatewayRelease Create(
        string snapshotVersion,
        string ocelotConfiguration,
        PluginExecutionPlan pluginExecutionPlan,
        string? environmentId = null,
        string? publicationId = null,
        string? snapshotId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(snapshotVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(ocelotConfiguration);
        ArgumentNullException.ThrowIfNull(pluginExecutionPlan);

        return new ActiveGatewayRelease(
            snapshotVersion,
            ocelotConfiguration,
            pluginExecutionPlan,
            environmentId,
            publicationId,
            snapshotId);
    }

    /// <inheritdoc />
    public bool Equals(ActiveGatewayRelease? other) =>
        other is not null &&
        string.Equals(SnapshotVersion, other.SnapshotVersion, StringComparison.Ordinal) &&
        string.Equals(OcelotConfiguration, other.OcelotConfiguration, StringComparison.Ordinal) &&
        string.Equals(EnvironmentId, other.EnvironmentId, StringComparison.Ordinal) &&
        string.Equals(PublicationId, other.PublicationId, StringComparison.Ordinal) &&
        string.Equals(SnapshotId, other.SnapshotId, StringComparison.Ordinal) &&
        PluginExecutionPlan.Equals(other.PluginExecutionPlan);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ActiveGatewayRelease);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        SnapshotVersion,
        OcelotConfiguration,
        PluginExecutionPlan,
        EnvironmentId,
        PublicationId,
        SnapshotId);
}

/// <summary>
/// Reads the currently active release.
/// </summary>
public interface IActiveGatewayReleaseProvider
{
    /// <summary>The active release, or <see langword="null"/> when none is active.</summary>
    ActiveGatewayRelease? Current { get; }
}

/// <summary>
/// Publishes a complete release in one atomic transition.
/// </summary>
/// <remarks>
/// Readers observe either the previous complete release or the new complete
/// release. Implementations must not expose partial updates.
/// </remarks>
public interface IActiveGatewayReleasePublisher
{
    /// <summary>
    /// Publishes <paramref name="release"/> atomically.
    /// </summary>
    /// <returns>The previous release, so a failed activation can restore it.</returns>
    ActiveGatewayRelease? Publish(ActiveGatewayRelease release);
}
