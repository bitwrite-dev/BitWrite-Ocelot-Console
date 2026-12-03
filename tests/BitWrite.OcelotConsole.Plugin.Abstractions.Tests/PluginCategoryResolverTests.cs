using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class PluginCategoryResolverTests
{
    [Fact]
    public void Resolve_ReturnsUnknownForNullManifest()
    {
        var category = PluginCategoryResolver.Resolve(null);

        category.Should().Be(PluginCategory.Unknown);
    }

    [Fact]
    public void Resolve_ReturnsUnknownForManifestWithoutCapabilities()
    {
        var manifest = new PluginManifest { Capabilities = [] };

        var category = PluginCategoryResolver.Resolve(manifest);

        category.Should().Be(PluginCategory.Unknown);
    }

    [Fact]
    public void Resolve_ReturnsConfigurationForControlPlaneOnlyCapabilities()
    {
        var manifest = CreateManifest(PluginHost.ControlPlane, PluginHost.ControlPlane);

        var category = PluginCategoryResolver.Resolve(manifest);

        category.Should().Be(PluginCategory.Configuration);
    }

    [Fact]
    public void Resolve_ReturnsRuntimeForGatewayRuntimeOnlyCapabilities()
    {
        var manifest = CreateManifest(PluginHost.GatewayRuntime, PluginHost.GatewayRuntime);

        var category = PluginCategoryResolver.Resolve(manifest);

        category.Should().Be(PluginCategory.Runtime);
    }

    [Fact]
    public void Resolve_ReturnsHybridForMixedHosts()
    {
        var manifest = CreateManifest(PluginHost.ControlPlane, PluginHost.GatewayRuntime);

        var category = PluginCategoryResolver.Resolve(manifest);

        category.Should().Be(PluginCategory.Hybrid);
    }

    [Fact]
    public void Resolve_ReturnsHybridForAllHostCapability()
    {
        var manifest = CreateManifest(PluginHost.All);

        var category = PluginCategoryResolver.Resolve(manifest);

        category.Should().Be(PluginCategory.Hybrid);
    }

    [Fact]
    public void Resolve_IgnoresNullCapabilities()
    {
        var manifest = new PluginManifest
        {
            Capabilities =
            [
                null!,
                new PluginCapabilityDescriptor { Host = PluginHost.GatewayRuntime },
            ],
        };

        var category = PluginCategoryResolver.Resolve(manifest);

        category.Should().Be(PluginCategory.Runtime);
    }

    private static PluginManifest CreateManifest(params PluginHost[] hosts) => new()
    {
        Capabilities = hosts
            .Select(host => new PluginCapabilityDescriptor { Host = host })
            .ToArray(),
    };
}
