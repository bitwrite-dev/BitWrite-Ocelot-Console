namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// Applies response metadata overrides to the downstream response for the
/// current Route branch before the Ocelot host copies it to the client response.
/// </summary>
/// <remarks>
/// The Gateway host supplies a request-local implementation to Runtime Plugin
/// middleware at route-aware pipeline stages. Implementations must preserve the
/// downstream content and any response headers not explicitly overridden.
/// </remarks>
public interface IRuntimeDownstreamResponseModifier
{
    /// <summary>
    /// Applies an optional status-code override and response-header replacements.
    /// </summary>
    /// <param name="statusCode">The replacement status code, or null to preserve the downstream status.</param>
    /// <param name="headers">Headers to replace by name.</param>
    void Apply(int? statusCode, IReadOnlyDictionary<string, string> headers);
}
