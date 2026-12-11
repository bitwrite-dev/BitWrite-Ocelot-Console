using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Registers a middleware type at an approved Gateway pipeline stage.
/// </summary>
/// <remarks>
/// The middleware type is resolved by the Gateway host and must follow the host
/// adapter's documented middleware convention. The contract does not expose
/// ASP.NET Core or Ocelot types. Lower <see cref="Order"/> values run first; equal
/// order values are resolved deterministically by the host.
/// </remarks>
public sealed record RuntimeMiddlewareRegistration
{
    /// <summary>
    /// Initializes a middleware registration.
    /// </summary>
    /// <param name="stage">The approved pipeline stage.</param>
    /// <param name="middlewareType">The middleware type.</param>
    /// <param name="order">The relative order within the stage.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="stage"/> is not defined or <paramref name="middlewareType"/> is not a class.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="middlewareType"/> is <see langword="null"/>.</exception>
    public RuntimeMiddlewareRegistration(
        GatewayPipelineStage stage,
        Type middlewareType,
        int order = 0)
        : this(stage, middlewareType, order, null)
    {
    }

    private RuntimeMiddlewareRegistration(
        GatewayPipelineStage stage,
        Type middlewareType,
        int order,
        PluginId? ownerPluginId)
    {
        ArgumentNullException.ThrowIfNull(middlewareType);

        if (stage == GatewayPipelineStage.Unspecified ||
            !Enum.IsDefined(typeof(GatewayPipelineStage), stage))
        {
            throw new ArgumentException("A supported pipeline stage is required.", nameof(stage));
        }

        if (!middlewareType.IsClass)
        {
            throw new ArgumentException("A middleware type must be a class.", nameof(middlewareType));
        }

        Stage = stage;
        MiddlewareType = middlewareType;
        Order = order;
        OwnerPluginId = ownerPluginId;
    }

    /// <summary>
    /// The approved pipeline stage.
    /// </summary>
    public GatewayPipelineStage Stage { get; }

    /// <summary>
    /// The middleware type.
    /// </summary>
    public Type MiddlewareType { get; }

    /// <summary>
    /// The relative order within the stage, interpreted by the host as the
    /// intra-Plugin order of this owning Plugin's components.
    /// </summary>
    public int Order { get; }

    /// <summary>
    /// The Plugin that registered this middleware, or null for host-owned entries.
    /// </summary>
    internal PluginId? OwnerPluginId { get; }

    internal RuntimeMiddlewareRegistration WithOwner(PluginId ownerPluginId)
    {
        ArgumentNullException.ThrowIfNull(ownerPluginId);
        return new RuntimeMiddlewareRegistration(Stage, MiddlewareType, Order, ownerPluginId);
    }
}
