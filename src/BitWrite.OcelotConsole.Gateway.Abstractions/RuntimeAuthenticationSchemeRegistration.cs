using BitWrite.OcelotConsole.Plugin.Abstractions;
namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Registers an authentication scheme supplied by a Runtime Plugin.
/// </summary>
/// <remarks>
/// The handler and options types are resolved by the Gateway host. The contract
/// does not expose ASP.NET Core authentication types. The host validates the
/// handler/options contract and rejects duplicate scheme names.
/// </remarks>
public sealed record RuntimeAuthenticationSchemeRegistration
{
    /// <summary>
    /// Initializes an authentication scheme registration.
    /// </summary>
    /// <param name="scheme">The unique scheme name.</param>
    /// <param name="handlerType">The authentication handler type.</param>
    /// <param name="optionsType">The optional authentication options type.</param>
    /// <param name="order">The relative order among authentication schemes.</param>
    /// <exception cref="ArgumentException">
    /// <paramref name="scheme"/> is empty or whitespace, or a type is not a class.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="handlerType"/> is <see langword="null"/>.</exception>
    public RuntimeAuthenticationSchemeRegistration(
        string scheme,
        Type handlerType,
        Type? optionsType = null,
        int order = 0)
    {
        if (string.IsNullOrWhiteSpace(scheme))
        {
            throw new ArgumentException("An authentication scheme name is required.", nameof(scheme));
        }

        ArgumentNullException.ThrowIfNull(handlerType);

        if (!handlerType.IsClass)
        {
            throw new ArgumentException("An authentication handler type must be a class.", nameof(handlerType));
        }

        if (optionsType is not null && !optionsType.IsClass)
        {
            throw new ArgumentException("Authentication options type must be a class.", nameof(optionsType));
        }

        Scheme = scheme;
        HandlerType = handlerType;
        OptionsType = optionsType;
        Order = order;
    }

    /// <summary>
    /// The unique scheme name.
    /// </summary>
    public string Scheme { get; }

    /// <summary>
    /// The authentication handler type.
    /// </summary>
    public Type HandlerType { get; }

    /// <summary>
    /// The optional authentication options type.
    /// </summary>
    public Type? OptionsType { get; }

    /// <summary>
    /// The relative order among authentication schemes.
    /// </summary>
    public int Order { get; }

    /// <summary>
    /// The Plugin that registered this scheme, or null for host-owned entries.
    /// </summary>
    internal PluginId? OwnerPluginId { get; init; }

    internal RuntimeAuthenticationSchemeRegistration WithOwner(PluginId ownerPluginId)
    {
        ArgumentNullException.ThrowIfNull(ownerPluginId);
        return this with { OwnerPluginId = ownerPluginId };
    }
}
