namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A thread-safe buffer of extension registrations collected from Runtime
/// Capabilities.
/// </summary>
/// <remarks>
/// <para>
/// The registry stores exactly what Capabilities declare during the
/// configuration phase. Duplicate detection, ordering, Route selection, and
/// Ocelot-version validation belong to the consuming composition phase and are
/// performed by the Gateway host before activation, as required by
/// <see cref="IRuntimeExtensionRegistry"/>.
/// </para>
/// <para>
/// Every read returns a snapshot copy, so callers cannot mutate the registry
/// through a returned reference.
/// </para>
/// </remarks>
public sealed class RuntimeExtensionRegistry : IRuntimeExtensionRegistry
{
    private readonly object _gate = new();
    private readonly List<RuntimeMiddlewareRegistration> _middleware = [];
    private readonly List<RuntimeDelegatingHandlerRegistration> _delegatingHandlers = [];
    private readonly List<RuntimeAuthenticationSchemeRegistration> _authenticationSchemes = [];

    /// <summary>
    /// Gets a snapshot of the collected middleware registrations in registration order.
    /// </summary>
    public IReadOnlyList<RuntimeMiddlewareRegistration> Middleware
    {
        get
        {
            lock (_gate)
            {
                return _middleware.ToArray();
            }
        }
    }

    /// <summary>
    /// Gets a snapshot of the collected delegating handler registrations in registration order.
    /// </summary>
    public IReadOnlyList<RuntimeDelegatingHandlerRegistration> DelegatingHandlers
    {
        get
        {
            lock (_gate)
            {
                return _delegatingHandlers.ToArray();
            }
        }
    }

    /// <summary>
    /// Gets a snapshot of the collected authentication scheme registrations in registration order.
    /// </summary>
    public IReadOnlyList<RuntimeAuthenticationSchemeRegistration> AuthenticationSchemes
    {
        get
        {
            lock (_gate)
            {
                return _authenticationSchemes.ToArray();
            }
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="registration"/> is <see langword="null"/>.</exception>
    public void AddMiddleware(RuntimeMiddlewareRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        lock (_gate)
        {
            _middleware.Add(registration);
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="registration"/> is <see langword="null"/>.</exception>
    public void AddDelegatingHandler(RuntimeDelegatingHandlerRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        lock (_gate)
        {
            _delegatingHandlers.Add(registration);
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="registration"/> is <see langword="null"/>.</exception>
    public void AddAuthenticationScheme(RuntimeAuthenticationSchemeRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        lock (_gate)
        {
            _authenticationSchemes.Add(registration);
        }
    }
}
