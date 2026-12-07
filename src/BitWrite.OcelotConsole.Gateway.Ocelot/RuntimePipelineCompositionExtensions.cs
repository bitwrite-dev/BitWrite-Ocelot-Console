using System.Reflection;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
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
        var seen = new HashSet<(GatewayPipelineStage Stage, Type MiddlewareType)>();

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

            if (!seen.Add((registration.Stage, registration.MiddlewareType)))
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
