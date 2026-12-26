using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Owns all executable Plugin state prepared for one exact Gateway release.
/// </summary>
/// <remarks>
/// A candidate runtime owns its package load contexts, catalog, lifecycle,
/// service registrations, and extension registrations. It is prepared before
/// the ReleaseDispatchCache publishes it and disposed only after the Gateway
/// Request Gate has drained requests that could reference it.
/// </remarks>
public sealed class RuntimePluginReleaseRuntime : IAsyncDisposable
{
    private readonly IReadOnlyList<LoadedGatewayPlugin> _packages;
    private readonly RuntimePluginLifecycle _lifecycle;
    private readonly RuntimePluginServiceProvider _serviceProvider;
    private int _started;
    private int _disposed;

    private RuntimePluginReleaseRuntime(
        IReadOnlyList<LoadedGatewayPlugin> packages,
        RuntimePluginCatalog catalog,
        RuntimeDiagnostics diagnostics,
        RuntimeServiceRegistry services,
        RuntimeExtensionRegistry extensions,
        RuntimePluginServiceProvider serviceProvider,
        RuntimePluginLifecycle lifecycle)
    {
        _packages = packages;
        Catalog = catalog;
        Diagnostics = diagnostics;
        Services = services;
        Extensions = extensions;
        _serviceProvider = serviceProvider;
        _lifecycle = lifecycle;
    }

    /// <summary>The catalog of packages selected by this Release.</summary>
    public IRuntimePluginCatalog Catalog { get; }

    /// <summary>Diagnostics collected while this Release was prepared and run.</summary>
    public RuntimeDiagnostics Diagnostics { get; }

    /// <summary>Services registered by this Release's active Plugins.</summary>
    public RuntimeServiceRegistry Services { get; }

    /// <summary>Extensions registered by this Release's active Plugins.</summary>
    public RuntimeExtensionRegistry Extensions { get; }

    /// <summary>The provider used to compose Plugin middleware and resolve Plugin services.</summary>
    public RuntimePluginServiceProvider ServiceProvider => _serviceProvider;

    /// <summary>The immutable packages loaded for this Release.</summary>
    public IReadOnlyList<LoadedGatewayPlugin> Packages => _packages;

    /// <summary>Gets the observed lifecycle state of each Plugin in this Release.</summary>
    public IReadOnlyList<RuntimePluginLifecycleState> GetLifecycleSnapshot() =>
        _lifecycle.GetLifecycleSnapshot();

    /// <summary>Creates a request-style scope for inventory and other host-owned operations.</summary>
    public RuntimePluginServiceScope CreateServiceScope(IServiceProvider hostServices) =>
        _serviceProvider.CreateRequestScope(hostServices);

    /// <summary>
    /// Creates the candidate runtime and runs every Plugin's configuration phase.
    /// No Plugin outside the Release Plugin Lock is admitted.
    /// </summary>
    public static async Task<RuntimePluginReleaseRuntime> PrepareAsync(
        ActiveGatewayRelease release,
        IReadOnlyList<LoadedGatewayPlugin> packages,
        IServiceProvider hostServices,
        RuntimeExtensionRegistry hostExtensions,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(release);
        ArgumentNullException.ThrowIfNull(packages);
        ArgumentNullException.ThrowIfNull(hostServices);
        ArgumentNullException.ThrowIfNull(hostExtensions);

        ValidatePackageSet(release.PluginExecutionPlan, packages);

        var catalog = RuntimePluginCatalog.Create(packages.Select(package => package.Plugin));
        // ConfigureAsync runs once per Plugin for a Release. Gateway Plugin
        // settings are Environment-wide; ServiceRoute settings may differ by
        // Route and are supplied later through RuntimePluginExecutionContext.
        var pluginConfigurations = release.PluginExecutionPlan.GatewayPlugins
            .ToDictionary(entry => entry.PluginId.Value, entry => entry.Configuration, StringComparer.Ordinal);
        var diagnostics = new RuntimeDiagnostics();
        var serviceRegistry = new RuntimeServiceRegistry();
        var extensions = CopyHostExtensions(hostExtensions);
        var serviceProvider = new RuntimePluginServiceProvider(hostServices, serviceRegistry);
        var gateway = hostServices.GetRequiredService<GatewayIdentity>();
        var lifecycle = new RuntimePluginLifecycle(
            gateway,
            RuntimeConfiguration.Empty,
            catalog,
            diagnostics,
            serviceRegistry,
            extensions,
            serviceProvider,
            new ReleasePlanProvider(release.PluginExecutionPlan),
            pluginConfigurations);

        var runtime = new RuntimePluginReleaseRuntime(
            Array.AsReadOnly(packages.ToArray()),
            catalog,
            diagnostics,
            serviceRegistry,
            extensions,
            serviceProvider,
            lifecycle);

        try
        {
            await lifecycle.ConfigureAsync(cancellationToken).ConfigureAwait(false);
            runtime.ValidateDynamicExtensionSupport(hostExtensions);
            return runtime;
        }
        catch
        {
            await runtime.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Runs the Plugin start phase once the Request Gate has drained.</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        try
        {
            await _lifecycle.StartAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            Interlocked.Exchange(ref _started, 0);
            throw;
        }
    }

    private void ValidateDynamicExtensionSupport(RuntimeExtensionRegistry hostExtensions)
    {
        if (Extensions.AuthenticationSchemes.Count > hostExtensions.AuthenticationSchemes.Count)
        {
            throw new InvalidOperationException(
                "Runtime Plugin packages cannot add Authentication schemes after Ocelot's host pipeline has been built. " +
                "This candidate Release was rejected before activation.");
        }

        if (Extensions.DelegatingHandlers.Count > hostExtensions.DelegatingHandlers.Count)
        {
            throw new InvalidOperationException(
                "Runtime Plugin packages cannot add Delegating Handlers after Ocelot's service provider has been built. " +
                "This candidate Release was rejected before activation.");
        }
    }

    private static RuntimeExtensionRegistry CopyHostExtensions(RuntimeExtensionRegistry source)
    {
        var target = new RuntimeExtensionRegistry();
        foreach (var registration in source.Middleware.Where(item => item.OwnerPluginId is null))
        {
            target.AddMiddleware(registration);
        }

        foreach (var registration in source.DelegatingHandlers)
        {
            target.AddDelegatingHandler(registration);
        }

        foreach (var registration in source.AuthenticationSchemes)
        {
            target.AddAuthenticationScheme(registration);
        }

        return target;
    }

    private static void ValidatePackageSet(
        PluginExecutionPlan plan,
        IReadOnlyList<LoadedGatewayPlugin> packages)
    {
        var gatewayIds = plan.GatewayPlugins
            .Select(entry => entry.PluginId.Value)
            .ToHashSet(StringComparer.Ordinal);
        var routeIds = plan.ServiceRoutePlans.Values
            .SelectMany(route => route.Plugins)
            .Select(entry => entry.PluginId.Value)
            .ToHashSet(StringComparer.Ordinal);

        if (gatewayIds.Overlaps(routeIds))
        {
            throw new InvalidDataException("A Plugin cannot appear in both Gateway and ServiceRoute groups in one Release.");
        }

        var expected = plan.GatewayPlugins
            .Concat(plan.ServiceRoutePlans.Values.SelectMany(route => route.Plugins))
            .GroupBy(entry => entry.PluginId.Value, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToDictionary(entry => entry.PluginId.Value, StringComparer.Ordinal);

        if (expected.Count != packages.Count)
        {
            throw new InvalidDataException("The loaded Plugin package set does not match the Snapshot Plugin Lock.");
        }

        foreach (var package in packages)
        {
            var id = package.Manifest.Id!;
            if (!expected.TryGetValue(id, out var entry))
            {
                throw new InvalidDataException($"Plugin '{id}' is not present in the selected Snapshot Plugin Lock.");
            }

            if (!string.Equals(package.Manifest.Version, entry.PackageVersion.ToString(), StringComparison.Ordinal) ||
                !string.Equals(package.ContentDigest, NormalizeDigest(entry.ContentDigest), StringComparison.Ordinal))
            {
                throw new InvalidDataException($"Plugin '{id}' package identity does not match the selected Snapshot Plugin Lock.");
            }

            var isGateway = gatewayIds.Contains(id);
            if ((isGateway && package.Manifest.Group != PluginGroup.Gateway) ||
                (!isGateway && package.Manifest.Group != PluginGroup.ServiceRoute))
            {
                throw new InvalidDataException($"Plugin '{id}' Manifest group does not match its Snapshot execution scope.");
            }
        }
    }

    private static string NormalizeDigest(string digest) =>
        digest.Replace("sha256:", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .ToUpperInvariant();

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            await _lifecycle.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Continue releasing resources even if a Plugin shutdown hook fails.
        }

        await _serviceProvider.DisposeAsync().ConfigureAwait(false);

        foreach (var package in _packages.Reverse())
        {
            package.LoadContext.Unload();
            try
            {
                if (Directory.Exists(package.ExtractionDirectory))
                {
                    Directory.Delete(package.ExtractionDirectory, recursive: true);
                }
            }
            catch (IOException)
            {
                // A collectible context may still be awaiting the final GC.
            }
            catch (UnauthorizedAccessException)
            {
                // Package cache cleanup is best effort; exact bytes remain digest-addressed.
            }
        }
    }

    private sealed class ReleasePlanProvider(PluginExecutionPlan plan) : IPluginExecutionPlanProvider
    {
        public PluginExecutionPlan? Current { get; } = plan;
    }
}
