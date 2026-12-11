using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Ocelot.Configuration.File;
using Ocelot.Middleware;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Composes registered Runtime Plugin middleware into the verified Ocelot
/// 20.0.0 pipeline extension points.
/// </summary>
/// <remarks>
/// <para>
/// Composition consumes the middleware buffered by
/// <see cref="RuntimeExtensionRegistry"/> during the Runtime Plugin
/// configuration phase and maps each <see cref="GatewayPipelineStage"/> to
/// the matching <see cref="OcelotPipelineConfiguration"/> pre-hook. The four
/// supported stages are the hooks verified against Ocelot 20.0.0 by PE-00.03;
/// authentication and authorization override slots, <c>MapWhenOcelotPipeline</c>,
/// and post-<c>UseOcelot</c> middleware are deliberately not composed here.
/// </para>
/// <para>
/// Within a stage, middleware runs in ascending <see
/// cref="RuntimeMiddlewareRegistration.Order"/>, with the middleware type full
/// name (ordinal) and then assembly-qualified name (ordinal) as deterministic
/// tie-breaks. Each stage's chain is built
/// as an ASP.NET Core branch pipeline, so registered middleware follows the
/// conventional middleware contract: a public constructor that accepts the
/// pipeline <see cref="RequestDelegate"/> (plus optional services) and a
/// public instance <c>Invoke</c>/<c>InvokeAsync(HttpContext)</c> method
/// returning <see cref="Task"/>. Middleware may short-circuit; otherwise the
/// chain rejoins the Ocelot pipeline. Composition
/// runs while the host builds its middleware pipeline, after the Runtime
/// Plugin lifecycle has configured the registries, and fails startup with
/// structured diagnostics when a contribution is invalid or conflicting.
/// </para>
/// </remarks>
public static class RuntimePipelineCompositionExtensions
{
    private static readonly object ContinuationKey = new();
    private static readonly object SelectedRouteKeyItem = new();
    private static readonly object SelectedRouteChainItem = new();

    /// <summary>
    /// Installs the Ocelot pipeline with every registered Runtime Plugin
    /// middleware composed into its declared stage.
    /// </summary>
    /// <param name="app">The Gateway host application builder.</param>
    /// <returns>A task that completes when the Ocelot pipeline is installed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="app"/> is <see langword="null"/>.</exception>
    /// <exception cref="InvalidOperationException">
    /// The service collection does not contain a
    /// <see cref="RuntimeExtensionRegistry"/>.
    /// </exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// A registered middleware contribution is invalid, unsupported, or
    /// conflicting, or the pipeline could not be composed.
    /// </exception>
    public static Task UseBitWriteRuntimePipeline(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var registry = app.ApplicationServices.GetRequiredService<RuntimeExtensionRegistry>();
        return app.UseBitWriteRuntimePipeline(registry);
    }

    /// <summary>
    /// Installs the Ocelot pipeline with middleware from
    /// <paramref name="extensions"/> composed into its declared stage.
    /// </summary>
    /// <remarks>
    /// Validation and stage-branch construction run synchronously before the
    /// Ocelot pipeline is installed, so an invalid or conflicting
    /// contribution fails host startup immediately instead of surfacing as an
    /// unobserved task fault.
    /// </remarks>
    /// <param name="app">The Gateway host application builder.</param>
    /// <param name="extensions">The populated Runtime extension registry.</param>
    /// <returns>A task that completes when the Ocelot pipeline is installed.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="app"/> or <paramref name="extensions"/> is
    /// <see langword="null"/>.
    /// </exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// A registered middleware contribution is invalid, unsupported, or
    /// conflicting, or the pipeline could not be composed.
    /// </exception>
    public static Task UseBitWriteRuntimePipeline(
        this IApplicationBuilder app,
        RuntimeExtensionRegistry extensions)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(extensions);

        // Both registrations must be applied before UseOcelot: Ocelot validates
        // route authentication provider keys while creating its internal
        // configuration, and resolves Delegating Handlers from the container.
        // Kept synchronous so invalid contributions fail host startup directly
        // instead of faulting an unobserved task.
        RegisterAuthenticationSchemes(app, extensions.AuthenticationSchemes);
        ValidateDelegatingHandlerOwnership(app, extensions.DelegatingHandlers);
        ValidateDelegatingHandlerRouteSelection(app, extensions.DelegatingHandlers);

        var configuration = new OcelotPipelineConfiguration();
        app.ComposeRuntimePipeline(
            extensions.Middleware,
            configuration,
            app.ApplicationServices);

        return app.UseOcelot(configuration);
    }

    /// <summary>
    /// Validates the buffered middleware registrations and assigns one
    /// composed hook per populated pipeline stage.
    /// </summary>
    /// <param name="builder">The application builder used to create stage branches.</param>
    /// <param name="registrations">The middleware registrations to compose.</param>
    /// <param name="configuration">The Ocelot pipeline configuration to populate.</param>
    /// <param name="services">The host service provider.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// A registration is invalid, unsupported, or conflicting, or a stage
    /// branch could not be built.
    /// </exception>
    internal static void ComposeRuntimePipeline(
        this IApplicationBuilder builder,
        IReadOnlyList<RuntimeMiddlewareRegistration> registrations,
        OcelotPipelineConfiguration configuration,
        IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(registrations);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(services);

        ValidateRegistrations(registrations, services);

        var plan = services.GetService<IPluginExecutionPlanProvider>()?.Current;
        if (plan is not null)
        {
            ComposePlanAwarePipeline(builder, registrations, configuration, services, plan);
            return;
        }

        foreach (var stageGroup in registrations
                     .GroupBy(registration => registration.Stage)
                     .OrderBy(group => group.Key))
        {
            var orderedTypes = stageGroup
                .OrderBy(registration => registration.Order)
                .ThenBy(
                    registration => registration.MiddlewareType.FullName,
                    StringComparer.Ordinal)
                .ThenBy(
                    registration => registration.MiddlewareType.AssemblyQualifiedName,
                    StringComparer.Ordinal)
                .Select(registration => registration.MiddlewareType)
                .ToList();

            AssignStageHook(
                configuration,
                stageGroup.Key,
                BuildStageHook(builder, orderedTypes));
        }
    }

    /// <summary>
    /// Determines whether the host adapter composes the given pipeline stage.
    /// </summary>
    /// <param name="stage">The declared stage.</param>
    /// <returns><see langword="true"/> when the stage maps to a verified hook.</returns>
    internal static bool IsSupportedStage(GatewayPipelineStage stage) =>
        stage is GatewayPipelineStage.PreErrorResponder
            or GatewayPipelineStage.PreAuthentication
            or GatewayPipelineStage.PreAuthorization
            or GatewayPipelineStage.PreQueryStringBuilder;

    private static void ValidateRegistrations(
        IReadOnlyList<RuntimeMiddlewareRegistration> registrations,
        IServiceProvider services)
    {
        var diagnostics = new List<PluginDiagnostic>();
        var seen = new HashSet<(string? Owner, GatewayPipelineStage Stage, Type MiddlewareType)>();

        foreach (var registration in registrations)
        {
            if (!IsSupportedStage(registration.Stage))
            {
                diagnostics.Add(new PluginDiagnostic(
                    PluginDiagnosticCodes.UnsupportedPipelineStage,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    $"Pipeline stage '{registration.Stage}' is not supported by this Gateway host; " +
                    $"middleware type '{registration.MiddlewareType.FullName}' cannot be composed.",
                    path: "Ocelot:Pipeline"));
                continue;
            }

            if (!HasSupportedInvocation(registration.MiddlewareType))
            {
                diagnostics.Add(new PluginDiagnostic(
                    PluginDiagnosticCodes.InvalidPipelineMiddleware,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    $"Middleware type '{registration.MiddlewareType.FullName}' at stage '{registration.Stage}' " +
                    "must expose exactly one public instance 'Invoke' or 'InvokeAsync' method whose " +
                    "first parameter is HttpContext and whose return type is Task.",
                    path: "Ocelot:Pipeline"));
            }
            else if (!HasSupportedConstructor(registration.MiddlewareType))
            {
                diagnostics.Add(new PluginDiagnostic(
                    PluginDiagnosticCodes.InvalidPipelineMiddleware,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    $"Middleware type '{registration.MiddlewareType.FullName}' at stage '{registration.Stage}' " +
                    "must have a public constructor that accepts the pipeline RequestDelegate among its " +
                    "parameters (conventional ASP.NET Core middleware), with any remaining parameters " +
                    "resolvable from the host service provider.",
                    path: "Ocelot:Pipeline"));
            }

            if (!seen.Add((registration.OwnerPluginId?.Value, registration.Stage, registration.MiddlewareType)))
            {
                diagnostics.Add(new PluginDiagnostic(
                    PluginDiagnosticCodes.DuplicatePipelineMiddleware,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    $"Middleware type '{registration.MiddlewareType.FullName}' is declared more than once " +
                    $"at pipeline stage '{registration.Stage}'; each middleware type may be declared " +
                    "once per stage.",
                    path: "Ocelot:Pipeline"));
            }
        }

        if (diagnostics.Count == 0)
        {
            return;
        }

        if (services.GetService<IRuntimeDiagnostics>() is { } sink)
        {
            foreach (var diagnostic in diagnostics)
            {
                sink.Report(diagnostic);
            }
        }

        throw new RuntimePluginRegistrationException(diagnostics);
    }

    /// <summary>
    /// Adds Runtime Authentication schemes to the host's scheme provider.
    /// </summary>
    /// <remarks>
    /// Ocelot validates each route's <c>AuthenticationProviderKey</c> against
    /// this provider while creating its internal configuration inside
    /// <c>UseOcelot</c>, so schemes must be present before that call. The
    /// provider is a singleton that supports adding schemes after construction
    /// (<c>IAuthenticationSchemeProvider.TryAddScheme</c> is a public member,
    /// verified against .NET 10.0.13). Native schemes registered by the
    /// customer coexist; a name collision is reported instead of overwritten.
    /// </remarks>
    private static void RegisterAuthenticationSchemes(
        IApplicationBuilder app,
        IReadOnlyList<RuntimeAuthenticationSchemeRegistration> registrations)
    {
        if (registrations.Count == 0)
        {
            return;
        }

        var provider = app.ApplicationServices.GetRequiredService<IAuthenticationSchemeProvider>();

        var diagnostics = new List<PluginDiagnostic>();
        var accepted = new List<RuntimeAuthenticationSchemeRegistration>();
        var declaredNames = new HashSet<string>(StringComparer.Ordinal);

        foreach (var registration in registrations)
        {
            if (!declaredNames.Add(registration.Scheme))
            {
                diagnostics.Add(SchemeDiagnostic(
                    PluginDiagnosticCodes.DuplicateAuthenticationScheme,
                    $"Authentication scheme '{registration.Scheme}' is declared more than once by Runtime registrations."));
                continue;
            }

            if (!TryValidateAuthenticationRegistration(registration, out var failure))
            {
                diagnostics.Add(failure);
                continue;
            }

            accepted.Add(registration);
        }

        if (diagnostics.Count > 0)
        {
            ReportAndThrow(app.ApplicationServices, diagnostics);
        }

        foreach (var registration in accepted)
        {
            var scheme = new AuthenticationScheme(
                registration.Scheme,
                displayName: null,
                registration.HandlerType);

            if (!provider.TryAddScheme(scheme))
            {
                diagnostics.Add(SchemeDiagnostic(
                    PluginDiagnosticCodes.DuplicateAuthenticationScheme,
                    $"Authentication scheme '{registration.Scheme}' is already registered. " +
                    "A Runtime scheme must not overwrite a native or existing scheme."));
            }
        }

        if (diagnostics.Count > 0)
        {
            ReportAndThrow(app.ApplicationServices, diagnostics);
        }
    }

    private static bool TryValidateAuthenticationRegistration(
        RuntimeAuthenticationSchemeRegistration registration,
        [NotNullWhen(false)] out PluginDiagnostic? diagnostic)
    {
        if (!typeof(IAuthenticationHandler).IsAssignableFrom(registration.HandlerType))
        {
            diagnostic = SchemeDiagnostic(
                PluginDiagnosticCodes.InvalidAuthenticationHandler,
                $"Authentication handler type '{registration.HandlerType.FullName}' for scheme " +
                $"'{registration.Scheme}' must implement IAuthenticationHandler.");
            return false;
        }

        var handlerOptionsType = FindAuthenticationOptionsType(registration.HandlerType);
        var optionsType = registration.OptionsType ?? handlerOptionsType;

        if (optionsType is null ||
            !typeof(AuthenticationSchemeOptions).IsAssignableFrom(optionsType) ||
            optionsType.GetConstructor(Type.EmptyTypes) is null)
        {
            diagnostic = SchemeDiagnostic(
                PluginDiagnosticCodes.InvalidAuthenticationOptions,
                $"Authentication options type '{optionsType?.FullName ?? "<unknown>"}' for scheme " +
                $"'{registration.Scheme}' must derive from AuthenticationSchemeOptions and expose a " +
                "public parameterless constructor.");
            return false;
        }

        if (handlerOptionsType is not null && handlerOptionsType != optionsType)
        {
            diagnostic = SchemeDiagnostic(
                PluginDiagnosticCodes.InvalidAuthenticationOptions,
                $"Authentication options type '{optionsType.FullName}' for scheme '{registration.Scheme}' " +
                $"does not match the options type '{handlerOptionsType.FullName}' required by handler " +
                $"'{registration.HandlerType.FullName}'.");
            return false;
        }

        diagnostic = null;
        return true;
    }

    private static Type? FindAuthenticationOptionsType(Type handlerType)
    {
        for (var type = handlerType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType &&
                type.GetGenericTypeDefinition() == typeof(AuthenticationHandler<>))
            {
                return type.GetGenericArguments()[0];
            }
        }

        return null;
    }

    /// <summary>
    /// Rejects Delegating Handler declarations buffered by the Runtime Plugin
    /// configuration phase without a matching pre-Build Ocelot registration.
    /// </summary>
    /// <remarks>
    /// <see cref="RuntimeExtensionRegistry.AddDelegatingHandler"/> remains a
    /// public contract, but registering with Ocelot requires the pre-Build
    /// <c>AddBitWriteGateway</c> overload. A declaration from
    /// <c>IRuntimePlugin.ConfigureAsync</c> would otherwise be accepted
    /// silently and never execute. Matching consumes tracked declarations
    /// one-to-one, so declaring the same handler through both paths is rejected
    /// rather than accepted as ambiguous ownership.
    /// </remarks>
    private static void ValidateDelegatingHandlerOwnership(
        IApplicationBuilder app,
        IReadOnlyList<RuntimeDelegatingHandlerRegistration> registrations)
    {
        if (registrations.Count == 0)
        {
            return;
        }

        var owned = app.ApplicationServices
            .GetServices<PreBuildDelegatingHandlerDeclarations>()
            .SelectMany(tracker => tracker.Declarations)
            .ToList();

        var diagnostics = new List<PluginDiagnostic>();

        foreach (var registration in registrations)
        {
            var index = owned.FindIndex(candidate => candidate == registration);
            if (index >= 0)
            {
                owned.RemoveAt(index);
                continue;
            }

            var route = registration.RouteId is null
                ? string.Empty
                : $", Route '{registration.RouteId}'";

            diagnostics.Add(new PluginDiagnostic(
                PluginDiagnosticCodes.UnregisteredDelegatingHandlerContribution,
                DiagnosticSeverity.Error,
                DiagnosticStage.Registration,
                $"Delegating Handler '{registration.HandlerType.FullName}' " +
                $"(target '{registration.Target}'{route}) was contributed during the Runtime Plugin " +
                "configuration phase but is not registered with Ocelot, so it would never execute. " +
                "Delegating Handlers must be declared through the pre-Build " +
                "AddBitWriteGateway(IServiceCollection, IConfiguration, params RuntimeDelegatingHandlerRegistration[]) " +
                "overload. Plugin identity is not recorded on the declaration.",
                path: "Ocelot:DelegatingHandlers"));
        }

        if (diagnostics.Count > 0)
        {
            ReportAndThrow(app.ApplicationServices, diagnostics);
        }
    }

    /// <summary>
    /// Validates BitWrite-owned Delegating Handler declarations against the
    /// effective Ocelot route configuration.
    /// </summary>
    /// <remarks>
    /// Reading <see cref="IOptionsMonitor{TOptions}.CurrentValue"/> does not
    /// create Ocelot's internal configuration. Names not owned by BitWrite are
    /// never rejected, because their ownership cannot be established here.
    /// Route identities come from <c>FileRoute.Key</c>; routes without a key
    /// make a RouteId reference unverifiable, so validation is skipped rather
    /// than producing a false positive.
    /// </remarks>
    private static void ValidateDelegatingHandlerRouteSelection(
        IApplicationBuilder app,
        IReadOnlyList<RuntimeDelegatingHandlerRegistration> registrations)
    {
        if (registrations.Count == 0)
        {
            return;
        }

        var diagnostics = new List<PluginDiagnostic>();
        var declarationsByName = new Dictionary<string, RuntimeDelegatingHandlerRegistration>(
            StringComparer.Ordinal);

        foreach (var registration in registrations)
        {
            if (!declarationsByName.TryAdd(registration.HandlerType.Name, registration))
            {
                diagnostics.Add(HandlerDiagnostic(
                    PluginDiagnosticCodes.DuplicateDelegatingHandlerName,
                    $"Delegating Handler type name '{registration.HandlerType.Name}' is declared more " +
                    "than once. Ocelot selects route handlers by type name, so the selection is ambiguous."));
            }
        }

        var fileConfiguration = app.ApplicationServices
            .GetService<IOptionsMonitor<FileConfiguration>>()?
            .CurrentValue;

        if (fileConfiguration is not null)
        {
            var routes = fileConfiguration.Routes ?? [];
            var hasUnidentifiableRoute = routes.Any(route => string.IsNullOrEmpty(route.Key));
            var routesByKey = routes
                .Where(route => !string.IsNullOrEmpty(route.Key))
                .GroupBy(route => route.Key!, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

            foreach (var registration in registrations.Where(
                         registration => registration.Target == RuntimeExtensionTarget.Route))
            {
                var routeId = registration.RouteId!;

                if (!routesByKey.TryGetValue(routeId, out var route))
                {
                    if (!hasUnidentifiableRoute)
                    {
                        diagnostics.Add(HandlerDiagnostic(
                            PluginDiagnosticCodes.UnknownDelegatingHandlerRoute,
                            $"Route-scoped Delegating Handler '{registration.HandlerType.FullName}' " +
                            $"references Route '{routeId}', which does not exist in the effective " +
                            "Ocelot configuration."));
                    }

                    continue;
                }

                if (route.DelegatingHandlers is null ||
                    !route.DelegatingHandlers.Contains(registration.HandlerType.Name, StringComparer.Ordinal))
                {
                    diagnostics.Add(HandlerDiagnostic(
                        PluginDiagnosticCodes.DelegatingHandlerRouteMismatch,
                        $"Route '{routeId}' does not list Delegating Handler " +
                        $"'{registration.HandlerType.Name}' in its DelegatingHandlers configuration, " +
                        "so Ocelot will never select it."));
                }
            }

            foreach (var route in routes)
            {
                foreach (var name in route.DelegatingHandlers ?? [])
                {
                    if (!declarationsByName.TryGetValue(name, out var declaration))
                    {
                        // Native or externally registered handler: ownership is
                        // not established, so it is not rejected.
                        continue;
                    }

                    if (declaration.Target == RuntimeExtensionTarget.Route &&
                        !string.Equals(declaration.RouteId, route.Key, StringComparison.Ordinal))
                    {
                        diagnostics.Add(HandlerDiagnostic(
                            PluginDiagnosticCodes.DelegatingHandlerRouteMismatch,
                            $"Route '{route.Key}' lists Delegating Handler '{name}', but that handler " +
                            $"is declared for Route '{declaration.RouteId}'."));
                    }
                }
            }
        }

        if (diagnostics.Count > 0)
        {
            ReportAndThrow(app.ApplicationServices, diagnostics);
        }
    }

    private static PluginDiagnostic SchemeDiagnostic(string code, string message) =>
        new(code, DiagnosticSeverity.Error, DiagnosticStage.Registration, message, path: "Ocelot:Authentication");

    private static PluginDiagnostic HandlerDiagnostic(string code, string message) =>
        new(code, DiagnosticSeverity.Error, DiagnosticStage.Registration, message, path: "Ocelot:DelegatingHandlers");

    private static void ReportAndThrow(IServiceProvider services, List<PluginDiagnostic> diagnostics)
    {
        if (services.GetService<IRuntimeDiagnostics>() is { } sink)
        {
            foreach (var diagnostic in diagnostics)
            {
                sink.Report(diagnostic);
            }
        }

        throw new RuntimePluginRegistrationException(diagnostics);
    }

    private static bool HasSupportedInvocation(Type middlewareType)
    {
        // Mirrors UseMiddleware: exactly one public instance method may be
        // named Invoke or InvokeAsync; more than one is rejected by the
        // framework itself at branch construction.
        var invokeMethods = middlewareType
            .GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(method => method.Name is "Invoke" or "InvokeAsync")
            .ToList();

        return invokeMethods.Count == 1 &&
               invokeMethods[0].GetParameters() is { Length: > 0 } parameters &&
               parameters[0].ParameterType == typeof(HttpContext) &&
               typeof(Task).IsAssignableFrom(invokeMethods[0].ReturnType);
    }

    private static bool HasSupportedConstructor(Type middlewareType)
    {
        try
        {
            // Mirrors the constructor matching UseMiddleware performs when the
            // stage branch is built, where the pipeline RequestDelegate is the
            // first supplied constructor argument.
            _ = ActivatorUtilities.CreateFactory(
                middlewareType,
                [typeof(RequestDelegate)]);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static Func<HttpContext, Func<Task>, Task> BuildStageHook(
        IApplicationBuilder builder,
        IReadOnlyList<Type> middlewareTypes)
    {
        try
        {
            var branch = builder.New();
            foreach (var middlewareType in middlewareTypes)
            {
                branch.UseMiddleware(middlewareType);
            }

            branch.Run(context =>
            {
                var continuation = (Func<Task>)context.Items[ContinuationKey]!;
                return continuation();
            });

            var pipeline = branch.Build();

            return (context, next) =>
            {
                context.Items[ContinuationKey] = next;
                return pipeline(context);
            };
        }
        catch (Exception exception)
        {
            throw new RuntimePluginRegistrationException(
            [
                new PluginDiagnostic(
                    PluginDiagnosticCodes.PipelineCompositionFailed,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    $"Failed to compose Gateway pipeline middleware " +
                    $"({string.Join(", ", middlewareTypes.Select(type => type.FullName))}): " +
                    $"{exception.GetType().Name}: {exception.Message}",
                    path: "Ocelot:Pipeline"),
            ]);
        }
    }

    private static void ComposePlanAwarePipeline(
        IApplicationBuilder builder,
        IReadOnlyList<RuntimeMiddlewareRegistration> registrations,
        OcelotPipelineConfiguration configuration,
        IServiceProvider services,
        PluginExecutionPlan plan)
    {
        if (plan.ContractVersion != PluginExecutionPlan.CurrentContractVersion)
        {
            throw new RuntimePluginDispatchException(
                RuntimePluginDispatchException.UnsupportedPlanVersion,
                $"Execution Plan contract version {plan.ContractVersion} is not supported by this Gateway host.");
        }

        var diagnostics = services.GetRequiredService<IRuntimeDiagnostics>();
        var stages = registrations
            .Select(registration => registration.Stage)
            .Distinct()
            .OrderBy(stage => stage);

        foreach (var stage in stages)
        {
            var gatewayChain = BuildPluginChain(
                builder,
                stage,
                plan.GatewayPlugins,
                registrations,
                includeHostMiddleware: true,
                GatewayChainTerminal);

            var routeChains = new Dictionary<string, RequestDelegate>(StringComparer.Ordinal);
            foreach (var routePlan in plan.ServiceRoutePlans)
            {
                routeChains[routePlan.Key] = BuildPluginChain(
                    builder,
                    stage,
                    routePlan.Value.Plugins,
                    registrations,
                    includeHostMiddleware: false,
                    ContinuationTerminal);
            }

            AssignStageHook(
                configuration,
                stage,
                BuildPlanAwareStageHook(stage, gatewayChain, routeChains, diagnostics, plan.GatewayDeploymentId));
        }
    }

    private static RequestDelegate GatewayChainTerminal =>
        context =>
        {
            if (context.Items.TryGetValue(SelectedRouteChainItem, out var selected) &&
                selected is RequestDelegate routeChain)
            {
                return routeChain(context);
            }

            return ((Func<Task>)context.Items[ContinuationKey]!)();
        };

    private static RequestDelegate ContinuationTerminal =>
        context => ((Func<Task>)context.Items[ContinuationKey]!)();

    private static Func<HttpContext, Func<Task>, Task> BuildPlanAwareStageHook(
        GatewayPipelineStage stage,
        RequestDelegate gatewayChain,
        IReadOnlyDictionary<string, RequestDelegate> routeChains,
        IRuntimeDiagnostics diagnostics,
        string gatewayDeploymentId)
    {
        var routeAware = stage != GatewayPipelineStage.PreErrorResponder;

        return (context, next) =>
        {
            context.Items[ContinuationKey] = next;

            if (!routeAware)
            {
                context.Items.Remove(SelectedRouteChainItem);
                return gatewayChain(context);
            }

            string? routeKey;
            if (stage == GatewayPipelineStage.PreAuthentication)
            {
                routeKey = ResolveBranchRouteKey(context);
                if (string.IsNullOrEmpty(routeKey))
                {
                    throw DispatchFailure(
                        RuntimePluginDispatchException.RouteIdentityMissing,
                        $"No branch-local DownstreamRoute.Key is available for Plugin dispatch " +
                        $"(Gateway deployment '{gatewayDeploymentId}').",
                        diagnostics,
                        gatewayDeploymentId,
                        routeKey: null);
                }

                context.Items[SelectedRouteKeyItem] = routeKey;
            }
            else
            {
                routeKey = context.Items.TryGetValue(SelectedRouteKeyItem, out var cached)
                    ? cached as string
                    : null;
                if (string.IsNullOrEmpty(routeKey))
                {
                    throw DispatchFailure(
                        RuntimePluginDispatchException.RouteIdentityMissing,
                        $"No Route plan was selected at PreAuthentication for stage '{stage}'.",
                        diagnostics,
                        gatewayDeploymentId,
                        routeKey: null);
                }
            }

            if (!routeChains.TryGetValue(routeKey, out var routeChain))
            {
                throw DispatchFailure(
                    RuntimePluginDispatchException.RoutePlanMissing,
                    $"The applied Execution Plan has no entry for Route '{routeKey}'.",
                    diagnostics,
                    gatewayDeploymentId,
                    routeKey);
            }

            context.Items[SelectedRouteChainItem] = routeChain;
            return gatewayChain(context);
        };
    }

    /// <summary>
    /// Reads the branch-local singular <c>DownstreamRoute</c> set by Ocelot's
    /// Multiplexing middleware. The pre-multiplexing holder is never used to
    /// choose among Aggregate branches.
    /// </summary>
    private static string? ResolveBranchRouteKey(HttpContext context)
    {
        var route = context.Items.DownstreamRoute();
        return string.IsNullOrWhiteSpace(route?.Key) ? null : route.Key;
    }

    private static RuntimePluginDispatchException DispatchFailure(
        string code,
        string message,
        IRuntimeDiagnostics diagnostics,
        string gatewayDeploymentId,
        string? routeKey)
    {
        diagnostics.Report(new PluginDiagnostic(
            code,
            DiagnosticSeverity.Error,
            DiagnosticStage.Runtime,
            message,
            path: routeKey is null
                ? $"Gateway:{gatewayDeploymentId}"
                : $"Gateway:{gatewayDeploymentId}:Route:{routeKey}"));

        return new RuntimePluginDispatchException(code, message);
    }

    private static RequestDelegate BuildPluginChain(
        IApplicationBuilder builder,
        GatewayPipelineStage stage,
        IReadOnlyList<PluginExecutionEntry> planEntries,
        IReadOnlyList<RuntimeMiddlewareRegistration> registrations,
        bool includeHostMiddleware,
        RequestDelegate terminal)
    {
        var branch = builder.New();

        if (includeHostMiddleware)
        {
            foreach (var host in Ordered(registrations.Where(registration =>
                         registration.Stage == stage && registration.OwnerPluginId is null)))
            {
                branch.UseMiddleware(host.MiddlewareType);
            }
        }

        foreach (var entry in planEntries)
        {
            var executionContext = new RuntimePluginExecutionContext(entry.PluginId, entry.Configuration);

            foreach (var registration in Ordered(registrations.Where(registration =>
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

    private static void AssignStageHook(
        OcelotPipelineConfiguration configuration,
        GatewayPipelineStage stage,
        Func<HttpContext, Func<Task>, Task> hook)
    {
        switch (stage)
        {
            case GatewayPipelineStage.PreErrorResponder:
                configuration.PreErrorResponderMiddleware = hook;
                break;

            case GatewayPipelineStage.PreAuthentication:
                configuration.PreAuthenticationMiddleware = hook;
                break;

            case GatewayPipelineStage.PreAuthorization:
                configuration.PreAuthorizationMiddleware = hook;
                break;

            case GatewayPipelineStage.PreQueryStringBuilder:
                configuration.PreQueryStringBuilderMiddleware = hook;
                break;

            default:
                throw new RuntimePluginRegistrationException(
                [
                    new PluginDiagnostic(
                        PluginDiagnosticCodes.UnsupportedPipelineStage,
                        DiagnosticSeverity.Error,
                        DiagnosticStage.Registration,
                        $"Pipeline stage '{stage}' is not supported by this Gateway host.",
                        path: "Ocelot:Pipeline"),
                ]);
        }
    }
}
