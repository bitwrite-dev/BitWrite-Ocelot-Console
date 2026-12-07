using System.Net.Http;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ocelot.DependencyInjection;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Pre-Build Gateway service registration extensions for Runtime Delegating
/// Handler contributions.
/// </summary>
/// <remarks>
/// <para>
/// Ocelot 20.0.0 discovers Delegating Handlers through dependency injection:
/// <see cref="IOcelotBuilder.AddDelegatingHandler{THandler}(bool)"/> registers the
/// handler type, and Ocelot's own <c>IDelegatingHandlerHandlerFactory</c>
/// resolves it from the container. Handler types must therefore be declared
/// while the service collection is still mutable, before the provider is built.
/// </para>
/// <para>
/// This overload performs exactly one Ocelot registration and reuses the
/// resulting builder. It never constructs another <c>OcelotBuilder</c> and
/// never builds a temporary service provider. Declarations are also recorded in
/// the single <see cref="RuntimeExtensionRegistry"/> so the pipeline phase can
/// validate Route references against the effective Ocelot configuration.
/// </para>
/// <para>
/// The BitWrite <see cref="RuntimeDelegatingHandlerRegistration.Order"/> is
/// registration metadata only. Ocelot determines downstream handler execution
/// order from each Route's <c>DelegatingHandlers</c> name list.
/// </para>
/// </remarks>
public static class BitWriteGatewayBuilderExtensions
{
    private const string DiagnosticPath = "Ocelot:DelegatingHandlers";

    /// <summary>
    /// Registers the Gateway and the supplied Runtime Delegating Handler
    /// declarations with Ocelot's native handler registration.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The explicit Ocelot configuration.</param>
    /// <param name="delegatingHandlers">The handler declarations to register.</param>
    /// <returns>The original service collection for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="services"/>, <paramref name="configuration"/>, or
    /// <paramref name="delegatingHandlers"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// A declaration is null, or its handler type name is already registered.
    /// </exception>
    public static IServiceCollection AddBitWriteGateway(
        this IServiceCollection services,
        IConfiguration configuration,
        params RuntimeDelegatingHandlerRegistration[] delegatingHandlers)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(delegatingHandlers);

        var registry = EnsureSingleExtensionRegistry(services);
        var declarations = EnsureDeclarationTracker(services);
        var ocelot = GatewayOcelotServiceCollectionExtensions.AddBitWriteGatewayCore(
            services,
            configuration);

        RegisterDelegatingHandlers(services, ocelot, registry, declarations, delegatingHandlers);

        return services;
    }

    /// <summary>
    /// Ensures the tracker recording declarations made through this pre-Build
    /// API exists exactly once, and returns it.
    /// </summary>
    /// <remarks>
    /// The tracker establishes ownership: a declaration buffered in
    /// <see cref="RuntimeExtensionRegistry"/> is accepted by the pipeline phase
    /// only when it was recorded here. Descriptors alone cannot prove that,
    /// because a native Ocelot registration produces the same descriptors.
    /// </remarks>
    private static PreBuildDelegatingHandlerDeclarations EnsureDeclarationTracker(
        IServiceCollection services)
    {
        var existing = services
            .LastOrDefault(descriptor => descriptor.ServiceType == typeof(PreBuildDelegatingHandlerDeclarations))
            ?.ImplementationInstance as PreBuildDelegatingHandlerDeclarations;

        if (existing is not null)
        {
            return existing;
        }

        var tracker = new PreBuildDelegatingHandlerDeclarations();
        services.AddSingleton(tracker);

        return tracker;
    }

    /// <summary>
    /// Ensures exactly one <see cref="RuntimeExtensionRegistry"/> descriptor
    /// exists and returns its instance.
    /// </summary>
    /// <remarks>
    /// The registry is pre-created as an instance so the later
    /// <c>TryAddSingleton</c> registrations from the lifecycle wiring become
    /// no-ops. An earlier factory registration (from
    /// <see cref="RuntimePluginServiceCollectionExtensions.AddBitWritePlugin{TPlugin}"/>)
    /// is replaced before any provider exists, so no instance is ever lost.
    /// </remarks>
    private static RuntimeExtensionRegistry EnsureSingleExtensionRegistry(IServiceCollection services)
    {
        var descriptors = services
            .Where(descriptor => descriptor.ServiceType == typeof(RuntimeExtensionRegistry))
            .ToArray();

        if (descriptors.Length > 1)
        {
            throw new InvalidOperationException(
                "Multiple RuntimeExtensionRegistry registrations were found. " +
                "The Gateway expects exactly one Runtime extension registry.");
        }

        if (descriptors.Length == 1 &&
            descriptors[0].ImplementationInstance is RuntimeExtensionRegistry existing)
        {
            return existing;
        }

        if (descriptors.Length == 1)
        {
            services.Remove(descriptors[0]);
        }

        var registry = new RuntimeExtensionRegistry();
        services.AddSingleton(registry);

        return registry;
    }

    /// <summary>
    /// Validates every declaration and then registers the accepted ones with
    /// Ocelot and the Runtime extension registry.
    /// </summary>
    private static void RegisterDelegatingHandlers(
        IServiceCollection services,
        IOcelotBuilder ocelot,
        RuntimeExtensionRegistry registry,
        PreBuildDelegatingHandlerDeclarations declarations,
        RuntimeDelegatingHandlerRegistration[] requested)
    {
        if (requested.Length == 0)
        {
            return;
        }

        var diagnostics = new List<PluginDiagnostic>();
        var accepted = new List<RuntimeDelegatingHandlerRegistration>();
        var names = new HashSet<string>(StringComparer.Ordinal);

        foreach (var existing in registry.DelegatingHandlers)
        {
            names.Add(existing.HandlerType.Name);
        }

        var registeredTypes = CollectRegisteredHandlerTypes(services);

        foreach (var declaration in requested)
        {
            if (declaration is null)
            {
                diagnostics.Add(new PluginDiagnostic(
                    PluginDiagnosticCodes.InvalidDelegatingHandler,
                    DiagnosticSeverity.Error,
                    DiagnosticStage.Registration,
                    "A Delegating Handler declaration must not be null.",
                    path: DiagnosticPath));
                continue;
            }

            var name = declaration.HandlerType.Name;

            if (!names.Add(name))
            {
                diagnostics.Add(DuplicateDiagnostic(
                    declaration,
                    $"Handler type name '{name}' is already registered. " +
                    "Ocelot selects route handlers by type name, so a duplicate name is ambiguous."));
                continue;
            }

            if (registeredTypes.TryGetValue(name, out var registeredType))
            {
                diagnostics.Add(DuplicateDiagnostic(
                    declaration,
                    $"Handler type name '{name}' is already registered as " +
                    $"'{registeredType.FullName}'. Ocelot selects route handlers by type name, " +
                    "so a duplicate name is ambiguous."));
                continue;
            }

            accepted.Add(declaration);
            registeredTypes[name] = declaration.HandlerType;
        }

        if (diagnostics.Count > 0)
        {
            throw new RuntimePluginRegistrationException(diagnostics);
        }

        foreach (var declaration in accepted)
        {
            ocelot.AddDelegatingHandler(
                declaration.HandlerType,
                declaration.Target == RuntimeExtensionTarget.Global);
            declarations.Add(declaration);
            registry.AddDelegatingHandler(declaration);
        }
    }

    /// <summary>
    /// Collects handler type names already present in the service collection,
    /// including Ocelot global registrations.
    /// </summary>
    private static Dictionary<string, Type> CollectRegisteredHandlerTypes(IServiceCollection services)
    {
        var types = new Dictionary<string, Type>(StringComparer.Ordinal);

        foreach (var descriptor in services)
        {
            Type? handlerType = null;

            if (descriptor.ServiceType == typeof(DelegatingHandler))
            {
                handlerType = descriptor.ImplementationType;
            }
            else if (descriptor.ServiceType != typeof(DelegatingHandler) &&
                     typeof(DelegatingHandler).IsAssignableFrom(descriptor.ServiceType))
            {
                // Global handlers are registered as their concrete type and
                // wrapped by Ocelot's GlobalDelegatingHandler factory.
                handlerType = descriptor.ServiceType;
            }

            if (handlerType is not null)
            {
                types.TryAdd(handlerType.Name, handlerType);
            }
        }

        return types;
    }

    private static PluginDiagnostic DuplicateDiagnostic(
        RuntimeDelegatingHandlerRegistration declaration,
        string message) =>
        new(
            PluginDiagnosticCodes.DuplicateDelegatingHandlerName,
            DiagnosticSeverity.Error,
            DiagnosticStage.Registration,
            message,
            path: DiagnosticPath);
}

/// <summary>
/// Records the Delegating Handler declarations registered through the pre-Build
/// Gateway API so the pipeline phase can distinguish them from declarations
/// buffered later by the Runtime Plugin configuration phase.
/// </summary>
internal sealed class PreBuildDelegatingHandlerDeclarations
{
    private readonly object _gate = new();
    private readonly List<RuntimeDelegatingHandlerRegistration> _declarations = [];

    /// <summary>
    /// Gets a snapshot of the recorded declarations.
    /// </summary>
    public IReadOnlyList<RuntimeDelegatingHandlerRegistration> Declarations
    {
        get
        {
            lock (_gate)
            {
                return _declarations.ToArray();
            }
        }
    }

    /// <summary>
    /// Records a declaration that was registered with Ocelot.
    /// </summary>
    /// <param name="declaration">The registered declaration.</param>
    public void Add(RuntimeDelegatingHandlerRegistration declaration)
    {
        lock (_gate)
        {
            _declarations.Add(declaration);
        }
    }
}
