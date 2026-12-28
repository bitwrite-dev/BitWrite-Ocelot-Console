using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Domain.Aggregates.Snapshot;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using Xunit;
using ConfigurationRequirement = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationRequirement;
using ConfigurationScope = BitWrite.OcelotConsole.Plugin.Abstractions.ConfigurationScope;
using DomainSnapshot = BitWrite.OcelotConsole.Domain.Aggregates.Snapshot.Snapshot;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;
using PluginId = BitWrite.OcelotConsole.Plugin.Abstractions.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// PE-05.04: a Snapshot is validated against its persisted artifacts, the
/// serialized PE-04.06 plan, the Plugin lock, and the verified Ocelot model.
/// </summary>
public class SnapshotValidatorTests
{
    private const string OcelotJson = """
        {
          "GlobalConfiguration": { "BaseUrl": "http://localhost", "RequestIdKey": "X-Request-Id" },
          "Routes": [
            {
              "UpstreamPathTemplate": "/orders",
              "UpstreamHttpMethod": [ "Get" ],
              "DownstreamPathTemplate": "/orders",
              "DownstreamScheme": "http",
              "DownstreamHostAndPorts": [ { "Host": "localhost", "Port": 5000 } ],
              "Key": "orders"
            }
          ]
        }
        """;

    [Fact]
    public void Validate_CompleteAndConsistentSnapshot_IsValid()
    {
        var snapshot = ValidSnapshot();

        var outcome = CreateValidator().Validate(snapshot, OcelotVersion.V20_0);

        outcome.IsValid.Should().BeTrue(
            string.Join("; ", outcome.Diagnostics.Select(d => $"{d.Code}: {d.Message}")));
    }

    [Fact]
    public void Validate_ArtifactlessSnapshot_IsRejected()
    {
        var snapshot = DomainSnapshot.Reconstitute(
            OcelotJson,
            Hash(OcelotJson),
            SnapshotVersion.From(1),
            SnapshotStatus.Ready,
            "admin",
            DateTimeOffset.UnixEpoch);

        var outcome = CreateValidator().Validate(snapshot, OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_ARTIFACTS_MISSING");
    }

    [Fact]
    public void Validate_TamperedExtensionsContent_IsRejected()
    {
        var valid = ValidSnapshot().Artifacts!;
        var tampered = SnapshotArtifactSet.Create(
            1,
            valid.OcelotJson.Content,
            valid.ExtensionsJson.Content + " ",
            valid.ManifestJson.Content);

        var outcome = CreateValidator().Validate(WithArtifacts(tampered), OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d =>
            (d.Code == "SNAPSHOT_ARTIFACT_AGGREGATE_HASH_MISMATCH" || d.Code == "SNAPSHOT_MANIFEST_ARTIFACT_MISMATCH"));
    }

    [Fact]
    public void Validate_ExtraLockEntry_IsRejected()
    {
        var outcome = ValidateWithLockFrom(PlanWith("plugin-b", "2.0.0", "sha256:b"));

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_PLUGIN_LOCK_UNEXPECTED");
    }

    [Fact]
    public void Validate_MissingLockEntry_IsRejected()
    {
        var outcome = ValidateWithLockFrom(PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion, "gateway-deployment-1", [], []));

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_PLUGIN_LOCK_MISSING");
    }

    [Fact]
    public void Validate_LockMismatch_IsRejected()
    {
        var outcome = ValidateWithLockFrom(PlanWith("plugin-a", "2.0.0", "sha256:other"));

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_PLUGIN_LOCK_MISMATCH");
    }

    [Fact]
    public void Validate_RuntimeOnlyPackagePluginWithoutConfiguration_IsAllowedWhenSealing()
    {
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create("runtime-plugin"),
                    SemanticVersion.Parse("1.0.0"),
                    "sha256:runtime",
                    RuntimeConfiguration.Empty),
            ],
            [new ServiceRoutePluginPlan("orders", [])]);
        var snapshot = SnapshotFrom(OcelotJson, plan);

        var outcome = CreateValidator(catalog: EmptyCatalog())
            .ValidateForSealing(snapshot, OcelotVersion.V20_0);

        outcome.IsValid.Should().BeTrue(
            string.Join("; ", outcome.Diagnostics.Select(d => $"{d.Code}: {d.Message}")));
    }

    [Fact]
    public void Validate_PackagePluginConfigurationWithoutSchema_IsRejected()
    {
        var outcome = CreateValidator(catalog: EmptyCatalog())
            .ValidateForSealing(ValidSnapshot(), OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_PLUGIN_SCHEMA_MISSING");
    }

    [Fact]
    public void Validate_MissingSchema_IsRejected()
    {
        var outcome = CreateValidator(findReturnsNull: true)
            .ValidateForSealing(ValidSnapshot(), OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_PLUGIN_SCHEMA_MISSING");
    }

    [Fact]
    public void Validate_InvalidEffectiveConfiguration_IsRejected()
    {
        var plan = Plan("""{"limit":0}""");
        var snapshot = SnapshotFrom(OcelotJson, plan);

        var outcome = CreateValidator().ValidateForSealing(snapshot, OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_CONFIGURATION_INVALID");
    }

    [Fact]
    public void ValidateForSealing_UsesCapturedGatewayPackageSchema()
    {
        const string defaultConfiguration = """{"source":"Header","headerName":"X-Consumer-Id"}""";
        var schema = new ConfigurationSchema
        {
            Scope = ConfigurationScope.Gateway,
            SchemaVersion = "1.0",
            JsonSchema = """
                {
                  "type": "object",
                  "properties": {
                    "source": { "type": "string", "const": "Header" },
                    "headerName": { "type": "string" }
                  },
                  "required": ["source", "headerName"],
                  "additionalProperties": false
                }
                """,
            ConfigurationRequirement = ConfigurationRequirement.Optional,
        };
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create("plugin-consumers"),
                    SemanticVersion.Parse("1.0.0"),
                    "sha256:consumers",
                    RuntimeConfiguration.FromJson(defaultConfiguration)),
            ],
            []);
        var snapshot = SnapshotFrom("""{"GlobalConfiguration":{},"Routes":[]}""", plan);
        var capturedGatewayPlugins = new Dictionary<string, CapturedGatewayPluginValidationMetadata>
        {
            ["plugin-consumers"] = new CapturedGatewayPluginValidationMetadata(
                schema,
                ["20.0.0"]),
        };

        var outcome = CreateValidator(catalog: EmptyCatalog())
            .ValidateForSealing(snapshot, OcelotVersion.V20_0, capturedGatewayPlugins);

        outcome.IsValid.Should().BeTrue(
            string.Join("; ", outcome.Diagnostics.Select(diagnostic => $"{diagnostic.Code}: {diagnostic.Message}")));
    }

    [Fact]
    public void ValidateForSealing_RejectsGatewayConfigurationThatDoesNotMatchCapturedPackageSchema()
    {
        var schema = new ConfigurationSchema
        {
            Scope = ConfigurationScope.Gateway,
            SchemaVersion = "1.0",
            JsonSchema = """
                {
                  "type": "object",
                  "properties": {
                    "source": { "type": "string", "const": "Header" },
                    "headerName": { "type": "string" }
                  },
                  "required": ["source", "headerName"],
                  "additionalProperties": false
                }
                """,
            ConfigurationRequirement = ConfigurationRequirement.Optional,
        };
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create("plugin-consumers"),
                    SemanticVersion.Parse("1.0.0"),
                    "sha256:consumers",
                    RuntimeConfiguration.FromJson("""{"source":"Header"}""")),
            ],
            []);
        var snapshot = SnapshotFrom("""{"GlobalConfiguration":{},"Routes":[]}""", plan);
        var capturedGatewayPlugins = new Dictionary<string, CapturedGatewayPluginValidationMetadata>
        {
            ["plugin-consumers"] = new CapturedGatewayPluginValidationMetadata(
                schema,
                ["20.0.0"]),
        };

        var outcome = CreateValidator(catalog: EmptyCatalog())
            .ValidateForSealing(snapshot, OcelotVersion.V20_0, capturedGatewayPlugins);

        outcome.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "SNAPSHOT_CONFIGURATION_INVALID");
        outcome.Diagnostics.Should().NotContain(diagnostic =>
            diagnostic.Code == "SNAPSHOT_PLUGIN_SCHEMA_MISSING");
    }

    [Fact]
    public void ValidateForSealing_RejectsGatewayPluginWithUnsupportedCapturedOcelotVersion()
    {
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create("plugin-consumers"),
                    SemanticVersion.Parse("1.0.0"),
                    "sha256:consumers",
                    RuntimeConfiguration.Empty),
            ],
            []);
        var snapshot = SnapshotFrom("""{"GlobalConfiguration":{},"Routes":[]}""", plan);
        var capturedGatewayPlugins = new Dictionary<string, CapturedGatewayPluginValidationMetadata>
        {
            ["plugin-consumers"] = new CapturedGatewayPluginValidationMetadata(
                null,
                ["19.0.0"]),
        };

        var outcome = CreateValidator(catalog: EmptyCatalog())
            .ValidateForSealing(snapshot, OcelotVersion.V20_0, capturedGatewayPlugins);

        outcome.Diagnostics.Should().Contain(diagnostic =>
            diagnostic.Code == "SNAPSHOT_PLUGIN_OCELOT_INCOMPATIBLE");
    }

    [Fact]
    public void Validate_BitWriteMetadataInOcelotArtifact_IsRejected()
    {
        const string ocelot = """
            {
              "GlobalConfiguration": {},
              "Routes": [
                {
                  "UpstreamPathTemplate": "/orders",
                  "UpstreamHttpMethod": [ "Get" ],
                  "DownstreamPathTemplate": "/orders",
                  "DownstreamScheme": "http",
                  "DownstreamHostAndPorts": [ { "Host": "localhost", "Port": 5000 } ],
                  "Key": "orders",
                  "BitWritePlugin": "plugin-a"
                }
              ]
            }
            """;
        var snapshot = SnapshotFrom(ocelot, Plan("""{"limit":5}"""));

        var outcome = CreateValidator().Validate(snapshot, OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_OCELOT_BITWRITE_METADATA");
        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_OCELOT_UNSUPPORTED_PROPERTY");
    }

    [Fact]
    public void Validate_InvalidRateLimitPeriod_IsRejected()
    {
        const string ocelot = """
            {
              "GlobalConfiguration": {},
              "Routes": [
                {
                  "UpstreamPathTemplate": "/orders",
                  "UpstreamHttpMethod": [ "Get" ],
                  "DownstreamPathTemplate": "/orders",
                  "DownstreamScheme": "http",
                  "DownstreamHostAndPorts": [ { "Host": "localhost", "Port": 5000 } ],
                  "Key": "orders",
                  "RateLimitOptions": { "EnableRateLimiting": true, "Period": "Year", "Limit": 10 }
                }
              ]
            }
            """;
        var snapshot = SnapshotFrom(ocelot, Plan("""{"limit":5}"""));

        var outcome = CreateValidator().Validate(snapshot, OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_OCELOT_RATE_LIMIT_INVALID");
    }

    [Fact]
    public void Validate_UnverifiedOcelotVersion_IsRejected()
    {
        var outcome = CreateValidator().Validate(ValidSnapshot(), OcelotVersion.V18_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_OCELOT_VERSION_UNVERIFIED");
    }

    [Fact]
    public void Validate_OcelotRouteWithAnEmptyPlanEntry_IsValid()
    {
        // Design 9.4: every Ocelot Route has an entry, and an empty plan means
        // "no active ServiceRoute Plugins" - it is not a missing entry.
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            [new ServiceRoutePluginPlan("orders", [])]);

        var outcome = CreateValidator().Validate(SnapshotFrom(OcelotJson, plan), OcelotVersion.V20_0);

        outcome.IsValid.Should().BeTrue(
            string.Join("; ", outcome.Diagnostics.Select(d => $"{d.Code}: {d.Message}")));
    }

    [Fact]
    public void Validate_PersistedSnapshotStaysValidWhenThePluginLeavesTheCatalog()
    {
        // The Snapshot's own artifacts are immutable; a later catalog change must
        // not invalidate a release that was already sealed.
        var snapshot = ValidSnapshot();

        var outcome = CreateValidator(catalog: EmptyCatalog())
            .Validate(snapshot, OcelotVersion.V20_0);

        outcome.IsValid.Should().BeTrue(
            string.Join("; ", outcome.Diagnostics.Select(d => $"{d.Code}: {d.Message}")));
    }

    [Fact]
    public void Validate_CanonicalCamelCaseOcelotDocumentWithNoRoutes_IsValid()
    {
        // Snapshot creation uses CanonicalizeJson, which writes camelCase
        // ("routes" and "globalConfiguration"). Ocelot accepts those names,
        // so Snapshot validation must read them case-insensitively as well.
        var canonicalOcelot = new ConfigurationCanonicalizer()
            .CanonicalizeJson(new OcelotConfiguration());
        canonicalOcelot.Should().Contain("\"routes\":[]");

        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            []);

        var outcome = CreateValidator()
            .Validate(SnapshotFrom(canonicalOcelot, plan), OcelotVersion.V20_0);

        outcome.IsValid.Should().BeTrue(
            string.Join("; ", outcome.Diagnostics.Select(d => $"{d.Code}: {d.Message}")));
    }

    [Fact]
    public void CanonicalizeJson_OmitsNullOptionalFieldsButPreservesFalseAndZero()
    {
        var content = new ConfigurationCanonicalizer().CanonicalizeJson(new OcelotConfiguration
        {
            GlobalConfiguration = new OcelotGlobalConfiguration
            {
                BaseUrl = "https://localhost:5000",
                RequestIdKey = "X-Request-Id",
                DownstreamScheme = "http",
                RateLimitOptions = null,
            },
            Routes =
            [
                new()
                {
                    UpstreamPathTemplate = "/api/orders",
                    UpstreamHttpMethod = ["GET"],
                    DownstreamPathTemplate = "/orders",
                    DownstreamScheme = "https",
                    DownstreamHostAndPorts = [new() { Host = "localhost", Port = 8080 }],
                    Priority = 0,
                    RouteIsCaseSensitive = false,
                    DangerousAcceptAnyServerCertificateValidator = false,
                    AuthenticationOptions = null,
                    RouteClaimsRequirement = null,
                    RateLimitOptions = null,
                    QoSOptions = null,
                    FileCacheOptions = null,
                    LoadBalancerOptions = null,
                    DownstreamHttpMethod = null,
                    DownstreamHttpVersion = null,
                    DownstreamHttpVersionPolicy = null,
                    DelegatingHandlers = null,
                    HttpHandlerOptions = null,
                    Timeout = null,
                },
            ],
        });

        using var document = JsonDocument.Parse(content);
        var global = document.RootElement.GetProperty("globalConfiguration");
        global.TryGetProperty("rateLimitOptions", out _).Should().BeFalse();

        var route = document.RootElement.GetProperty("routes")[0];
        foreach (var optionalProperty in new[]
                 {
                     "authenticationOptions", "routeClaimsRequirement", "rateLimitOptions", "qosOptions",
                     "fileCacheOptions", "loadBalancerOptions", "downstreamHttpMethod", "downstreamHttpVersion",
                     "downstreamHttpVersionPolicy", "delegatingHandlers", "httpHandlerOptions", "timeout",
                 })
        {
            route.TryGetProperty(optionalProperty, out _).Should().BeFalse(
                $"{optionalProperty} is not configured and must not be emitted as null");
        }

        route.GetProperty("priority").GetInt32().Should().Be(0);
        route.GetProperty("routeIsCaseSensitive").GetBoolean().Should().BeFalse();
        route.GetProperty("dangerousAcceptAnyServerCertificateValidator").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public void Validate_NullRouteClaimsRequirementDoesNotRequireAuthentication()
    {
        const string ocelot = """
            {
              "GlobalConfiguration": {},
              "Routes": [
                {
                  "UpstreamPathTemplate": "/orders",
                  "UpstreamHttpMethod": [ "Get" ],
                  "DownstreamPathTemplate": "/orders",
                  "DownstreamScheme": "http",
                  "DownstreamHostAndPorts": [ { "Host": "localhost", "Port": 5000 } ],
                  "Key": "orders",
                  "AuthenticationOptions": null,
                  "RouteClaimsRequirement": null
                }
              ]
            }
            """;

        var outcome = CreateValidator().Validate(
            SnapshotFrom(ocelot, Plan("""{"limit":5}""")),
            OcelotVersion.V20_0);

        outcome.Diagnostics.Should().NotContain(d => d.Code == "SNAPSHOT_OCELOT_AUTHORIZATION_INVALID");
        outcome.IsValid.Should().BeTrue(
            string.Join("; ", outcome.Diagnostics.Select(d => $"{d.Code}: {d.Message}")));
    }

    [Fact]
    public void Validate_PopulatedRouteClaimsRequirementStillRequiresAuthentication()
    {
        const string ocelot = """
            {
              "GlobalConfiguration": {},
              "Routes": [
                {
                  "UpstreamPathTemplate": "/orders",
                  "UpstreamHttpMethod": [ "Get" ],
                  "DownstreamPathTemplate": "/orders",
                  "DownstreamScheme": "http",
                  "DownstreamHostAndPorts": [ { "Host": "localhost", "Port": 5000 } ],
                  "Key": "orders",
                  "RouteClaimsRequirement": { "role": "admin" }
                }
              ]
            }
            """;

        var outcome = CreateValidator().Validate(
            SnapshotFrom(ocelot, Plan("""{"limit":5}""")),
            OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_OCELOT_AUTHORIZATION_INVALID");
    }

    [Fact]
    public void Validate_ConfiguredDownstreamHttpVersionPolicyIsRejectedForVerifiedOcelotVersion()
    {
        const string ocelot = """
            {
              "GlobalConfiguration": {},
              "Routes": [
                {
                  "UpstreamPathTemplate": "/orders",
                  "UpstreamHttpMethod": [ "Get" ],
                  "DownstreamPathTemplate": "/orders",
                  "DownstreamScheme": "http",
                  "DownstreamHostAndPorts": [ { "Host": "localhost", "Port": 5000 } ],
                  "Key": "orders",
                  "DownstreamHttpVersionPolicy": "RequestVersionOrLower"
                }
              ]
            }
            """;

        var outcome = CreateValidator().Validate(
            SnapshotFrom(ocelot, Plan("""{"limit":5}""")),
            OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d =>
            d.Code == "SNAPSHOT_OCELOT_UNSUPPORTED_PROPERTY" &&
            d.Path == "ocelot.json.Routes[0].DownstreamHttpVersionPolicy");
    }

    [Fact]
    public void Validate_PlanEntryWithoutOcelotRoute_IsRejected()
    {
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            [new ServiceRoutePluginPlan("ghost-route", [])]);

        var outcome = CreateValidator().Validate(SnapshotFrom(OcelotJson, plan), OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_PLAN_ROUTE_UNKNOWN");
    }

    [Fact]
    public void Validate_OcelotRouteWithoutPlanEntry_IsRejected()
    {
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            []);
        var snapshot = SnapshotFrom(OcelotJson, plan);

        var outcome = CreateValidator().Validate(snapshot, OcelotVersion.V20_0);

        outcome.Diagnostics.Should().Contain(d => d.Code == "SNAPSHOT_PLAN_ROUTE_MISSING");
    }

    // --- helpers ---------------------------------------------------------

    private static SnapshotValidationOutcome ValidateWithLockFrom(PluginExecutionPlan lockPlan)
    {
        var valid = ValidSnapshot().Artifacts!;
        var ocelot = new SnapshotArtifact(SnapshotArtifactKind.OcelotJson, valid.OcelotJson.Content);
        var extensions = new SnapshotArtifact(SnapshotArtifactKind.ExtensionsJson, valid.ExtensionsJson.Content);
        var manifest = SnapshotManifestBuilder.Build(
            lockPlan,
            ocelot,
            extensions,
            new SnapshotManifestContext("1", "admin"));

        return CreateValidator().Validate(
            WithArtifacts(SnapshotArtifactSet.Create(1, ocelot.Content, extensions.Content, manifest)),
            OcelotVersion.V20_0);
    }

    private static PluginExecutionPlan PlanWith(string pluginId, string version, string digest) =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            [
                new ServiceRoutePluginPlan(
                    "orders",
                    [
                        new PluginExecutionEntry(
                            PluginId.Create(pluginId),
                            SemanticVersion.Parse(version),
                            digest,
                            RuntimeConfiguration.FromJson("""{"limit":5}""")),
                    ]),
            ]);

    private static DomainSnapshot ValidSnapshot() =>
        SnapshotFrom(OcelotJson, Plan("""{"limit":5}"""));

    private static DomainSnapshot SnapshotFrom(string ocelot, PluginExecutionPlan plan)
    {
        var artifacts = SnapshotArtifactFactory.Create(
            ocelot,
            plan,
            new SnapshotManifestContext("1", "admin"));
        return WithArtifacts(artifacts);
    }

    private static DomainSnapshot WithArtifacts(SnapshotArtifactSet artifacts) =>
        DomainSnapshot.Reconstitute(
            artifacts.OcelotJson.Content,
            Hash(artifacts.OcelotJson.Content),
            SnapshotVersion.From(1),
            SnapshotStatus.Ready,
            "admin",
            DateTimeOffset.UnixEpoch,
            artifacts: artifacts);

    private static ConfigurationHash Hash(string content) =>
        new SnapshotIntegrityVerifier(new ConfigurationCanonicalizer()).ComputeHash(content);

    private static PluginExecutionPlan Plan(string configuration) =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            [
                new ServiceRoutePluginPlan(
                    "orders",
                    [
                        new PluginExecutionEntry(
                            PluginId.Create("plugin-a"),
                            SemanticVersion.Parse("1.0.0"),
                            "sha256:abc",
                            RuntimeConfiguration.FromJson(configuration)),
                    ]),
            ]);

    private static SnapshotValidator CreateValidator(
        IConfigurationPluginCatalog? catalog = null,
        bool findReturnsNull = false)
    {
        var consistency = new Mock<IConfigurationConsistencyValidator>();
        consistency.Setup(v => v.ValidateGlobalConfiguration(
                It.IsAny<OcelotVersion>(), It.IsAny<IEnumerable<string>>()))
            .Returns(new List<BitWrite.OcelotConsole.Domain.Services.ValidationError>());

        var capabilities = new Mock<IOcelotFeatureResolver>();
        capabilities.Setup(c => c.IsFeatureSupported(It.IsAny<string>(), It.IsAny<OcelotVersion>()))
            .Returns(true);

        return new SnapshotValidator(
            catalog ?? Catalog(findReturnsNull),
            consistency.Object,
            capabilities.Object);
    }

    private static IConfigurationPluginCatalog Catalog(bool findReturnsNull)
    {
        var manifest = new PluginManifest
        {
            ManifestVersion = "1.0",
            Id = "plugin-a",
            Name = "Plugin A",
            Version = "1.0.0",
            Publisher = "BitWrite",
            Group = PluginGroup.ServiceRoute,
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["20.0.0"],
            },
        };

        var implementation = new Mock<IConfigurationPlugin>();
        implementation.Setup(p => p.Manifest).Returns(manifest);
        implementation.Setup(p => p.GetSchema(It.IsAny<ConfigurationScope>()))
            .Returns(new ConfigurationSchema
            {
                Scope = ConfigurationScope.Route,
                SchemaVersion = "1.0",
                JsonSchema = """{"type":"object","properties":{"limit":{"type":"integer","minimum":1}}}""",
                ConfigurationRequirement = ConfigurationRequirement.Optional,
            });

        var catalog = new Mock<IConfigurationPluginCatalog>();
        catalog.SetupGet(c => c.Manifests).Returns([manifest]);
        catalog.Setup(c => c.Find(It.IsAny<string>()))
            .Returns(findReturnsNull ? null : implementation.Object);
        catalog.SetupGet(c => c.Discovery).Returns((PluginDiscoveryResult)null!);
        return catalog.Object;
    }

    private static IConfigurationPluginCatalog EmptyCatalog()
    {
        var catalog = new Mock<IConfigurationPluginCatalog>();
        catalog.SetupGet(c => c.Manifests).Returns(Array.Empty<PluginManifest>());
        catalog.Setup(c => c.Find(It.IsAny<string>())).Returns((IConfigurationPlugin?)null);
        catalog.SetupGet(c => c.Discovery).Returns((PluginDiscoveryResult)null!);
        return catalog.Object;
    }
}
