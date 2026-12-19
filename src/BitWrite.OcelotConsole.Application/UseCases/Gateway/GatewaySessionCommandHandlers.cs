using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Application.UseCases.Gateway;

/// <summary>
/// Registers or rotates a Gateway bootstrap secret fingerprint.
/// </summary>
public sealed class RegisterGatewayBootstrapSecretCommandHandler
{
    private readonly IGatewaySessionRepository _sessions;
    private readonly GatewayBootstrapOptions _options;
    private readonly IDomainEventDispatcher _events;
    private readonly IEnvironmentContext _environmentContext;

    public RegisterGatewayBootstrapSecretCommandHandler(
        IGatewaySessionRepository sessions,
        GatewayBootstrapOptions options,
        IDomainEventDispatcher events,
        IEnvironmentContext environmentContext)
    {
        _sessions = sessions;
        _options = options;
        _events = events;
        _environmentContext = environmentContext;
    }

    public async Task<bool> HandleAsync(
        RegisterGatewayBootstrapSecretCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!_options.HasPepper)
        {
            throw new DomainException(
                "Gateway bootstrap secret pepper is not configured.",
                "GATEWAY_BOOTSTRAP_PEPPER_MISSING");
        }

        if (!GatewayBootstrapSecret.TryDecode(command.Secret, out var bytes))
        {
            throw new DomainException(
                "Bootstrap secret must be Base64URL-encoded and decode to at least 32 bytes.",
                "GATEWAY_BOOTSTRAP_SECRET_INVALID");
        }

        var fingerprint = GatewayBootstrapSecret.ComputeFingerprint(bytes, _options.Pepper);
        var stored = await _sessions.RegisterSecretAsync(
            command.GatewayId,
            _environmentContext.Current,
            fingerprint,
            command.Rotate,
            cancellationToken);

        if (!stored)
        {
            throw new DomainException(
                "A bootstrap fingerprint is already registered; rotation must be authorized explicitly.",
                "GATEWAY_BOOTSTRAP_SECRET_ALREADY_CONFLICT");
        }

        await DispatchAuditAsync(command.InitiatedBy, command.GatewayId, command.Rotate, cancellationToken);
        return true;
    }

    private async Task DispatchAuditAsync(
        string actor,
        Domain.ValueObjects.Identity.GatewayId gatewayId,
        bool rotated,
        CancellationToken cancellationToken)
    {
        await _events.DispatchAsync(
            new AuditRecorded(
                actor,
                rotated ? "RotateGatewayBootstrapSecret" : "RegisterGatewayBootstrapSecret",
                "Gateway",
                gatewayId.Value.ToString(),
                "Success"),
            cancellationToken);
    }
}

/// <summary>
/// Revokes a Gateway bootstrap fingerprint and its active session.
/// </summary>
public sealed class RevokeGatewayBootstrapSecretCommandHandler
{
    private readonly IGatewaySessionRepository _sessions;
    private readonly IDomainEventDispatcher _events;
    private readonly IEnvironmentContext _environmentContext;

    public RevokeGatewayBootstrapSecretCommandHandler(
        IGatewaySessionRepository sessions,
        IDomainEventDispatcher events,
        IEnvironmentContext environmentContext)
    {
        _sessions = sessions;
        _events = events;
        _environmentContext = environmentContext;
    }

    public async Task<bool> HandleAsync(
        RevokeGatewayBootstrapSecretCommand command,
        CancellationToken cancellationToken = default)
    {
        var revoked = await _sessions.RevokeSecretAsync(
            command.GatewayId,
            _environmentContext.Current,
            cancellationToken);
        if (!revoked)
        {
            throw new NotFoundException("Gateway", command.GatewayId.Value.ToString());
        }

        await _events.DispatchAsync(
            new AuditRecorded(
                command.InitiatedBy,
                "RevokeGatewayBootstrapSecret",
                "Gateway",
                command.GatewayId.Value.ToString(),
                "Success"),
            cancellationToken);

        return true;
    }
}

/// <summary>
/// Acquires a Gateway Runtime Session.
/// </summary>
public sealed class AcquireGatewaySessionCommandHandler
{
    private readonly IGatewaySessionRepository _sessions;
    private readonly GatewayBootstrapOptions _options;
    private readonly IDomainEventDispatcher _events;
    private readonly IEnvironmentContext _environmentContext;

    public AcquireGatewaySessionCommandHandler(
        IGatewaySessionRepository sessions,
        GatewayBootstrapOptions options,
        IDomainEventDispatcher events,
        IEnvironmentContext environmentContext)
    {
        _sessions = sessions;
        _options = options;
        _events = events;
        _environmentContext = environmentContext;
    }

    public async Task<GatewaySessionAcquisitionResult> HandleAsync(
        AcquireGatewaySessionCommand command,
        CancellationToken cancellationToken = default)
    {
        if (!_options.HasPepper)
        {
            throw new DomainException(
                "Gateway bootstrap secret pepper is not configured.",
                "GATEWAY_BOOTSTRAP_PEPPER_MISSING");
        }

        if (!GatewayBootstrapSecret.TryDecode(command.Secret, out var bytes))
        {
            throw new DomainException(
                "Bootstrap secret must be Base64URL-encoded and decode to at least 32 bytes.",
                "GATEWAY_BOOTSTRAP_SECRET_INVALID");
        }

        var state = await _sessions.GetAsync(
            command.GatewayId,
            _environmentContext.Current,
            cancellationToken);
        var fingerprint = GatewayBootstrapSecret.ComputeFingerprint(bytes, _options.Pepper);

        if (state is null)
        {
            throw new NotFoundException("Gateway", command.GatewayId.Value.ToString());
        }

        if (!GatewayBootstrapSecret.FingerprintEquals(fingerprint, state.BootstrapFingerprint))
        {
            throw new UnauthorizedAccessException("The Gateway bootstrap secret is not valid.");
        }

        var result = await _sessions.AcquireSessionAsync(
            command.GatewayId,
            _environmentContext.Current,
            fingerprint,
            command.RegistrationGeneration,
            command.Nonce,
            command.SessionId,
            cancellationToken);

        if (!result.Succeeded)
        {
            throw new DomainException(
                $"Gateway session acquisition was rejected: {result.RejectedCode}.",
                result.RejectedCode ?? "GATEWAY_SESSION_CONFLICT");
        }

        await _events.DispatchAsync(
            new AuditRecorded(
                "gateway-runtime",
                "AcquireGatewaySession",
                "Gateway",
                command.GatewayId.Value.ToString(),
                "Success"),
            cancellationToken);

        return result;
    }
}
