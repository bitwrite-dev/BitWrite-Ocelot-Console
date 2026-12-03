namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A controlled registration surface for supported Gateway extension points.
/// </summary>
/// <remarks>
/// The Gateway host owns the final composition and must validate duplicates,
/// ordering, Route selection, and Ocelot-version compatibility before activation.
/// </remarks>
public interface IRuntimeExtensionRegistry
{
    /// <summary>
    /// Adds a middleware registration.
    /// </summary>
    /// <param name="registration">The middleware registration.</param>
    void AddMiddleware(RuntimeMiddlewareRegistration registration);

    /// <summary>
    /// Adds a delegating handler registration.
    /// </summary>
    /// <param name="registration">The handler registration.</param>
    void AddDelegatingHandler(RuntimeDelegatingHandlerRegistration registration);

    /// <summary>
    /// Adds an authentication scheme registration.
    /// </summary>
    /// <param name="registration">The authentication scheme registration.</param>
    void AddAuthenticationScheme(RuntimeAuthenticationSchemeRegistration registration);
}
