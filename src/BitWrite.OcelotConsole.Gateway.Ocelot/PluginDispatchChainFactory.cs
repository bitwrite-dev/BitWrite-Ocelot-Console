using System.Reflection;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Prepares the immutable Plugin dispatch chains of one exact release.
/// </summary>
/// <remarks>
/// <para>
/// Chains are composed from the published Plugin Execution Plan and the
/// owner-tagged registrations, never during request processing. Each chain is
/// owned by the release it was built for, so a release can never execute with
/// another release's chains.
/// </para>
/// <para>
/// Within a stage, host-owned middleware runs first in the Gateway chain, then
/// each Plugin entry in plan order; a Plugin's own middleware follows its
/// intra-Plugin order. Route chains contain only the Route plan's Plugins.
/// </para>
/// </remarks>
public sealed class PluginDispatchChainFactory
{
    /// <summary>Item holding the Ocelot continuation for the current stage.</summary>
    internal static readonly object ContinuationItem = new();

    /// <summary>Item holding the chain selected for the current Route.</summary>
    internal static readonly object SelectedRouteChainItem = new();

    /// <summary>Item holding the Route.Key selected at PreAuthentication.</summary>
    internal static readonly object SelectedRouteKeyItem = new();

    private readonly IServiceProvider _services;
    private readonly IReadOnlyList<RuntimeMiddlewareRegistration> _registrations;

    /// <summary>
    /// Initializes the factory.
    /// </summary>
    /// <param name="services">
    /// The host service provider. A standalone application builder is created
    /// from it, so chains can be prepared before or after the host pipeline is built.
    /// </param>
    /// <param name="registrations">The owner-tagged Plugin middleware registrations.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public PluginDispatchChainFactory(
        IServiceProvider services,
        IReadOnlyList<RuntimeMiddlewareRegistration> registrations)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(registrations);

        _services = services;
        _registrations = registrations;
    }

    /// <summary>
    /// Builds the complete chains of a release with the host's standard
    /// continuation terminals.
    /// </summary>
    /// <param name="release">The exact release these chains belong to.</param>
    public ReleaseDispatchChains Create(ActiveGatewayRelease release) =>
        Create(release, GatewayTerminal, RouteTerminal);

    /// <summary>
    /// The Gateway chain terminal: continue with the selected Route chain, or
    /// with the Ocelot continuation when no Route chain was selected.
    /// </summary>
    internal static RequestDelegate GatewayTerminal =>
        context =>
        {
            if (context.Items.TryGetValue(SelectedRouteChainItem, out var selected) &&
                selected is RequestDelegate routeChain)
            {
                return routeChain(context);
            }

            return ((Func<Task>)context.Items[ContinuationItem]!)();
        };

    /// <summary>The Route chain terminal: continue with the Ocelot continuation.</summary>
    internal static RequestDelegate RouteTerminal =>
        context => ((Func<Task>)context.Items[ContinuationItem]!)();

    /// <summary>
    /// Builds the complete chains of a release.
    /// </summary>
    /// <param name="release">The exact release these chains belong to.</param>
    /// <param name="gatewayTerminal">Terminal of the Gateway chain.</param>
    /// <param name="routeTerminal">Terminal of each Route chain.</param>
    public ReleaseDispatchChains Create(
        ActiveGatewayRelease release,
        RequestDelegate gatewayTerminal,
        RequestDelegate routeTerminal)
    {
        ArgumentNullException.ThrowIfNull(release);

        return new ReleaseDispatchChains(
            release,
            CreateStages(release.PluginExecutionPlan, gatewayTerminal, routeTerminal));
    }

    /// <summary>
    /// Builds the per-stage chains of a plan.
    /// </summary>
    public IReadOnlyDictionary<GatewayPipelineStage, ReleaseStageChains> CreateStages(
        PluginExecutionPlan plan,
        RequestDelegate gatewayTerminal,
        RequestDelegate routeTerminal)
    {
        ArgumentNullException.ThrowIfNull(plan);

        var stages = new Dictionary<GatewayPipelineStage, ReleaseStageChains>();

        foreach (var stage in _registrations
                     .Select(registration => registration.Stage)
                     .Distinct()
                     .OrderBy(stage => stage))
        {
            var gateway = BuildChain(
                stage,
                plan.GatewayPlugins,
                includeHostMiddleware: true,
                gatewayTerminal);

            var routes = new Dictionary<string, RequestDelegate>(StringComparer.Ordinal);
            foreach (var route in plan.ServiceRoutePlans)
            {
                routes[route.Key] = BuildChain(
                    stage,
                    route.Value.Plugins,
                    includeHostMiddleware: false,
                    routeTerminal);
            }

            stages[stage] = new ReleaseStageChains(gateway, routes);
        }

        return stages;
    }

    private RequestDelegate BuildChain(
        GatewayPipelineStage stage,
        IReadOnlyList<PluginExecutionEntry> planEntries,
        bool includeHostMiddleware,
        RequestDelegate terminal)
    {
        var branch = new ApplicationBuilder(_services);

        if (includeHostMiddleware)
        {
            foreach (var host in Ordered(_registrations.Where(registration =>
                         registration.Stage == stage && registration.OwnerPluginId is null)))
            {
                branch.UseMiddleware(host.MiddlewareType);
            }
        }

        foreach (var entry in planEntries)
        {
            var executionContext = new RuntimePluginExecutionContext(entry.PluginId, entry.Configuration);

            foreach (var registration in Ordered(_registrations.Where(registration =>
                         registration.Stage == stage &&
                         registration.OwnerPluginId is not null &&
                         string.Equals(
                             registration.OwnerPluginId.Value,
                             entry.PluginId.Value,
                             StringComparison.Ordinal))))
            {
                if (AcceptsExecutionContext(registration.MiddlewareType))
                {
                    branch.UseMiddleware(registration.MiddlewareType, executionContext);
                }
                else
                {
                    branch.UseMiddleware(registration.MiddlewareType);
                }
            }
        }

        branch.Run(terminal);
        return branch.Build();
    }

    private static IEnumerable<RuntimeMiddlewareRegistration> Ordered(
        IEnumerable<RuntimeMiddlewareRegistration> registrations) =>
        registrations
            .OrderBy(registration => registration.Order)
            .ThenBy(registration => registration.MiddlewareType.FullName, StringComparer.Ordinal)
            .ThenBy(registration => registration.MiddlewareType.AssemblyQualifiedName, StringComparer.Ordinal);

    private static bool AcceptsExecutionContext(Type middlewareType) =>
        middlewareType
            .GetConstructors(BindingFlags.Public | BindingFlags.Instance)
            .Any(constructor => constructor.GetParameters().Any(parameter =>
                parameter.ParameterType == typeof(RuntimePluginExecutionContext)));
}
