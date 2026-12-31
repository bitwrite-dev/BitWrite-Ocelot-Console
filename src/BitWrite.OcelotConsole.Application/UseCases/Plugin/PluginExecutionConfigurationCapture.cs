using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

/// <summary>
/// One Ocelot Route captured for plan construction.
/// </summary>
public sealed record CapturedRoute(
    string RouteKey,
    string ServiceId,
    IReadOnlyList<PluginBinding> PluginBindings);

/// <summary>
/// One Service captured for plan construction.
/// </summary>
public sealed record CapturedService(
    string ServiceId,
    IReadOnlyList<PluginBinding> PluginBindings);

/// <summary>
/// One registered Plugin with the metadata the plan needs.
/// </summary>
public sealed record CapturedPlugin(
    PluginId PluginId,
    PluginGroup Group,
    string? PackageVersion,
    string? ContentDigest,
    string? GatewayConfiguration,
    ConfigurationSchema? RouteSchema,
    ConfigurationSchema? ServiceSchema,
    ConfigurationSchema? GatewaySchema,
    IReadOnlyList<string> Provides,
    IReadOnlyList<string> Requires,
    IReadOnlyList<string> SupportedOcelotVersions,
    string? PluginDefaultConfiguration = null);

/// <summary>
/// One immutable capture of every input the Execution Plan builder needs.
/// </summary>
/// <remarks>
/// <para>
/// The capture is the port between the PE-05.02-owned configuration-revision
/// capture and this builder. PE-04.06 defines and consumes the shape; it does
/// not implement revision assignment, atomic capture, pending-change tracking,
/// or Snapshot eligibility. A repository-backed provider of this capture is
/// therefore not part of PE-04.06 and its integration is blocked on PE-05.02.
/// </para>
/// <para>
/// The builder is a deterministic, side-effect-free function over this value. It
/// never reads mutable repositories.
/// </para>
/// </remarks>
public sealed record PluginExecutionConfigurationCapture
{
    /// <summary>The committed configuration revision this capture belongs to.</summary>
    public required string SourceRevision { get; init; }

    /// <summary>The managed Gateway deployment identity.</summary>
    public required string GatewayDeploymentId { get; init; }

    /// <summary>The Gateway-root activation settings and both order lists.</summary>
    public required PluginActivationProfile ActivationProfile { get; init; }

    /// <summary>Every Ocelot-published Route with its Service and bindings.</summary>
    public required IReadOnlyList<CapturedRoute> Routes { get; init; }

    /// <summary>Every Service with its bindings.</summary>
    public required IReadOnlyList<CapturedService> Services { get; init; }

    /// <summary>Every registered Plugin with the metadata needed for validation.</summary>
    public required IReadOnlyList<CapturedPlugin> Plugins { get; init; }
}
