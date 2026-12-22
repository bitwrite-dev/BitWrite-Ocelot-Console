using BitWrite.OcelotConsole.Domain.Exceptions;

namespace BitWrite.OcelotConsole.Application.Interfaces;

/// <summary>
/// Opaque lifecycle identity for one Plugin registration generation.
/// </summary>
public sealed record PluginRegistrationLifecycleToken
{
    public PluginRegistrationLifecycleToken(
        long registrationIncarnation,
        long registrationRevision)
    {
        if (registrationIncarnation <= 0)
        {
            throw new DomainException(
                "Registration incarnation must be positive",
                "INVALID_REGISTRATION_INCARNATION");
        }

        if (registrationRevision <= 0)
        {
            throw new DomainException(
                "Registration revision must be positive",
                "INVALID_REGISTRATION_REVISION");
        }

        RegistrationIncarnation = registrationIncarnation;
        RegistrationRevision = registrationRevision;
    }

    public long RegistrationIncarnation { get; }
    public long RegistrationRevision { get; }

    public override string ToString() =>
        $"inc-{RegistrationIncarnation}:rev-{RegistrationRevision}";
}
