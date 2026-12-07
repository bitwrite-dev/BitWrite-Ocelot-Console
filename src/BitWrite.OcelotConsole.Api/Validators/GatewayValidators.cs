using BitWrite.OcelotConsole.Api.DTOs;
using FluentValidation;

namespace BitWrite.OcelotConsole.Api.Validators;

public class CreateGatewayRequestValidator : AbstractValidator<CreateGatewayRequest>
{
    public CreateGatewayRequestValidator()
    {
        RuleFor(x => x.Name)
            .NotEmpty()
            .MaximumLength(200);

        RuleFor(x => x.Description)
            .MaximumLength(1000);
    }
}

public class UpdateGatewayRequestValidator : AbstractValidator<UpdateGatewayRequest>
{
    public UpdateGatewayRequestValidator()
    {
        RuleFor(x => x.Name)
            .MaximumLength(200)
            .When(x => x.Name != null);

        RuleFor(x => x.Description)
            .MaximumLength(1000)
            .When(x => x.Description != null);
    }
}

public class UpdateGatewayStatusRequestValidator : AbstractValidator<UpdateGatewayStatusRequest>
{
    public UpdateGatewayStatusRequestValidator()
    {
        RuleFor(x => x.Status)
            .NotEmpty()
            .Must(status => new[] { "Active", "Inactive", "Maintenance" }.Contains(status))
            .WithMessage("Status must be one of: Active, Inactive, Maintenance");

        RuleFor(x => x).Must(x =>
                x.RegistrationGeneration is null &&
                x.SessionId is null &&
                x.SessionToken is null
                ? true
                : x.RegistrationGeneration is not null &&
                  !string.IsNullOrWhiteSpace(x.SessionId) &&
                  x.SessionToken is not null)
            .WithMessage("A session-aware heartbeat requires all session credentials.");
    }
}

public class RegisterGatewayBootstrapSecretRequestValidator
    : AbstractValidator<RegisterGatewayBootstrapSecretRequest>
{
    public RegisterGatewayBootstrapSecretRequestValidator()
    {
        RuleFor(x => x.Secret).NotEmpty();
    }
}

public class AcquireGatewaySessionRequestValidator : AbstractValidator<AcquireGatewaySessionRequest>
{
    public AcquireGatewaySessionRequestValidator()
    {
        RuleFor(x => x.RegistrationGeneration).GreaterThan(0);
        RuleFor(x => x.Nonce).NotEmpty();
        RuleFor(x => x.SessionId).NotEmpty();
    }
}
