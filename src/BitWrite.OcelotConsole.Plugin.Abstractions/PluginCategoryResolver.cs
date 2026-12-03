namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Resolves a Plugin category from the hosts targeted by its Capabilities.
/// </summary>
public static class PluginCategoryResolver
{
    /// <summary>
    /// Resolves the category of a Plugin Manifest.
    /// </summary>
    /// <param name="manifest">The Manifest to classify.</param>
    /// <returns>
    /// <see cref="PluginCategory.Configuration"/> when every Capability targets
    /// only the Control Plane, <see cref="PluginCategory.Runtime"/> when every
    /// Capability targets only the Gateway Runtime,
    /// <see cref="PluginCategory.Hybrid"/> when both hosts are targeted, or
    /// <see cref="PluginCategory.Unknown"/> when no valid host can be determined.
    /// </returns>
    public static PluginCategory Resolve(PluginManifest? manifest)
    {
        if (manifest?.Capabilities is null || manifest.Capabilities.Count == 0)
        {
            return PluginCategory.Unknown;
        }

        var hasControlPlane = false;
        var hasGatewayRuntime = false;

        foreach (var capability in manifest.Capabilities)
        {
            if (capability is null)
            {
                continue;
            }

            if ((capability.Host & PluginHost.ControlPlane) != 0)
            {
                hasControlPlane = true;
            }

            if ((capability.Host & PluginHost.GatewayRuntime) != 0)
            {
                hasGatewayRuntime = true;
            }
        }

        if (hasControlPlane && hasGatewayRuntime)
        {
            return PluginCategory.Hybrid;
        }

        if (hasControlPlane)
        {
            return PluginCategory.Configuration;
        }

        return hasGatewayRuntime ? PluginCategory.Runtime : PluginCategory.Unknown;
    }
}
