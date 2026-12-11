using System.Collections.Immutable;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// One active Plugin in an Execution Plan.
/// </summary>
/// <remarks>
/// The entry identifies the exact Plugin package and carries the effective
/// configuration the Runtime needs. It is immutable: every value is either an
/// immutable SDK value object or <see cref="RuntimeConfiguration"/>, which
/// clones its JSON on parse and never exposes a mutable document.
/// </remarks>
public sealed class PluginExecutionEntry : IEquatable<PluginExecutionEntry>
{
    /// <summary>
    /// Initializes an execution entry.
    /// </summary>
    /// <param name="pluginId">The stable Plugin identity.</param>
    /// <param name="packageVersion">The exact package version.</param>
    /// <param name="contentDigest">The package content digest reference.</param>
    /// <param name="configuration">The effective Plugin configuration.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="contentDigest"/> is empty.</exception>
    public PluginExecutionEntry(
        PluginId pluginId,
        SemanticVersion packageVersion,
        string contentDigest,
        RuntimeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(pluginId);
        ArgumentNullException.ThrowIfNull(packageVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentDigest);
        ArgumentNullException.ThrowIfNull(configuration);

        PluginId = pluginId;
        PackageVersion = packageVersion;
        ContentDigest = contentDigest;
        Configuration = configuration;
    }

    /// <summary>The stable Plugin identity.</summary>
    public PluginId PluginId { get; }

    /// <summary>The exact package version.</summary>
    public SemanticVersion PackageVersion { get; }

    /// <summary>The package content digest reference (for example <c>sha256:…</c>).</summary>
    public string ContentDigest { get; }

    /// <summary>The effective Plugin configuration.</summary>
    public RuntimeConfiguration Configuration { get; }

    /// <inheritdoc />
    /// <remarks>
    /// Configuration equality is defined over its JSON text. <see cref="RuntimeConfiguration"/>
    /// is a record whose <c>JsonElement</c> member does not have semantic value
    /// equality, so comparing it directly would compare parse instances.
    /// </remarks>
    public bool Equals(PluginExecutionEntry? other) =>
        other is not null &&
        string.Equals(PluginId.Value, other.PluginId.Value, StringComparison.Ordinal) &&
        PackageVersion.Equals(other.PackageVersion) &&
        string.Equals(ContentDigest, other.ContentDigest, StringComparison.Ordinal) &&
        string.Equals(Configuration.Json, other.Configuration.Json, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as PluginExecutionEntry);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(
        PluginId.Value,
        PackageVersion,
        ContentDigest,
        Configuration.Json);
}

/// <summary>
/// The independent ServiceRoute Plugin plan for one Ocelot Route.
/// </summary>
/// <remarks>
/// The plan is keyed by the Route's existing <c>Route.Key</c>. An empty plan is
/// valid and means the Route has no active ServiceRoute Plugins; a missing Route
/// entry is invalid and must fail closed at the Runtime.
/// </remarks>
public sealed class ServiceRoutePluginPlan : IEquatable<ServiceRoutePluginPlan>
{
    /// <summary>
    /// Initializes a ServiceRoute plan.
    /// </summary>
    /// <param name="routeKey">The Route.Key this plan applies to.</param>
    /// <param name="plugins">The ordered active ServiceRoute Plugins.</param>
    /// <exception cref="ArgumentNullException"><paramref name="plugins"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException"><paramref name="routeKey"/> is empty.</exception>
    public ServiceRoutePluginPlan(string routeKey, IEnumerable<PluginExecutionEntry> plugins)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(routeKey);
        ArgumentNullException.ThrowIfNull(plugins);

        RouteKey = routeKey;
        Plugins = [.. plugins];
    }

    /// <summary>The Route.Key this plan applies to.</summary>
    public string RouteKey { get; }

    /// <summary>The ordered active ServiceRoute Plugins for the Route.</summary>
    public ImmutableArray<PluginExecutionEntry> Plugins { get; }

    /// <inheritdoc />
    public bool Equals(ServiceRoutePluginPlan? other) =>
        other is not null &&
        string.Equals(RouteKey, other.RouteKey, StringComparison.Ordinal) &&
        Plugins.SequenceEqual(other.Plugins);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ServiceRoutePluginPlan);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(RouteKey, StringComparer.Ordinal);
        foreach (var plugin in Plugins)
        {
            hash.Add(plugin);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// The immutable Gateway-level Plugin Execution Plan.
/// </summary>
/// <remarks>
/// <para>
/// One plan describes the whole managed Gateway deployment: an ordered Gateway
/// Plugin section and a map of independent, fully materialized ServiceRoute
/// plans keyed by <c>Route.Key</c>. Gateway and ServiceRoute sections are
/// independent; no cross-group total order is implied.
/// </para>
/// <para>
/// The plan is deeply immutable and safe for concurrent reads. It is built only
/// through <see cref="Create"/>, which validates its content; an instance that
/// exists is valid. Build diagnostics belong to the Application-side build
/// result, never to a partially valid plan.
/// </para>
/// <para>
/// This contract contains no Ocelot, ASP.NET Core, Domain, or Application types.
/// Its Snapshot serialization is owned by PE-05.01.
/// </para>
/// </remarks>
public sealed class PluginExecutionPlan : IEquatable<PluginExecutionPlan>
{
    /// <summary>The contract version this implementation produces and reads.</summary>
    public const int CurrentContractVersion = 1;

    private PluginExecutionPlan(
        int contractVersion,
        string gatewayDeploymentId,
        ImmutableArray<PluginExecutionEntry> gatewayPlugins,
        ImmutableDictionary<string, ServiceRoutePluginPlan> serviceRoutePlans)
    {
        ContractVersion = contractVersion;
        GatewayDeploymentId = gatewayDeploymentId;
        GatewayPlugins = gatewayPlugins;
        ServiceRoutePlans = serviceRoutePlans;
    }

    /// <summary>The plan contract version.</summary>
    public int ContractVersion { get; }

    /// <summary>The managed Gateway deployment this plan belongs to.</summary>
    public string GatewayDeploymentId { get; }

    /// <summary>The ordered active Gateway Plugins.</summary>
    public ImmutableArray<PluginExecutionEntry> GatewayPlugins { get; }

    /// <summary>
    /// The independent ServiceRoute plans, keyed ordinally by <c>Route.Key</c>.
    /// </summary>
    public ImmutableDictionary<string, ServiceRoutePluginPlan> ServiceRoutePlans { get; }

    /// <summary>
    /// Creates a validated plan.
    /// </summary>
    /// <exception cref="ArgumentNullException">A required argument is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The contract version is unsupported.</exception>
    /// <exception cref="ArgumentException">
    /// The deployment id is empty, a Route key is empty or duplicated, a plan's
    /// Route key disagrees with its map key, or a section contains a duplicate Plugin.
    /// </exception>
    public static PluginExecutionPlan Create(
        int contractVersion,
        string gatewayDeploymentId,
        IEnumerable<PluginExecutionEntry> gatewayPlugins,
        IEnumerable<ServiceRoutePluginPlan> serviceRoutePlans)
    {
        ArgumentNullException.ThrowIfNull(gatewayPlugins);
        ArgumentNullException.ThrowIfNull(serviceRoutePlans);
        ArgumentException.ThrowIfNullOrWhiteSpace(gatewayDeploymentId);

        if (contractVersion != CurrentContractVersion)
        {
            throw new ArgumentOutOfRangeException(
                nameof(contractVersion),
                contractVersion,
                $"Only contract version {CurrentContractVersion} is supported.");
        }

        var gateway = ImmutableArray.CreateBuilder<PluginExecutionEntry>();
        var seenGateway = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in gatewayPlugins)
        {
            if (entry is null)
            {
                throw new ArgumentException("A Gateway Plugin entry cannot be null.", nameof(gatewayPlugins));
            }

            if (!seenGateway.Add(entry.PluginId.Value))
            {
                throw new ArgumentException(
                    $"Gateway Plugin '{entry.PluginId.Value}' appears more than once in the plan.",
                    nameof(gatewayPlugins));
            }

            gateway.Add(entry);
        }

        var plans = ImmutableDictionary.CreateBuilder<string, ServiceRoutePluginPlan>(StringComparer.Ordinal);
        foreach (var plan in serviceRoutePlans)
        {
            if (plan is null)
            {
                throw new ArgumentException("A ServiceRoute plan cannot be null.", nameof(serviceRoutePlans));
            }

            if (!string.Equals(plan.RouteKey, plan.RouteKey.Trim(), StringComparison.Ordinal))
            {
                throw new ArgumentException(
                    $"Route key '{plan.RouteKey}' must be normalized (no surrounding whitespace).",
                    nameof(serviceRoutePlans));
            }

            if (plans.ContainsKey(plan.RouteKey))
            {
                throw new ArgumentException(
                    $"Route key '{plan.RouteKey}' has more than one execution plan.",
                    nameof(serviceRoutePlans));
            }

            var seenRoute = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in plan.Plugins)
            {
                if (!seenRoute.Add(entry.PluginId.Value))
                {
                    throw new ArgumentException(
                        $"Plugin '{entry.PluginId.Value}' appears more than once in the plan for Route '{plan.RouteKey}'.",
                        nameof(serviceRoutePlans));
                }
            }

            plans.Add(plan.RouteKey, plan);
        }

        return new PluginExecutionPlan(
            contractVersion,
            gatewayDeploymentId,
            gateway.ToImmutable(),
            plans.ToImmutable());
    }

    /// <inheritdoc />
    public bool Equals(PluginExecutionPlan? other) =>
        other is not null &&
        ContractVersion == other.ContractVersion &&
        string.Equals(GatewayDeploymentId, other.GatewayDeploymentId, StringComparison.Ordinal) &&
        GatewayPlugins.SequenceEqual(other.GatewayPlugins) &&
        ServiceRoutePlans.Count == other.ServiceRoutePlans.Count &&
        ServiceRoutePlans.All(pair =>
            other.ServiceRoutePlans.TryGetValue(pair.Key, out var plan) && plan.Equals(pair.Value));

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as PluginExecutionPlan);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(ContractVersion);
        hash.Add(GatewayDeploymentId, StringComparer.Ordinal);
        foreach (var plugin in GatewayPlugins)
        {
            hash.Add(plugin);
        }

        foreach (var pair in ServiceRoutePlans.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            hash.Add(pair.Key, StringComparer.Ordinal);
            hash.Add(pair.Value);
        }

        return hash.ToHashCode();
    }
}
