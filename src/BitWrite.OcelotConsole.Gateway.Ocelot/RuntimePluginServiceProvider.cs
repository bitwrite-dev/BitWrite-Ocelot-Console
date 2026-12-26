using System.Collections.Concurrent;
using System.Collections;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Resolves one release's Plugin service registrations before falling back to
/// the Gateway Host services.
/// </summary>
/// <remarks>
/// The provider is deliberately limited to the small service-registration
/// contract exposed to Runtime Plugins. Singleton instances belong to one
/// release, scoped instances belong to one admitted request, and transient
/// instances belong to the scope that resolved them.
/// </remarks>
public sealed class RuntimePluginServiceProvider :
    IServiceProvider,
    IServiceScopeFactory,
    IServiceProviderIsService,
    IAsyncDisposable,
    IDisposable
{
    private readonly IServiceProvider _fallback;
    private readonly RuntimeServiceRegistry _registry;
    private readonly RuntimePluginServiceProvider _root;
    private readonly bool _isRoot;
    private readonly Dictionary<Type, object> _scoped = [];
    private readonly List<object> _owned = [];
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<Type, Lazy<object>> _singletons;
    private bool _disposed;

    /// <summary>Creates the root provider for one candidate Plugin Runtime.</summary>
    public RuntimePluginServiceProvider(
        IServiceProvider fallback,
        RuntimeServiceRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(fallback);
        ArgumentNullException.ThrowIfNull(registry);
        _fallback = fallback;
        _registry = registry;
        _root = this;
        _isRoot = true;
        _singletons = new ConcurrentDictionary<Type, Lazy<object>>();
    }

    private RuntimePluginServiceProvider(
        RuntimePluginServiceProvider root,
        IServiceProvider fallback)
    {
        _root = root;
        _fallback = fallback;
        _registry = root._registry;
        _isRoot = false;
        _singletons = root._singletons;
    }

    /// <summary>Creates a request scope that falls back to the existing ASP.NET request provider.</summary>
    public RuntimePluginServiceScope CreateRequestScope(IServiceProvider requestServices)
    {
        ArgumentNullException.ThrowIfNull(requestServices);
        ThrowIfDisposed();
        return new RuntimePluginServiceScope(new RuntimePluginServiceProvider(_root, requestServices));
    }

    /// <inheritdoc />
    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        ThrowIfDisposed();

        if (serviceType == typeof(IServiceProvider) ||
            serviceType == typeof(RuntimePluginServiceProvider))
        {
            return this;
        }

        if (serviceType == typeof(IServiceScopeFactory))
        {
            return this;
        }

        if (serviceType == typeof(IServiceProviderIsService))
        {
            return this;
        }

        if (serviceType.IsGenericType &&
            serviceType.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            return ResolveEnumerable(serviceType.GetGenericArguments()[0]);
        }

        var descriptor = _registry.Descriptors.FirstOrDefault(item => item.ServiceType == serviceType);
        return descriptor is null ? _fallback.GetService(serviceType) : Resolve(descriptor);
    }

    /// <inheritdoc />
    public bool IsService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceType == typeof(IServiceProvider) ||
            serviceType == typeof(IServiceScopeFactory) ||
            serviceType == typeof(IServiceProviderIsService) ||
            _registry.Descriptors.Any(item => item.ServiceType == serviceType))
        {
            return true;
        }

        return _fallback.GetService(typeof(IServiceProviderIsService)) is IServiceProviderIsService probe
            ? probe.IsService(serviceType)
            : _fallback.GetService(serviceType) is not null;
    }

    /// <inheritdoc />
    public IServiceScope CreateScope()
    {
        ThrowIfDisposed();
        var factory = _fallback.GetService(typeof(IServiceScopeFactory)) as IServiceScopeFactory;
        if (factory is null)
        {
            return new RuntimePluginServiceScope(
                new RuntimePluginServiceProvider(_root, _fallback));
        }

        var hostScope = factory.CreateScope();
        return new RuntimePluginServiceScope(
            new RuntimePluginServiceProvider(_root, hostScope.ServiceProvider),
            hostScope);
    }

    private object Resolve(RuntimeServiceDescriptor descriptor)
    {
        return descriptor.Lifetime switch
        {
            RuntimeServiceLifetime.Singleton => _root.ResolveSingleton(descriptor),
            RuntimeServiceLifetime.Scoped => ResolveScoped(descriptor),
            RuntimeServiceLifetime.Transient => Track(Create(descriptor)),
            _ => throw new InvalidOperationException(
                $"Runtime service lifetime '{descriptor.Lifetime}' is not supported."),
        };
    }

    private object ResolveSingleton(RuntimeServiceDescriptor descriptor)
    {
        var lazy = _singletons.GetOrAdd(
            descriptor.ServiceType,
            _ => new Lazy<object>(
                () => _root.Track(_root.Create(descriptor)),
                LazyThreadSafetyMode.ExecutionAndPublication));
        return lazy.Value;
    }

    private object ResolveScoped(RuntimeServiceDescriptor descriptor)
    {
        if (_isRoot)
        {
            throw new InvalidOperationException(
                $"Scoped Plugin service '{descriptor.ServiceType.FullName}' cannot be resolved from the Runtime root provider.");
        }

        lock (_gate)
        {
            if (_scoped.TryGetValue(descriptor.ServiceType, out var existing))
            {
                return existing;
            }

            var created = Track(Create(descriptor));
            _scoped.Add(descriptor.ServiceType, created);
            return created;
        }
    }

    private object Create(RuntimeServiceDescriptor descriptor)
    {
        if (descriptor.Instance is not null)
        {
            if (!descriptor.ServiceType.IsInstanceOfType(descriptor.Instance))
            {
                throw new InvalidOperationException(
                    $"Runtime instance '{descriptor.Instance.GetType().FullName}' does not implement '{descriptor.ServiceType.FullName}'.");
            }

            return descriptor.Instance;
        }

        if (descriptor.Factory is not null)
        {
            var created = descriptor.Factory(this)
                ?? throw new InvalidOperationException(
                    $"Runtime service factory for '{descriptor.ServiceType.FullName}' returned null.");
            if (!descriptor.ServiceType.IsInstanceOfType(created))
            {
                throw new InvalidOperationException(
                    $"Runtime service factory for '{descriptor.ServiceType.FullName}' returned incompatible type '{created.GetType().FullName}'.");
            }

            return created;
        }

        var implementationType = descriptor.ImplementationType
            ?? throw new InvalidOperationException(
                $"Runtime service '{descriptor.ServiceType.FullName}' has no implementation.");

        if (!descriptor.ServiceType.IsAssignableFrom(implementationType))
        {
            throw new InvalidOperationException(
                $"Runtime implementation '{implementationType.FullName}' does not implement '{descriptor.ServiceType.FullName}'.");
        }

        return ActivatorUtilities.CreateInstance(this, implementationType);
    }

    private object ResolveEnumerable(Type elementType)
    {
        var descriptors = _registry.Descriptors
            .Where(item => item.ServiceType == elementType)
            .ToArray();
        var hostEnumerable = _fallback.GetService(typeof(IEnumerable<>).MakeGenericType(elementType)) as IEnumerable;
        if (descriptors.Length == 0)
        {
            return hostEnumerable ?? Array.CreateInstance(elementType, 0);
        }

        var values = new List<object?>();
        if (hostEnumerable is not null)
        {
            foreach (var item in hostEnumerable)
            {
                values.Add(item);
            }
        }

        foreach (var descriptor in descriptors)
        {
            values.Add(Resolve(descriptor));
        }

        var result = Array.CreateInstance(elementType, values.Count);
        for (var index = 0; index < values.Count; index++)
        {
            result.SetValue(values[index], index);
        }

        return result;
    }

    private T Track<T>(T instance) where T : class
    {
        lock (_gate)
        {
            _owned.Add(instance);
        }

        return instance;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }

    /// <summary>Disposes scoped or transient instances owned by this provider.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DisposeOwned();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await DisposeOwnedAsync().ConfigureAwait(false);
    }

    private void DisposeOwned()
    {
        object[] snapshot;
        lock (_gate)
        {
            snapshot = _owned.AsEnumerable().Reverse().ToArray();
            _owned.Clear();
            _scoped.Clear();
        }

        foreach (var item in snapshot)
        {
            if (item is IDisposable disposable)
            {
                disposable.Dispose();
            }
            else if (item is IAsyncDisposable asyncDisposable)
            {
                asyncDisposable.DisposeAsync().AsTask().GetAwaiter().GetResult();
            }
        }
    }

    private async ValueTask DisposeOwnedAsync()
    {
        object[] snapshot;
        lock (_gate)
        {
            snapshot = _owned.AsEnumerable().Reverse().ToArray();
            _owned.Clear();
            _scoped.Clear();
        }

        foreach (var item in snapshot)
        {
            if (item is IAsyncDisposable asyncDisposable)
            {
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            }
            else if (item is IDisposable disposable)
            {
                disposable.Dispose();
            }
        }
    }
}

/// <summary>
/// Owns the request-scoped Plugin services for one admitted Gateway request.
/// </summary>
public sealed class RuntimePluginServiceScope : IServiceScope, IAsyncDisposable
{
    private readonly RuntimePluginServiceProvider _provider;
    private readonly IServiceScope? _hostScope;

    internal RuntimePluginServiceScope(
        RuntimePluginServiceProvider provider,
        IServiceScope? hostScope = null)
    {
        _provider = provider;
        _hostScope = hostScope;
    }

    /// <inheritdoc />
    public IServiceProvider ServiceProvider => _provider;

    /// <inheritdoc />
    public void Dispose()
    {
        _provider.Dispose();
        _hostScope?.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _provider.DisposeAsync().ConfigureAwait(false);
        if (_hostScope is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync().ConfigureAwait(false);
        }
        else
        {
            _hostScope?.Dispose();
        }
    }
}
