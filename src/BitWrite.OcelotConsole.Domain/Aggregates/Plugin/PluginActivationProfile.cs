using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;

namespace BitWrite.OcelotConsole.Domain.Aggregates.Plugin;

/// <summary>
/// The Control-Plane-owned activation settings that do not belong to a Service
/// or Route, plus the administrator-maintained Plugin order lists.
/// </summary>
/// <remarks>
/// <para>
/// This singleton holds the <c>Global</c> and <c>Gateway</c> activation
/// bindings and the two independent administrator order lists. Service and
/// Route activation bindings live on their own aggregates. It is deliberately
/// not part of <c>GlobalConfiguration</c>: <c>Global</c> is an activation
/// scope, while <c>GlobalConfiguration</c> is an Ocelot contribution target.
/// </para>
/// <para>
/// The Gateway Plugin order and the one shared ServiceRoute Plugin order are
/// independent lists. Entries are validated for execution by the application
/// validator; this aggregate only enforces structural invariants (no nulls, no
/// duplicates).
/// </para>
/// </remarks>
public class PluginActivationProfile
{
    private readonly List<PluginActivationBinding> _globalBindings = new();
    private readonly List<PluginActivationBinding> _gatewayBindings = new();
    private readonly List<PluginId> _gatewayPluginOrder = new();
    private readonly List<PluginId> _serviceRoutePluginOrder = new();
    private readonly Dictionary<PluginId, string> _gatewayPluginConfigurations = new();

    /// <summary>
    /// Explicit activation at the Global root scope.
    /// </summary>
    public IReadOnlyList<PluginActivationBinding> GlobalBindings => _globalBindings.AsReadOnly();

    /// <summary>
    /// Explicit activation at the Gateway scope.
    /// </summary>
    public IReadOnlyList<PluginActivationBinding> GatewayBindings => _gatewayBindings.AsReadOnly();

    /// <summary>
    /// The administrator-maintained order of Gateway Plugins.
    /// </summary>
    public IReadOnlyList<PluginId> GatewayPluginOrder => _gatewayPluginOrder.AsReadOnly();

    /// <summary>
    /// The one shared administrator-maintained order of ServiceRoute Plugins.
    /// </summary>
    public IReadOnlyList<PluginId> ServiceRoutePluginOrder => _serviceRoutePluginOrder.AsReadOnly();

    /// <summary>
    /// Environment-wide Gateway-scope configuration, keyed by Plugin.
    /// </summary>
    /// <remarks>
    /// This is desired configuration for the Environment, not per-Gateway
    /// override state and not Runtime observation. It is independent of
    /// Activation.
    /// </remarks>
    public IReadOnlyDictionary<PluginId, string> GatewayPluginConfigurations =>
        _gatewayPluginConfigurations;

    /// <summary>
    /// Whether this profile has changed since a snapshot last captured it.
    /// </summary>
    public bool IsDraft { get; private set; }

    /// <summary>Monotonic revision for optimistic concurrency.</summary>
    public long Revision { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    private PluginActivationProfile() { }

    public static PluginActivationProfile Create()
    {
        var now = DateTimeOffset.UtcNow;
        return new PluginActivationProfile
        {
            IsDraft = true,
            Revision = 1,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    /// <summary>
    /// Restores the profile from storage without raising change state.
    /// </summary>
    public static PluginActivationProfile Reconstitute(
        IEnumerable<PluginActivationBinding>? globalBindings,
        IEnumerable<PluginActivationBinding>? gatewayBindings,
        IEnumerable<PluginId>? gatewayPluginOrder,
        IEnumerable<PluginId>? serviceRoutePluginOrder,
        bool isDraft,
        DateTimeOffset createdAt,
        DateTimeOffset updatedAt,
        IEnumerable<KeyValuePair<PluginId, string>>? gatewayPluginConfigurations = null,
        long revision = 1)
    {
        var profile = new PluginActivationProfile
        {
            IsDraft = isDraft,
            Revision = revision,
            CreatedAt = createdAt,
            UpdatedAt = updatedAt,
        };

        foreach (var binding in globalBindings ?? [])
        {
            profile.ValidateBinding(PluginActivationScope.Global, binding);
            EnsureNoDuplicate(profile._globalBindings, PluginActivationScope.Global, binding);
            profile._globalBindings.Add(binding);
        }

        foreach (var binding in gatewayBindings ?? [])
        {
            profile.ValidateBinding(PluginActivationScope.Gateway, binding);
            EnsureNoDuplicate(profile._gatewayBindings, PluginActivationScope.Gateway, binding);
            profile._gatewayBindings.Add(binding);
        }

        profile._gatewayPluginOrder.AddRange(ValidateOrder(gatewayPluginOrder, "Gateway"));
        profile._serviceRoutePluginOrder.AddRange(ValidateOrder(serviceRoutePluginOrder, "ServiceRoute"));

        foreach (var pair in gatewayPluginConfigurations ?? [])
        {
            if (pair.Key is not null && !string.IsNullOrWhiteSpace(pair.Value))
                profile._gatewayPluginConfigurations[pair.Key] = pair.Value;
        }

        return profile;
    }

    /// <summary>
    /// Sets the explicit activation state of a Plugin at Global or Gateway scope.
    /// </summary>
    /// <remarks>
    /// Service and Route activation is stored on the Service and Route aggregates.
    /// </remarks>
    public void SetActivation(
        PluginActivationScope scope,
        PluginId pluginId,
        PluginActivation activation)
    {
        var target = BindingsFor(scope);
        var binding = new PluginActivationBinding(pluginId, activation);
        ValidateBinding(scope, binding);

        var index = target.FindIndex(existing =>
            string.Equals(existing.PluginId.Value, pluginId.Value, StringComparison.Ordinal));

        if (index >= 0)
        {
            if (target[index] == binding)
                return;

            target[index] = binding;
        }
        else
        {
            target.Add(binding);
        }

        MarkDirty();
    }

    public void RemoveActivation(PluginActivationScope scope, PluginId pluginId)
    {
        var target = BindingsFor(scope);
        if (target.RemoveAll(binding =>
                string.Equals(binding.PluginId.Value, pluginId.Value, StringComparison.Ordinal)) > 0)
        {
            MarkDirty();
        }
    }

    /// <summary>
    /// The explicit binding at a scope, or null when the scope has no opinion.
    /// </summary>
    public PluginActivationBinding? Find(PluginActivationScope scope, PluginId pluginId) =>
        BindingsFor(scope).FirstOrDefault(binding =>
            string.Equals(binding.PluginId.Value, pluginId.Value, StringComparison.Ordinal));

    /// <summary>
    /// Sets the Environment-wide Gateway-scope configuration for one Plugin.
    /// </summary>
    public void SetGatewayPluginConfiguration(PluginId pluginId, string? configuration)
    {
        if (pluginId is null)
            throw new DomainException("Plugin id is required", "INVALID_PLUGIN_ID");

        var changed = string.IsNullOrWhiteSpace(configuration)
            ? _gatewayPluginConfigurations.Remove(pluginId)
            : !_gatewayPluginConfigurations.TryGetValue(pluginId, out var current) ||
              !string.Equals(current, configuration, StringComparison.Ordinal);

        if (string.IsNullOrWhiteSpace(configuration))
        {
            if (!changed)
                return;
        }
        else
        {
            if (!changed)
                return;
            _gatewayPluginConfigurations[pluginId] = configuration;
        }

        MarkDirty();
    }

    /// <summary>The Environment-wide Gateway-scope configuration for one Plugin.</summary>
    public string? GetGatewayPluginConfiguration(PluginId pluginId) =>
        _gatewayPluginConfigurations.TryGetValue(pluginId, out var configuration)
            ? configuration
            : null;

    public void SetGatewayPluginOrder(IReadOnlyList<PluginId>? order)
    {
        var validated = ValidateOrder(order, "Gateway");
        if (_gatewayPluginOrder.SequenceEqual(validated))
            return;

        _gatewayPluginOrder.Clear();
        _gatewayPluginOrder.AddRange(validated);
        MarkDirty();
    }

    public void SetServiceRoutePluginOrder(IReadOnlyList<PluginId>? order)
    {
        var validated = ValidateOrder(order, "ServiceRoute");
        if (_serviceRoutePluginOrder.SequenceEqual(validated))
            return;

        _serviceRoutePluginOrder.Clear();
        _serviceRoutePluginOrder.AddRange(validated);
        MarkDirty();
    }

    /// <summary>
    /// Marks this profile as captured by the snapshot being created.
    /// </summary>
    public void MarkAsCaptured(string correlationId = "") => IsDraft = false;

    private List<PluginActivationBinding> BindingsFor(PluginActivationScope scope) => scope switch
    {
        PluginActivationScope.Global => _globalBindings,
        PluginActivationScope.Gateway => _gatewayBindings,
        _ => throw new DomainException(
            $"Scope '{scope}' is stored on the Service or Route aggregate, not the activation profile",
            "UNSUPPORTED_ACTIVATION_SCOPE"),
    };

    private void ValidateBinding(PluginActivationScope scope, PluginActivationBinding binding)
    {
        if (binding is null || binding.PluginId is null)
            throw new DomainException("An activation binding must name a Plugin", "INVALID_ACTIVATION_BINDING");

        if (!Enum.IsDefined(binding.Activation))
            throw new DomainException(
                $"Activation state '{binding.Activation}' is not supported",
                "INVALID_ACTIVATION_STATE");

        if (scope == PluginActivationScope.Global && binding.Activation == PluginActivation.Inherit)
            throw new DomainException(
                "Global activation cannot be Inherit: it is the root scope with no parent",
                "INVALID_GLOBAL_ACTIVATION");

    }

    private static void EnsureNoDuplicate(
        IReadOnlyList<PluginActivationBinding> target,
        PluginActivationScope scope,
        PluginActivationBinding binding)
    {
        if (target.Any(existing =>
                string.Equals(existing.PluginId.Value, binding.PluginId.Value, StringComparison.Ordinal)))
        {
            throw new DomainException(
                $"Plugin '{binding.PluginId.Value}' already has an activation binding at scope '{scope}'",
                "DUPLICATE_ACTIVATION_BINDING");
        }
    }


    private static IReadOnlyList<PluginId> ValidateOrder(
        IEnumerable<PluginId>? order,
        string listName)
    {
        if (order is null)
        {
            return [];
        }

        var result = new List<PluginId>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var pluginId in order)
        {
            if (pluginId is null)
                throw new DomainException(
                    $"The {listName} Plugin order cannot contain a null Plugin ID",
                    "INVALID_PLUGIN_ORDER");

            if (!seen.Add(pluginId.Value))
                throw new DomainException(
                    $"Plugin '{pluginId.Value}' appears more than once in the {listName} Plugin order",
                    "DUPLICATE_PLUGIN_ORDER_ENTRY");

            result.Add(pluginId);
        }

        return result;
    }

    private void MarkDirty()
    {
        Revision++;
        UpdatedAt = DateTimeOffset.UtcNow;
        IsDraft = true;
    }
}
