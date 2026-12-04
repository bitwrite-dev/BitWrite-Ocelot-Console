using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Infrastructure.Tests.Plugins;

public class PluginDiscoveryTests
{
    [Fact]
    public void DiscoverFromAssembly_ReportsAssemblyLoadFailure()
    {
        var path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.dll");

        var discovery = new ConfigurationPluginAssemblyLoader().DiscoverFromAssembly(path);

        var entry = discovery.Plugins.Should().ContainSingle().Subject;
        entry.Plugin.Should().BeNull();
        entry.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiscoveryDiagnosticCodes.AssemblyLoadFailed);
    }

    [Fact]
    public void DiscoverFromAssembly_ReportsConstructorDiagnostics()
    {
        var discovery = new ConfigurationPluginAssemblyLoader()
            .DiscoverFromAssembly(typeof(TestPlugin).Assembly.Location);

        discovery.Plugins.Should().Contain(entry =>
            entry.Plugin == null &&
            entry.Diagnostics.Any(diagnostic =>
                diagnostic.Code == PluginDiscoveryDiagnosticCodes.ConstructorMissing &&
                diagnostic.Path!.Contains(nameof(NoParameterlessCtorPlugin), StringComparison.Ordinal)));

        discovery.Plugins.Should().Contain(entry =>
            entry.Plugin == null &&
            entry.Diagnostics.Any(diagnostic =>
                diagnostic.Code == PluginDiscoveryDiagnosticCodes.ConstructorFailed &&
                diagnostic.Path!.Contains(nameof(ThrowingConstructorPlugin), StringComparison.Ordinal)));
    }

    [Fact]
    public void DiscoverFromDirectory_MissingDirectory_ReturnsWarning()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

        var discovery = new ConfigurationPluginAssemblyLoader().DiscoverFromDirectory(path);

        discovery.Plugins.Should().BeEmpty();
        discovery.Diagnostics.Should().ContainSingle(diagnostic =>
            diagnostic.Code == PluginDiscoveryDiagnosticCodes.DirectoryMissing &&
            diagnostic.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void Catalog_RejectsInvalidManifest()
    {
        var manifest = TestPluginManifest.Create("plugin-invalid");
        manifest.Publisher = null;
        var catalog = new ConfigurationPluginCatalog(new[] { new TestPlugin(manifest) });

        catalog.Manifests.Should().BeEmpty();
        var rejected = catalog.Discovery.Rejected.Should().ContainSingle().Subject;
        rejected.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.MissingPublisher);
    }

    [Fact]
    public void Catalog_RejectsDuplicatePluginId()
    {
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[]
        {
            new TestPlugin(TestPluginManifest.Create("plugin-duplicate")),
            new TestPlugin(TestPluginManifest.Create("plugin-duplicate"))
        });

        catalog.Manifests.Should().ContainSingle();
        var rejected = catalog.Discovery.Rejected.Should().ContainSingle().Subject;
        rejected.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiscoveryDiagnosticCodes.DuplicatePluginId);
    }

    [Fact]
    public void Catalog_RejectsDuplicateCapabilityIdAcrossPlugins()
    {
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[]
        {
            new TestPlugin(TestPluginManifest.Create("plugin-capability-a", "capability-shared")),
            new TestPlugin(TestPluginManifest.Create("plugin-capability-b", "capability-shared"))
        });

        catalog.Manifests.Should().ContainSingle();
        var rejected = catalog.Discovery.Rejected.Should().ContainSingle().Subject;
        rejected.PluginId.Should().Be("plugin-capability-b");
        rejected.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiscoveryDiagnosticCodes.DuplicateCapabilityId &&
            diagnostic.CapabilityId == CapabilityId.Create("capability-shared"));
    }

    [Fact]
    public void Catalog_RejectsPluginWithMissingRequiredDependency()
    {
        var manifest = TestPluginManifest.Create(
            "plugin-dependent",
            dependencies: new[]
            {
                new PluginDependency { PluginId = "plugin-missing" }
            });
        var catalog = new ConfigurationPluginCatalog(new[] { new TestPlugin(manifest) });

        catalog.Manifests.Should().BeEmpty();
        var rejected = catalog.Discovery.Rejected.Should().ContainSingle().Subject;
        rejected.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiscoveryDiagnosticCodes.RequiredDependencyMissing);
    }

    [Fact]
    public void Catalog_KeepsPluginWithMissingOptionalDependencyAndWarns()
    {
        var manifest = TestPluginManifest.Create(
            "plugin-optional",
            dependencies: new[]
            {
                new PluginDependency { PluginId = "plugin-missing", IsOptional = true }
            });
        var catalog = new ConfigurationPluginCatalog(new[] { new TestPlugin(manifest) });

        catalog.Manifests.Should().ContainSingle();
        var available = catalog.Discovery.Available.Should().ContainSingle().Subject;
        available.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiscoveryDiagnosticCodes.OptionalDependencyMissing &&
            diagnostic.Severity == DiagnosticSeverity.Warning);
    }

    [Fact]
    public void Catalog_RejectsTransitiveDependencyOnRejectedPlugin()
    {
        var leaf = TestPluginManifest.Create(
            "plugin-leaf",
            dependencies: new[]
            {
                new PluginDependency { PluginId = "plugin-missing" }
            });
        var root = TestPluginManifest.Create(
            "plugin-root",
            dependencies: new[]
            {
                new PluginDependency { PluginId = "plugin-leaf" }
            });

        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[]
        {
            new TestPlugin(root),
            new TestPlugin(leaf)
        });

        catalog.Manifests.Should().BeEmpty();
        catalog.Discovery.Rejected.Should().HaveCount(2);
        catalog.Discovery.Rejected.Should().OnlyContain(entry =>
            entry.Diagnostics.Any(diagnostic =>
                diagnostic.Code == PluginDiscoveryDiagnosticCodes.RequiredDependencyMissing));
    }

    [Fact]
    public void Catalog_ProducesDeterministicManifestOrder()
    {
        var catalog = new ConfigurationPluginCatalog(new IConfigurationPlugin[]
        {
            new TestPlugin(TestPluginManifest.Create("plugin-c")),
            new TestPlugin(TestPluginManifest.Create("plugin-a")),
            new TestPlugin(TestPluginManifest.Create("plugin-b"))
        });

        catalog.Manifests.Select(manifest => manifest.Id)
            .Should().Equal("plugin-a", "plugin-b", "plugin-c");
        catalog.Discovery.Available.Select(entry => entry.PluginId)
            .Should().Equal("plugin-a", "plugin-b", "plugin-c");
    }
}
