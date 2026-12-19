using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

/// <summary>
/// Registers or rotates a Gateway bootstrap secret fingerprint.
/// </summary>
/// <param name="GatewayId">The Gateway identity.</param>
/// <param name="Secret">The raw deployment-provisioned secret.</param>
/// <param name="Rotate">Whether replacing an existing fingerprint is authorized.</param>
/// <param name="InitiatedBy">The acting operator.</param>
public sealed record RegisterGatewayBootstrapSecretCommand(
    GatewayId GatewayId,
    GatewayNodeId GatewayNodeId,
    string Secret,
    bool Rotate,
    string InitiatedBy);

/// <summary>
/// Revokes a Gateway bootstrap fingerprint and its active session.
/// </summary>
/// <param name="GatewayId">The Gateway identity.</param>
/// <param name="InitiatedBy">The acting operator.</param>
public sealed record RevokeGatewayBootstrapSecretCommand(
    GatewayId GatewayId,
    GatewayNodeId GatewayNodeId,
    string InitiatedBy);

/// <summary>
/// Acquires a Runtime Session for one Gateway process startup.
/// </summary>
/// <param name="GatewayId">The Gateway identity.</param>
/// <param name="Secret">The raw bootstrap secret supplied in the request header.</param>
/// <param name="RegistrationGeneration">The expected registration generation.</param>
/// <param name="Nonce">The process-start nonce.</param>
/// <param name="SessionId">The proposed new session identity.</param>
public sealed record AcquireGatewaySessionCommand(
    GatewayId GatewayId,
    GatewayNodeId GatewayNodeId,
    string Secret,
    long RegistrationGeneration,
    string Nonce,
    string SessionId);
