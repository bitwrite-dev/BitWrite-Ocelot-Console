using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimePluginCatalogTests
{
    [Fact]
    public void Create_WithNoPlugins_ReturnsEmptyCatalog()
    {
        var catalog = RuntimePluginCatalog.Create([]);

        catalog.Manifests.Should().BeEmpty();
        catalog.Packages.Should().BeEmpty();
        catalog.TryGetManifest(TestData.PluginId, out _).Should().BeFalse();
        catalog.TryGetPlugin(TestData.PluginId, out _).Should().BeFalse();
    }

    [Fact]
    public void Create_RejectsNullArguments()
    {
        var act = () => RuntimePluginCatalog.Create(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Create_OrdersPluginsDeterministicallyByPluginId()
    {
        IRuntimePlugin[] registrationOrder =
        [
            CreatePlugin("com.example.zulu"),
            CreatePlugin("com.example.alpha"),
            CreatePlugin("com.example.mike"),
        ];
        IRuntimePlugin[] reversedOrder = [.. registrationOrder.Reverse()];

        var first = RuntimePluginCatalog.Create(registrationOrder);
        var second = RuntimePluginCatalog.Create(reversedOrder);

        string[] expected = ["com.example.alpha", "com.example.mike", "com.example.zulu"];
        first.Manifests.Select(manifest => manifest.Id!).Should().Equal(expected);
        second.Manifests.Select(manifest => manifest.Id!).Should().Equal(expected);
        first.Packages.Select(package => package.PluginId.Value).Should().Equal(expected);
        second.Packages.Select(package => package.PluginId.Value).Should().Equal(expected);
    }

    [Fact]
    public void Create_DoesNotDeriveExecutionOrderFromPluginDependencies()
    {
        // aaa depends on zzz: ordinal order (aaa, zzz) must win over dependency order.
        var dependent = CreatePlugin("com.example.aaa", dependencies: [RequiredDependency("com.example.zzz")]);
        var dependency = CreatePlugin("com.example.zzz");

        var catalog = RuntimePluginCatalog.Create([dependency, dependent]);

        catalog.Plugins.Select(plugin => plugin.Manifest.Id!)
            .Should().Equal("com.example.aaa", "com.example.zzz");
    }

    [Fact]
    public void Create_ResolvesManifestsAndPluginsThroughLookups()
    {
        var plugin = CreatePlugin("com.example.lookup");
        var pluginId = PluginId.Create("com.example.lookup");

        var catalog = RuntimePluginCatalog.Create([plugin]);

        catalog.TryGetManifest(pluginId, out var manifest)
            .Should().BeTrue();
        manifest.Should().NotBeSameAs(plugin.Manifest);
        manifest.Should().BeEquivalentTo(plugin.Manifest);
        catalog.TryGetPlugin(pluginId, out var found).Should().BeTrue();
        found.Should().BeSameAs(plugin);
        catalog.Plugins.Should().ContainSingle().Which.Should().BeSameAs(plugin);
    }

    [Fact]
    public void Create_ExposesPackageMetadataForInventory()
    {
        var plugin = CreatePlugin(
            "com.example.packaged",
            packageId: "BitWrite.Example.Package",
            packageDigest: "sha256:abc123");

        var catalog = RuntimePluginCatalog.Create([plugin]);

        var package = catalog.Packages.Should().ContainSingle().Which;
        package.PluginId.Value.Should().Be("com.example.packaged");
        package.Version.ToString().Should().Be("1.0.0");
        package.PackageId.Should().Be("BitWrite.Example.Package");
        package.PackageDigest.Should().Be("sha256:abc123");

        catalog.TryGetPackage(PluginId.Create("com.example.packaged"), out var lookedUp)
            .Should().BeTrue();
        lookedUp.Should().BeSameAs(package);

        catalog.TryGetPackage(PluginId.Create("com.example.missing"), out var missing)
            .Should().BeFalse();
        missing.Should().BeNull();
    }

    [Fact]
    public void Create_ExposesNullPackageMetadataWhenNotDeclared()
    {
        var catalog = RuntimePluginCatalog.Create([CreatePlugin("com.example.bare")]);

        var package = catalog.Packages.Should().ContainSingle().Which;
        package.PackageId.Should().BeNull();
        package.PackageDigest.Should().BeNull();
    }

    [Fact]
    public void Create_SnapshotsManifestAgainstOriginalScalarMutation()
    {
        var alpha = CreatePlugin(
            "com.example.alpha",
            packageId: "BitWrite.Alpha",
            packageDigest: "sha256:alpha");
        var zulu = CreatePlugin("com.example.zulu");

        var catalog = RuntimePluginCatalog.Create([zulu, alpha]);

        alpha.Manifest.Id = "com.example.tampered";
        alpha.Manifest.Version = "9.9.9";
        alpha.Manifest.Name = "Tampered";
        alpha.Manifest.Publisher = "Tampered";
        alpha.Manifest.Description = "Tampered";
        alpha.Manifest.License = "MIT";
        alpha.Manifest.PackageId = "Tampered.Package";
        alpha.Manifest.PackageDigest = "sha256:tampered";
        alpha.Manifest.Compatibility!.MinimumBitWriteVersion = "9.9.9";

        catalog.Manifests.Select(manifest => manifest.Id!).Should()
            .Equal("com.example.alpha", "com.example.zulu");

        catalog.TryGetManifest(PluginId.Create("com.example.alpha"), out var snapshot)
            .Should().BeTrue();
        snapshot!.Version.Should().Be("1.0.0");
        snapshot.Name.Should().Be("com.example.alpha");
        snapshot.Publisher.Should().Be("BitWrite Tests");
        snapshot.Description.Should().BeNull();
        snapshot.License.Should().BeNull();
        snapshot.PackageId.Should().Be("BitWrite.Alpha");
        snapshot.PackageDigest.Should().Be("sha256:alpha");
        snapshot.Compatibility!.MinimumBitWriteVersion.Should().Be("1.0.0");

        catalog.TryGetPackage(PluginId.Create("com.example.alpha"), out var package)
            .Should().BeTrue();
        package!.PackageId.Should().Be("BitWrite.Alpha");
        package.PackageDigest.Should().Be("sha256:alpha");
        package.Version.ToString().Should().Be("1.0.0");
    }

    [Fact]
    public void Create_SnapshotsManifestAgainstOriginalNestedCollectionMutation()
    {
        var basePlugin = CreatePlugin("com.example.base", version: "2.0.0");
        var consumer = CreatePlugin(
            "com.example.consumer",
            dependencies: new List<PluginDependency>
            {
                RequiredDependency("com.example.base"),
            });

        consumer.Manifest.Provides = new List<string> { "example.provide" };
        var catalog = RuntimePluginCatalog.Create([basePlugin, consumer]);

        ((List<string>)consumer.Manifest.Compatibility!.SupportedTargetFrameworks!).Add("net9.0");
        ((List<string>)consumer.Manifest.Compatibility.SupportedOcelotVersions!).Clear();
        ((List<string>)consumer.Manifest.Provides!).Add("injected.provide");
        ((List<PluginDependency>)consumer.Manifest.Dependencies!).Add(new PluginDependency
        {
            PluginId = "com.example.missing-plugin",
        });

        catalog.TryGetManifest(PluginId.Create("com.example.consumer"), out var snapshot)
            .Should().BeTrue();
        snapshot!.Compatibility!.SupportedTargetFrameworks.Should().Equal("net10.0");
        snapshot.Compatibility.SupportedOcelotVersions.Should().Equal("20.0.0");
        snapshot.Provides.Should().Equal("example.provide");
        snapshot.Dependencies.Should().ContainSingle();
        snapshot.Dependencies![0].PluginId.Should().Be("com.example.base");

        catalog.Manifests.Should().Contain(manifest => manifest.Id == "com.example.consumer");
        catalog.Manifests.Should().NotContain(manifest => manifest.Id == "com.example.consumer.tampered");
    }

    [Fact]
    public void Create_ManifestReadsCannotBeChangedThroughReturnedReferences()
    {
        var catalog = RuntimePluginCatalog.Create([CreatePlugin("com.example.protected")]);

        catalog.TryGetManifest(PluginId.Create("com.example.protected"), out var first)
            .Should().BeTrue();
        first!.Id = "com.example.tampered";
        first.Name = "Tampered";
        first.Version = "9.9.9";
        first.Compatibility!.MinimumBitWriteVersion = "9.9.9";
        first.Provides = new List<string> { "tampered.provide" };

        var second = catalog.Manifests.Should().ContainSingle().Which;
        second.Id.Should().Be("com.example.protected");
        second.Name.Should().Be("com.example.protected");
        second.Version.Should().Be("1.0.0");
        second.Compatibility!.MinimumBitWriteVersion.Should().Be("1.0.0");

        catalog.Manifests[0].Publisher = "Tampered";
        catalog.Manifests[0].Publisher.Should().Be("BitWrite Tests");


        catalog.TryGetManifest(PluginId.Create("com.example.protected"), out var third)
            .Should().BeTrue();
        third!.Id.Should().Be("com.example.protected");
    }

    [Fact]
    public void Create_RejectsNullRegistration()
    {
        IRuntimePlugin?[] registrations = [CreatePlugin("com.example.valid"), null];

        var act = () => RuntimePluginCatalog.Create(registrations!);

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidRuntimePluginRegistration);
    }

    [Fact]
    public void Create_RejectsInvalidManifestVersion()
    {
        var plugin = CreatePlugin("com.example.bad-version", version: "not-a-version");

        var act = () => RuntimePluginCatalog.Create([plugin]);

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.InvalidPackageVersion &&
            diagnostic.PluginId!.Value == "com.example.bad-version");
        exception.Message.Should().Contain("Semantic Versioning");
    }

    [Fact]
    public void Create_RejectsDuplicatePluginIds()
    {
        IRuntimePlugin[] registrations =
        [
            CreatePlugin("com.example.duplicate", version: "1.0.0"),
            CreatePlugin("com.example.duplicate", version: "2.0.0"),
        ];

        var act = () => RuntimePluginCatalog.Create(registrations);

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.DuplicatePluginId);
        exception.Message.Should().Contain("com.example.duplicate");
        exception.Message.Should().Contain("2.0.0");
    }

    [Fact]
    public void Create_RejectsMissingRequiredDependency()
    {
        var consumer = CreatePlugin(
            "com.example.consumer",
            dependencies: [RequiredDependency("com.example.base")]);

        var act = () => RuntimePluginCatalog.Create([consumer]);

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.MissingPluginDependency);
        exception.Message.Should().Contain("com.example.base");
    }

    [Fact]
    public void Create_RejectsDependencyVersionMismatch()
    {
        IRuntimePlugin[] registrations =
        [
            CreatePlugin("com.example.base", version: "1.0.0"),
            CreatePlugin(
                "com.example.consumer",
                dependencies: [RequiredDependency("com.example.base", minimumVersion: "2.0.0")]),
        ];

        var act = () => RuntimePluginCatalog.Create(registrations);

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == PluginDiagnosticCodes.PluginDependencyVersionMismatch);
        exception.Message.Should().Contain("2.0.0");
        exception.Message.Should().Contain("1.0.0");
    }

    [Fact]
    public void Create_AcceptsSatisfiedDependency()
    {
        IRuntimePlugin[] registrations =
        [
            CreatePlugin("com.example.base", version: "2.1.0"),
            CreatePlugin(
                "com.example.consumer",
                dependencies: [RequiredDependency("com.example.base", minimumVersion: "2.0.0")]),
        ];

        var act = () => RuntimePluginCatalog.Create(registrations);

        act.Should().NotThrow();
        RuntimePluginCatalog.Create(registrations).Manifests.Should().HaveCount(2);
    }

    [Fact]
    public void Create_AcceptsOptionalMissingDependency()
    {
        var consumer = CreatePlugin(
            "com.example.consumer",
            dependencies:
            [
                new PluginDependency
                {
                    PluginId = "com.example.optional-base",
                    MinimumVersion = "1.0.0",
                    IsOptional = true,
                },
            ]);

        var act = () => RuntimePluginCatalog.Create([consumer]);

        act.Should().NotThrow();
    }

    [Fact]
    public void Create_ReturnsReadOnlyCollections()
    {
        var catalog = RuntimePluginCatalog.Create([CreatePlugin("com.example.readonly")]);

        var manifests = catalog.Manifests.Should().BeAssignableTo<IList<PluginManifest>>().Subject;
        manifests.IsReadOnly.Should().BeTrue();

        var packages = catalog.Packages.Should().BeAssignableTo<IList<RuntimePluginPackageInfo>>().Subject;
        packages.IsReadOnly.Should().BeTrue();

        var act = () => manifests.Add(CreatePlugin("com.example.another").Manifest);

        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void Catalog_DoesNotReferenceDynamicAssemblyLoadingAssemblies()
    {
        var references = typeof(RuntimePluginCatalog)
            .Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null)
            .ToArray();

        references.Should().NotContain("System.Runtime.Loader");
        references.Should().NotContain("System.Reflection.MetadataLoadContext");
        references.Should().NotContain("Microsoft.Extensions.DependencyInjection");
    }

    private static PluginDependency RequiredDependency(
        string pluginId,
        string? minimumVersion = null) =>
        new()
        {
            PluginId = pluginId,
            MinimumVersion = minimumVersion,
            IsOptional = false,
        };

    private static TestRuntimePlugin CreatePlugin(
        string id,
        string version = "1.0.0",
        IReadOnlyList<PluginDependency>? dependencies = null,
        string? packageId = null,
        string? packageDigest = null)
    {
        var manifest = new PluginManifest
        {
            ManifestVersion = "1.0",
            Id = id,
            Name = id,
            Version = version,
            Publisher = "BitWrite Tests",
            PackageId = packageId,
            PackageDigest = packageDigest,
            Dependencies = dependencies,
            Group = PluginGroup.ServiceRoute,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = new List<string> { "net10.0" },
                SupportedOcelotVersions = new List<string> { "20.0.0" },
            },
        };

        return new TestRuntimePlugin
        {
            Manifest = manifest,
        };
    }

    private sealed class TestRuntimePlugin : IRuntimePlugin
    {
        public PluginManifest Manifest { get; init; } = new();

        public ValueTask<RuntimeOperationResult> ConfigureAsync(
            RuntimePluginRegistrationContext context,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult(RuntimeOperationResult.NoOp);
    }
}
