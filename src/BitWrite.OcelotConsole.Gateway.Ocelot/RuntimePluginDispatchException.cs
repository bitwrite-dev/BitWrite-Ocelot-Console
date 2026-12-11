namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// The fail-closed signal raised when route-aware Plugin dispatch cannot
/// establish a usable Route identity or Route plan.
/// </summary>
/// <remarks>
/// It is thrown from a post-route hook so Ocelot's outer exception handler can
/// turn it into a failure response. The host never executes a fallback
/// ServiceRoute chain.
/// </remarks>
public sealed class RuntimePluginDispatchException : Exception
{
    /// <summary>Ocelot did not expose a usable branch-local Route key.</summary>
    public const string RouteIdentityMissing = "PLUGIN_DISPATCH_ROUTE_IDENTITY_MISSING";

    /// <summary>The applied plan has no entry for the matched Route.</summary>
    public const string RoutePlanMissing = "PLUGIN_DISPATCH_ROUTE_PLAN_MISSING";

    /// <summary>The applied plan uses an unsupported contract version.</summary>
    public const string UnsupportedPlanVersion = "PLUGIN_DISPATCH_PLAN_VERSION_UNSUPPORTED";

    /// <summary>
    /// Initializes the exception.
    /// </summary>
    /// <param name="code">The stable failure code.</param>
    /// <param name="message">A secret-free description.</param>
    public RuntimePluginDispatchException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>The stable failure code.</summary>
    public string Code { get; }
}
