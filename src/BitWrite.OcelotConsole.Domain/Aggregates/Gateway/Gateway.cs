using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;

namespace BitWrite.OcelotConsole.Domain.Aggregates.Gateway;

/// <summary>
/// Gateway Aggregate Root - Identity & Management Association (§9A.2)
/// Represents a registered Ocelot gateway instance.
/// </summary>
public class Gateway
{
    private readonly List<DomainEvent> _domainEvents = new();
    private readonly Dictionary<PluginId, string> _pluginConfigurations = new();

    public GatewayId Id { get; private set; } = null!;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public RuntimeStatus Status { get; private set; } = RuntimeStatus.Disconnected;
    public Dictionary<string, string> Metadata { get; private set; } = new();
    public EnvironmentName Environment { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }
    public DateTimeOffset? LastHeartbeat { get; private set; }

    public IReadOnlyDictionary<PluginId, string> PluginConfigurations =>
        _pluginConfigurations;

    public IReadOnlyList<DomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    private Gateway() { }

    /// <summary>
    /// Factory method to register a new gateway.
    /// </summary>
    /// <remarks>
    /// The environment is not optional and is not defaulted. It is the environment this
    /// gateway serves, and it is what decides which published snapshot the gateway is
    /// allowed to take: a publication for a different environment is refused rather
    /// than followed, so a gateway cannot be handed another environment's routes
    /// (#529, #530).
    /// </remarks>
    public static Gateway Register(
        string name,
        string? description = null,
        EnvironmentName? environment = null,
        string correlationId = "",
        GatewayId? id = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("Gateway name cannot be empty", "INVALID_GATEWAY_NAME");

        var gateway = new Gateway
        {
            Id = id ?? GatewayId.New(),
            Name = name.Trim(),
            Description = description?.Trim(),
            Environment = environment ?? EnvironmentName.From("development"),
            Status = RuntimeStatus.Disconnected,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        gateway.AddDomainEvent(new GatewayRegistered(gateway.Id, gateway.Name, gateway.Description));
        return gateway;
    }

    /// <summary>
    /// Restores a gateway from storage, preserving its identity and timestamps.
    /// </summary>
    /// <remarks>
    /// Adapters must use this rather than <see cref="Register"/>. Register mints a
    /// new id and stamps fresh timestamps, so a read followed by a write wrote the
    /// row under a different key — and the next read of the original key found
    /// nothing, which surfaced as "gateway not found" on a save that had in fact
    /// appeared to succeed. Each save also left a duplicate row behind.
    /// <para>
    /// No event is raised: nothing happened, the row already existed.
    /// </para>
    /// </remarks>
    public static Gateway Reconstitute(
        GatewayId id,
        string name,
        string? description,
        RuntimeStatus status,
        EnvironmentName environment,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        DateTimeOffset? lastHeartbeat = null,
        IReadOnlyDictionary<PluginId, string>? pluginConfigurations = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("Gateway name cannot be empty", "INVALID_GATEWAY_NAME");

        var gateway = new Gateway
        {
            Id = id,
            Name = name.Trim(),
            Description = description,
            Status = status,
            Environment = environment,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
            LastHeartbeat = lastHeartbeat
        };

        foreach (var pair in pluginConfigurations ?? new Dictionary<PluginId, string>())
        {
            if (!string.IsNullOrWhiteSpace(pair.Value))
                gateway._pluginConfigurations[pair.Key] = pair.Value;
        }

        return gateway;
    }

    /// <summary>
    /// Changes the environment this gateway serves.
    /// </summary>
    /// <remarks>
    /// A gateway that changes environment stops serving the configuration it had and
    /// waits for a publication it is allowed to take. The change is permanent until
    /// something changes it back, and it is recorded because an operator who did not
    /// mean it needs to be able to see that they did.
    /// </remarks>
    public void SetEnvironment(EnvironmentName environment)
    {
        var oldEnvironment = Environment;
        Environment = environment;
        UpdatedAt = DateTimeOffset.UtcNow;

        if (oldEnvironment != environment)
        {
            AddDomainEvent(new GatewayEnvironmentChanged(Id, oldEnvironment.Value, environment.Value));
        }
    }

    /// <summary>
    /// Gets the desired Gateway-scope configuration for one Plugin.
    /// </summary>
    public string? GetPluginConfiguration(PluginId pluginId) =>
        _pluginConfigurations.TryGetValue(pluginId, out var configuration)
            ? configuration
            : null;

    /// <summary>
    /// Sets the desired Gateway-scope configuration for one Plugin.
    /// </summary>
    /// <remarks>
    /// This is desired configuration for the logical Gateway deployment, not a
    /// per-Node setting and not package presence. A blank value removes it.
    /// </remarks>
    public void SetPluginConfiguration(
        PluginId pluginId,
        string? configuration,
        string correlationId = "")
    {
        if (pluginId is null)
            throw new DomainException("Plugin id is required", "INVALID_PLUGIN_ID");

        if (string.IsNullOrWhiteSpace(configuration))
            _pluginConfigurations.Remove(pluginId);
        else
            _pluginConfigurations[pluginId] = configuration;

        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Updates gateway metadata.
    /// </summary>
    public void UpdateMetadata(string key, string value)
    {
        if (string.IsNullOrWhiteSpace(key))
            throw new DomainException("Metadata key cannot be empty", "INVALID_METADATA_KEY");

        Metadata[key.Trim()] = value;
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Removes a metadata entry.
    /// </summary>
    public void RemoveMetadata(string key)
    {
        if (Metadata.Remove(key))
        {
            UpdatedAt = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>
    /// Sets gateway status.
    /// </summary>
    public void SetStatus(RuntimeStatus newStatus, string correlationId = "")
    {
        var oldStatus = Status.Value;
        Status = newStatus;
        UpdatedAt = DateTimeOffset.UtcNow;
        LastHeartbeat = DateTimeOffset.UtcNow;

        if (oldStatus != newStatus.Value)
        {
            AddDomainEvent(new GatewayStatusChanged(Id, oldStatus, newStatus.Value));
        }
    }

    /// <summary>
    /// Updates gateway name.
    /// </summary>
    public void UpdateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new DomainException("Gateway name cannot be empty", "INVALID_GATEWAY_NAME");

        Name = name.Trim();
        UpdatedAt = DateTimeOffset.UtcNow;

        AddDomainEvent(new GatewayUpdated(Id, Name, Description));
    }

    /// <summary>
    /// Updates gateway description.
    /// </summary>
    public void UpdateDescription(string? description)
    {
        Description = description?.Trim();
        UpdatedAt = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Marks the gateway for removal.
    /// </summary>
    /// <remarks>
    /// Deletion is refused once a publication has been addressed to this
    /// gateway, because <c>Publication.GatewayStates</c> is keyed by
    /// <see cref="GatewayId"/> and the history would refer to a gateway that no
    /// longer exists. The check is on the caller because the aggregate cannot see
    /// publications.
    /// <para>
    /// The refusal lives here rather than in a use case so there is no other way
    /// to reach a deletion — this aggregate had no delete at all, and the
    /// repository method that would have removed one was never called.
    /// </para>
    /// </remarks>
    /// <param name="hasBeenPublishedTo">
    /// True when any publication has carried this gateway's id.
    /// </param>
    /// <exception cref="DomainException">
    /// When the gateway has already been a publication target.
    /// </exception>
    public void Delete(bool hasBeenPublishedTo, string correlationId = "")
    {
        if (hasBeenPublishedTo)
        {
            throw new DomainException(
                "A gateway that has been published to cannot be deleted, because publication history refers to it",
                "GATEWAY_HAS_PUBLICATION_HISTORY");
        }

        UpdatedAt = DateTimeOffset.UtcNow;
        AddDomainEvent(new GatewayDeleted(Id, Name));
    }

    /// <summary>
    /// Checks if gateway is healthy.
    /// </summary>
    public bool IsHealthy => Status.IsHealthy;

    /// <summary>
    /// Checks if gateway is degraded.
    /// </summary>
    public bool IsDegraded => Status.IsDegraded;

    private void AddDomainEvent(DomainEvent domainEvent)
    {
        _domainEvents.Add(domainEvent);
    }

    public void ClearDomainEvents()
    {
        _domainEvents.Clear();
    }
}
