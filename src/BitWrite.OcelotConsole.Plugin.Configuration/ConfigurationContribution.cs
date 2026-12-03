using System.Text.Json;

namespace BitWrite.OcelotConsole.Plugin.Configuration;

/// <summary>
/// One logical contribution produced by a Configuration Capability.
/// </summary>
/// <param name="Key">The stable logical contribution key.</param>
/// <param name="Value">The contribution payload.</param>
/// <param name="MergeBehavior">How the payload is combined with existing output.</param>
/// <remarks>
/// The payload is Plugin-specific JSON, not an Ocelot object. The Control Plane
/// adapter maps supported keys and values to version-specific Ocelot output.
/// </remarks>
public sealed record ConfigurationContribution(
    ConfigurationContributionKey Key,
    JsonElement Value,
    ConfigurationMergeBehavior MergeBehavior = ConfigurationMergeBehavior.Replace);
