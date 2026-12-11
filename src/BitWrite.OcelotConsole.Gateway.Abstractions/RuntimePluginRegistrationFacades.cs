using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A Plugin-scoped extension-registration facade.
/// </summary>
/// <remarks>
/// The facade stamps the owning Plugin onto every entry so a Plugin cannot
/// register a contribution on behalf of another Plugin. The underlying host
/// registry stays private to Plugin code.
/// </remarks>
internal sealed class RuntimePluginExtensionRegistry : IRuntimeExtensionRegistry
{
    private readonly IRuntimeExtensionRegistry _inner;
    private readonly PluginId _owner;

    public RuntimePluginExtensionRegistry(IRuntimeExtensionRegistry inner, PluginId owner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(owner);

        _inner = inner;
        _owner = owner;
    }

    public void AddMiddleware(RuntimeMiddlewareRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _inner.AddMiddleware(registration.WithOwner(_owner));
    }

    public void AddDelegatingHandler(RuntimeDelegatingHandlerRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _inner.AddDelegatingHandler(registration.WithOwner(_owner));
    }

    public void AddAuthenticationScheme(RuntimeAuthenticationSchemeRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _inner.AddAuthenticationScheme(registration.WithOwner(_owner));
    }
}

/// <summary>
/// A Plugin-scoped service-registration facade.
/// </summary>
internal sealed class RuntimePluginServiceRegistry : IRuntimeServiceRegistry
{
    private readonly IRuntimeServiceRegistry _inner;
    private readonly PluginId _owner;

    public RuntimePluginServiceRegistry(IRuntimeServiceRegistry inner, PluginId owner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(owner);

        _inner = inner;
        _owner = owner;
    }

    public void Add(RuntimeServiceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        _inner.Add(descriptor.WithOwner(_owner));
    }
}
