using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Domain.Aggregates.Plugin;

/// <summary>
/// Control Plane registration for one stable Plugin identity and its validated
/// Manifest metadata.
/// </summary>
/// <remarks>
/// Registration does not assert package presence, Runtime registration,
/// initialization, compatibility, health, or active Release membership. Desired
/// Activation and configuration are owned by the PE-04 Activation profile and the
/// Gateway, Service, or Route settings.
/// </remarks>
public class Plugin
{
    private readonly List<DomainEvent> _domainEvents = new();

    public PluginId Id { get; private set; } = null!;
    public PluginRegistrationMetadata Metadata { get; private set; } = null!;
    public DateTimeOffset RegisteredAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public long RegistrationRevision { get; private set; }

    /// <summary>
    /// Durable lifecycle generation assigned by the registration repository.
    /// Null is permitted only before a new registration is persisted.
    /// </summary>
    public long? RegistrationIncarnation { get; private set; }

    public IReadOnlyList<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    private Plugin() { }

    public static Plugin Register(
        PluginId id,
        PluginRegistrationMetadata metadata,
        string correlationId = "")
    {
        if (id is null)
            throw new DomainException("Plugin id is required", "INVALID_PLUGIN_ID");

        ValidateMetadata(metadata);

        var now = DateTimeOffset.UtcNow;
        var plugin = new Plugin
        {
            Id = id,
            Metadata = metadata,
            RegisteredAt = now,
            UpdatedAt = now,
            RegistrationRevision = 1,
        };

        plugin.AddDomainEvent(new PluginRegistered(plugin.Id, metadata.Version));
        return plugin;
    }

    public static Plugin Reconstitute(
        PluginId id,
        PluginRegistrationMetadata metadata,
        DateTimeOffset registeredAt,
        DateTimeOffset updatedAt,
        long registrationIncarnation,
        long registrationRevision = 1)
    {
        if (id is null)
            throw new DomainException("Plugin id is required", "INVALID_PLUGIN_ID");

        ValidateMetadata(metadata);
        if (registrationIncarnation <= 0)
        {
            throw new DomainException(
                "Registration incarnation must be positive",
                "INVALID_REGISTRATION_INCARNATION");
        }

        return new Plugin
        {
            Id = id,
            Metadata = metadata,
            RegisteredAt = registeredAt,
            UpdatedAt = updatedAt,
            RegistrationRevision = registrationRevision,
            RegistrationIncarnation = registrationIncarnation,
        };
    }

    /// <summary>
    /// Replaces the registered Manifest metadata explicitly.
    /// </summary>
    /// <remarks>
    /// This is registration metadata replacement, not a Gateway package
    /// upgrade. Existing immutable Snapshots retain their captured lock.
    /// </remarks>
    public void ReplaceMetadata(PluginRegistrationMetadata metadata, string correlationId = "")
    {
        ValidateMetadata(metadata);

        if (metadata.Group != Metadata.Group)
        {
            throw new DomainException(
                $"Plugin '{Id.Value}' is registered in group '{Metadata.Group}' and cannot be moved to '{metadata.Group}' through metadata replacement.",
                "PLUGIN_GROUP_IMMUTABLE");
        }

        if (Fingerprint(Metadata) == Fingerprint(metadata))
        {
            return;
        }

        var previousVersion = Metadata.Version;
        Metadata = metadata;
        UpdatedAt = DateTimeOffset.UtcNow;
        RegistrationRevision++;

        AddDomainEvent(new PluginRegistrationMetadataUpdated(
            Id,
            previousVersion,
            metadata.Version));
    }

    /// <summary>
    /// Assigns the incarnation allocated atomically by the registration store.
    /// </summary>
    public void AssignRegistrationIncarnation(long registrationIncarnation)
    {
        if (registrationIncarnation <= 0)
        {
            throw new DomainException(
                "Registration incarnation must be positive",
                "INVALID_REGISTRATION_INCARNATION");
        }

        if (RegistrationIncarnation is not null)
        {
            throw new DomainException(
                "Registration incarnation is already assigned",
                "REGISTRATION_INCARNATION_ALREADY_ASSIGNED");
        }

        RegistrationIncarnation = registrationIncarnation;
    }

    public void Unregister(string correlationId = "")
    {
        AddDomainEvent(new PluginRegistrationRemoved(Id));
    }

    private static string Fingerprint(PluginRegistrationMetadata metadata) =>
        JsonSerializer.Serialize(metadata);

    private static void ValidateMetadata(PluginRegistrationMetadata? metadata)
    {
        if (metadata is null)
            throw new DomainException("Plugin Manifest metadata is required", "INVALID_PLUGIN_METADATA");

        if (string.IsNullOrWhiteSpace(metadata.ManifestVersion))
            throw new DomainException("Manifest version is required", "INVALID_MANIFEST_VERSION");

        if (string.IsNullOrWhiteSpace(metadata.Name))
            throw new DomainException("Plugin name is required", "INVALID_PLUGIN_NAME");

        if (string.IsNullOrWhiteSpace(metadata.Version))
            throw new DomainException("Plugin version is required", "INVALID_PLUGIN_VERSION");

        if (!Enum.IsDefined(metadata.Group))
            throw new DomainException($"Invalid Plugin group: {metadata.Group}", "INVALID_PLUGIN_GROUP");

        if (metadata.Compatibility is null)
            throw new DomainException("Plugin compatibility metadata is required", "INVALID_PLUGIN_COMPATIBILITY");
    }

    private void AddDomainEvent(DomainEvent domainEvent)
    {
        _domainEvents.Add(domainEvent);
    }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}
