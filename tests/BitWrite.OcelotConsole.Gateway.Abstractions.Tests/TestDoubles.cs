using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

internal sealed class FakeRuntimeDiagnostics : IRuntimeDiagnostics
{
    private readonly List<PluginDiagnostic> _diagnostics = [];

    public IReadOnlyList<PluginDiagnostic> Diagnostics => _diagnostics;

    public void Report(PluginDiagnostic diagnostic) => _diagnostics.Add(diagnostic);
}

internal sealed class FakeRuntimeServiceRegistry : IRuntimeServiceRegistry
{
    public List<RuntimeServiceDescriptor> Descriptors { get; } = [];

    public void Add(RuntimeServiceDescriptor descriptor) => Descriptors.Add(descriptor);
}

internal sealed class FakeRuntimeExtensionRegistry : IRuntimeExtensionRegistry
{
    public List<RuntimeMiddlewareRegistration> Middleware { get; } = [];

    public List<RuntimeDelegatingHandlerRegistration> DelegatingHandlers { get; } = [];

    public List<RuntimeAuthenticationSchemeRegistration> AuthenticationSchemes { get; } = [];

    public void AddMiddleware(RuntimeMiddlewareRegistration registration) => Middleware.Add(registration);

    public void AddDelegatingHandler(RuntimeDelegatingHandlerRegistration registration) =>
        DelegatingHandlers.Add(registration);

    public void AddAuthenticationScheme(RuntimeAuthenticationSchemeRegistration registration) =>
        AuthenticationSchemes.Add(registration);
}

internal sealed class FakeRuntimePluginCatalog : IRuntimePluginCatalog
{
    private readonly List<PluginManifest> _manifests = [];
    private readonly Dictionary<string, IRuntimePlugin> _plugins = new(StringComparer.Ordinal);

    public IReadOnlyList<PluginManifest> Manifests => _manifests;

    public IReadOnlyList<RuntimePluginPackageInfo> Packages => [];

    public IReadOnlyList<IRuntimePlugin> Plugins => _plugins.Values.ToArray();

    public bool TryGetPackage(
        PluginId pluginId,
        [NotNullWhen(true)] out RuntimePluginPackageInfo? package)
    {
        package = null;
        return false;
    }

    public void AddManifest(PluginManifest manifest) => _manifests.Add(manifest);

    public void AddPlugin(PluginId pluginId, IRuntimePlugin plugin)
    {
        _plugins[pluginId.Value] = plugin;
    }

    public bool TryGetManifest(
        PluginId pluginId,
        [NotNullWhen(true)] out PluginManifest? manifest)
    {
        manifest = _manifests.FirstOrDefault(candidate => candidate.Id == pluginId.Value);
        return manifest is not null;
    }

    public bool TryGetPlugin(
        PluginId pluginId,
        [NotNullWhen(true)] out IRuntimePlugin? plugin) =>
        _plugins.TryGetValue(pluginId.Value, out plugin);
}

internal sealed class FakeServiceProvider : IServiceProvider
{
    public object? GetService(Type serviceType) => null;
}

internal sealed class TestDelegatingHandler : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken) =>
        base.SendAsync(request, cancellationToken);
}
