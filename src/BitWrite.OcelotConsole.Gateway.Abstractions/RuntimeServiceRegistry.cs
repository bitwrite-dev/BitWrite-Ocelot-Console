using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions;

/// <summary>
/// A thread-safe buffer of service registrations requested by Runtime
/// Capabilities.
/// </summary>
/// <remarks>
/// <para>
/// The registry validates every descriptor as it is added and rejects
/// duplicate service types and unsupported registration shapes with a
/// structured <see cref="RuntimePluginRegistrationException"/> before the
/// descriptor is accepted, as required by <see cref="IRuntimeServiceRegistry"/>.
/// </para>
/// <para>
/// The registry only buffers. The Gateway host translates accepted descriptors
/// into its own service container while the container is still mutable; the
/// Gateway.Ocelot package provides that translation.
/// </para>
/// </remarks>
public sealed class RuntimeServiceRegistry : IRuntimeServiceRegistry
{
    private readonly object _gate = new();
    private readonly List<RuntimeServiceDescriptor> _descriptors = [];

    /// <summary>
    /// Gets a snapshot of the accepted service descriptors in registration order.
    /// </summary>
    /// <remarks>Each access returns a new snapshot; callers cannot mutate the registry through it.</remarks>
    public IReadOnlyList<RuntimeServiceDescriptor> Descriptors
    {
        get
        {
            lock (_gate)
            {
                return _descriptors.ToArray();
            }
        }
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="descriptor"/> is <see langword="null"/>.</exception>
    /// <exception cref="RuntimePluginRegistrationException">
    /// The descriptor is malformed or its service type is already registered.
    /// </exception>
    public void Add(RuntimeServiceDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        var rejection = Validate(descriptor);
        if (rejection is not null)
        {
            throw new RuntimePluginRegistrationException([rejection]);
        }

        lock (_gate)
        {
            if (_descriptors.Any(existing => existing.ServiceType == descriptor.ServiceType))
            {
                throw new RuntimePluginRegistrationException(
                [
                    new PluginDiagnostic(
                        PluginDiagnosticCodes.DuplicateRuntimeService,
                        DiagnosticSeverity.Error,
                        DiagnosticStage.Registration,
                        $"Service type '{descriptor.ServiceType.FullName}' is already registered by a Runtime Capability. Service types must be unique across registered Capabilities."),
                ]);
            }

            _descriptors.Add(descriptor);
        }
    }

    private static PluginDiagnostic? Validate(RuntimeServiceDescriptor descriptor)
    {
        if (descriptor.ServiceType is null)
        {
            return new PluginDiagnostic(
                PluginDiagnosticCodes.InvalidRuntimeService,
                DiagnosticSeverity.Error,
                DiagnosticStage.Registration,
                "A Runtime service registration must declare a service type.");
        }

        if (!Enum.IsDefined(typeof(RuntimeServiceLifetime), descriptor.Lifetime))
        {
            return new PluginDiagnostic(
                PluginDiagnosticCodes.InvalidRuntimeService,
                DiagnosticSeverity.Error,
                DiagnosticStage.Registration,
                $"Service lifetime '{descriptor.Lifetime}' is not supported for service type '{descriptor.ServiceType.FullName}'.");
        }

        var shapeCount =
            (descriptor.ImplementationType is null ? 0 : 1) +
            (descriptor.Instance is null ? 0 : 1) +
            (descriptor.Factory is null ? 0 : 1);

        if (shapeCount != 1)
        {
            return new PluginDiagnostic(
                PluginDiagnosticCodes.InvalidRuntimeService,
                DiagnosticSeverity.Error,
                DiagnosticStage.Registration,
                $"A Runtime service registration for '{descriptor.ServiceType.FullName}' must supply exactly one of an implementation type, an instance, or a factory.");
        }

        return null;
    }
}
