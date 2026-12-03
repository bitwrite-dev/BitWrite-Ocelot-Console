namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A controlled service-registration surface for Runtime Capabilities.
/// </summary>
/// <remarks>
/// The Gateway host owns the underlying service container. Implementations must
/// reject duplicate or unsupported registrations with a structured diagnostic
/// before the Gateway starts serving traffic.
/// </remarks>
public interface IRuntimeServiceRegistry
{
    /// <summary>
    /// Adds a service registration.
    /// </summary>
    /// <param name="descriptor">The service descriptor.</param>
    void Add(RuntimeServiceDescriptor descriptor);
}
