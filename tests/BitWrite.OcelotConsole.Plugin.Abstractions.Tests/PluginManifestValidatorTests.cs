using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Plugin.Abstractions.Tests;

public sealed class PluginManifestValidatorTests
{
    private const string ValidPluginId = "com.example.sample-plugin";
    private const string ValidCapabilityId = "com.example.sample-plugin.request-header";

    [Fact]
    public void Validate_ReturnsValidForCompleteManifest()
    {
        var result = PluginManifestValidator.Validate(CreateValidManifest());

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Validate_AllowsOptionalMetadataToBeOmitted()
    {
        var manifest = new PluginManifest
        {
            ManifestVersion = "1.0",
            Id = ValidPluginId,
            Name = "Sample Plugin",
            Version = "1.0.0",
            Publisher = "Example",
            Compatibility = new PluginCompatibility
            {
                MinimumBitWriteVersion = "1.0.0",
                SupportedTargetFrameworks = ["net10.0"],
                SupportedOcelotVersions = ["18.0.0"],
            },
            Capabilities =
            [
                CreateCapability(),
            ],
        };

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Validate_RejectsNullManifest()
    {
        var result = PluginManifestValidator.Validate(null);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingManifest &&
                          diagnostic.Path == "manifest");
    }

    [Fact]
    public void Validate_RejectsMissingManifestVersion()
    {
        var manifest = CreateValidManifest();
        manifest.ManifestVersion = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingManifestVersion &&
                          diagnostic.Path == "manifestVersion");
    }

    [Fact]
    public void Validate_RejectsInvalidManifestVersion()
    {
        var manifest = CreateValidManifest();
        manifest.ManifestVersion = "1";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidManifestVersion);
    }

    [Fact]
    public void Validate_RejectsUnsupportedManifestVersion()
    {
        var manifest = CreateValidManifest();
        manifest.ManifestVersion = "2.0";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnsupportedManifestVersion);
    }

    [Fact]
    public void Validate_RejectsNewerMinorManifestVersion()
    {
        var manifest = CreateValidManifest();
        manifest.ManifestVersion = "1.1";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnsupportedManifestVersion);
    }

    [Fact]
    public void Validate_RejectsMissingPluginId()
    {
        var manifest = CreateValidManifest();
        manifest.Id = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPluginId &&
                          diagnostic.Path == "id");
    }

    [Fact]
    public void Validate_RejectsInvalidPluginId()
    {
        var manifest = CreateValidManifest();
        manifest.Id = "not a valid id";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPluginId);
    }

    [Fact]
    public void Validate_RejectsMissingName()
    {
        var manifest = CreateValidManifest();
        manifest.Name = " ";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingPluginName &&
                          diagnostic.Path == "name");
    }

    [Fact]
    public void Validate_RejectsMissingPackageVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Version = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingPackageVersion);
    }

    [Fact]
    public void Validate_RejectsInvalidPackageVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Version = "1.0";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPackageVersion);
    }

    [Fact]
    public void Validate_RejectsMissingPublisher()
    {
        var manifest = CreateValidManifest();
        manifest.Publisher = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingPublisher);
    }

    [Fact]
    public void Validate_RejectsWhitespaceLicense()
    {
        var manifest = CreateValidManifest();
        manifest.License = " ";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidLicense);
    }

    [Fact]
    public void Validate_RejectsRelativeDocumentationUrl()
    {
        var manifest = CreateValidManifest();
        manifest.DocumentationUrl = "/docs";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidManifestUrl &&
                          diagnostic.Path == "documentationUrl");
    }

    [Fact]
    public void Validate_RejectsNonHttpSourceRepository()
    {
        var manifest = CreateValidManifest();
        manifest.SourceRepository = "ftp://example.com/repo";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidManifestUrl &&
                          diagnostic.Path == "sourceRepository");
    }

    [Fact]
    public void Validate_RejectsInvalidPackageId()
    {
        var manifest = CreateValidManifest();
        manifest.PackageId = "invalid package id";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPackageId);
    }

    [Fact]
    public void Validate_RejectsWhitespacePackageDigest()
    {
        var manifest = CreateValidManifest();
        manifest.PackageDigest = " ";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPackageDigest);
    }

    [Fact]
    public void Validate_RejectsMissingCompatibility()
    {
        var manifest = CreateValidManifest();
        manifest.Compatibility = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingCompatibility);
    }

    [Fact]
    public void Validate_RejectsMissingMinimumBitWriteVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Compatibility!.MinimumBitWriteVersion = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingBitWriteVersion);
    }

    [Fact]
    public void Validate_RejectsInvalidMinimumBitWriteVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Compatibility!.MinimumBitWriteVersion = "1.0";

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidBitWriteVersion);
    }

    [Fact]
    public void Validate_RejectsMissingTargetFrameworks()
    {
        var manifest = CreateValidManifest();
        manifest.Compatibility!.SupportedTargetFrameworks = [];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingTargetFrameworks);
    }

    [Fact]
    public void Validate_RejectsInvalidTargetFramework()
    {
        var manifest = CreateValidManifest();
        manifest.Compatibility!.SupportedTargetFrameworks = ["framework10.0"];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidTargetFramework);
    }

    [Fact]
    public void Validate_RejectsMissingOcelotVersions()
    {
        var manifest = CreateValidManifest();
        manifest.Compatibility!.SupportedOcelotVersions = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingOcelotVersions);
    }

    [Fact]
    public void Validate_RejectsInvalidOcelotVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Compatibility!.SupportedOcelotVersions = ["18"];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidOcelotVersion);
    }

    [Fact]
    public void Validate_RejectsMissingCapabilities()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities = [];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingCapabilities);
    }

    [Fact]
    public void Validate_RejectsInvalidCapabilityId()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(id: "not a valid id"),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityId &&
                          diagnostic.Path == "capabilities[0].id");
    }

    [Fact]
    public void Validate_RejectsNullCapabilityReference()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities = [null!];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityId);
    }

    [Fact]
    public void Validate_RejectsDuplicateCapabilityIds()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(),
            CreateCapability(),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateCapabilityId);
    }

    [Fact]
    public void Validate_TreatsCapabilityIdsCaseSensitively()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(id: ValidCapabilityId),
            CreateCapability(id: ValidCapabilityId.ToUpperInvariant()),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsMissingCapabilityName()
    {
        var manifest = CreateValidManifest();
        var capability = CreateCapability();
        capability.Name = null;
        manifest.Capabilities = [capability];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingCapabilityName &&
                          diagnostic.Path == "capabilities[0].name");
    }

    [Fact]
    public void Validate_RejectsUnknownCapabilityType()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities = [CreateCapability(type: CapabilityType.Unknown)];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityType);
    }

    [Fact]
    public void Validate_RejectsInvalidCapabilityHost()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities = [CreateCapability(host: PluginHost.None)];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityHost);
    }

    [Fact]
    public void Validate_RejectsConfigurationContributionOnGatewayRuntime()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                type: CapabilityType.ConfigurationContribution,
                host: PluginHost.GatewayRuntime,
                scopes: [ConfigurationScope.Gateway],
                executionScope: ExecutionScope.Unspecified),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnsupportedCapabilityHost);
    }

    [Fact]
    public void Validate_RejectsRuntimeCapabilityOnControlPlane()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                type: CapabilityType.Middleware,
                host: PluginHost.ControlPlane,
                scopes: [ConfigurationScope.Gateway]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnsupportedCapabilityHost);
    }

    [Fact]
    public void Validate_RejectsMissingCapabilityContractVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities = [CreateCapability(contractVersion: null)];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingCapabilityContractVersion);
    }

    [Fact]
    public void Validate_RejectsInvalidCapabilityContractVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities = [CreateCapability(contractVersion: "1.0")];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityContractVersion);
    }

    [Fact]
    public void Validate_RejectsUnspecifiedConfigurationRequirement()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(requirement: ConfigurationRequirement.Unspecified),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationRequirement);
    }

    [Fact]
    public void Validate_RejectsMissingConfigurationScopes()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities = [CreateCapability(scopes: [])];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingConfigurationScopes);
    }

    [Fact]
    public void Validate_RejectsUnexpectedConfigurationScopes()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(requirement: ConfigurationRequirement.None, scopes: [ConfigurationScope.Route]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnexpectedConfigurationScopes);
    }

    [Fact]
    public void Validate_RejectsInvalidConfigurationScope()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(scopes: [ConfigurationScope.Unspecified]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidConfigurationScope);
    }

    [Fact]
    public void Validate_RejectsDuplicateConfigurationScopes()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(scopes: [ConfigurationScope.Route, ConfigurationScope.Route]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateConfigurationScope);
    }

    [Fact]
    public void Validate_RejectsGlobalScopeForGatewayRuntime()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(scopes: [ConfigurationScope.Global]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnsupportedConfigurationScope);
    }

    [Fact]
    public void Validate_AllowsGlobalScopeForControlPlaneDiagnostics()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                type: CapabilityType.Diagnostics,
                host: PluginHost.ControlPlane,
                scopes: [ConfigurationScope.Global]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Validate_RejectsUnspecifiedExecutionScopeForRuntimeCapability()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(executionScope: ExecutionScope.Unspecified),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidExecutionScope);
    }

    [Fact]
    public void Validate_RejectsHostedServiceWithoutBackgroundExecutionScope()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                type: CapabilityType.HostedService,
                scopes: [ConfigurationScope.Gateway],
                executionScope: ExecutionScope.Request),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnsupportedExecutionScope);
    }

    [Fact]
    public void Validate_AllowsConfigurationContributionWithoutExecutionScope()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                type: CapabilityType.ConfigurationContribution,
                host: PluginHost.ControlPlane,
                scopes: [ConfigurationScope.Global],
                executionScope: ExecutionScope.Unspecified),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Validate_RejectsConfigurationContributionWithRuntimeExecutionScope()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                type: CapabilityType.ConfigurationContribution,
                host: PluginHost.ControlPlane,
                scopes: [ConfigurationScope.Global],
                executionScope: ExecutionScope.Request),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.UnsupportedExecutionScope);
    }

    [Fact]
    public void Validate_AllowsMultipleCapabilities()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(),
            CreateCapability(
                id: "com.example.sample-plugin.diagnostics",
                type: CapabilityType.Diagnostics,
                host: PluginHost.ControlPlane,
                scopes: [ConfigurationScope.Global]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Validate_AllowsCapabilityDependenciesAndOrdering()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                dependencies:
                [
                    new CapabilityDependency
                    {
                        Capability = new CapabilityReference
                        {
                            PluginId = "com.example.provider",
                            CapabilityId = "com.example.provider.consumer-context",
                        },
                        MinimumContractVersion = "1.0.0",
                    },
                ],
                ordering: new CapabilityOrdering
                {
                    Before =
                    [
                        new CapabilityReference
                        {
                            PluginId = "com.example.audit",
                            CapabilityId = "com.example.audit.logging",
                        },
                    ],
                    After =
                    [
                        new CapabilityReference
                        {
                            PluginId = "com.example.auth",
                            CapabilityId = "com.example.auth.jwt",
                        },
                    ],
                }),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
        result.Diagnostics.Should().BeEmpty();
    }

    [Fact]
    public void Validate_RejectsInvalidCapabilityDependencyReference()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                dependencies:
                [
                    new CapabilityDependency
                    {
                        Capability = new CapabilityReference
                        {
                            PluginId = "not a valid id",
                            CapabilityId = "com.example.provider.consumer-context",
                        },
                    },
                ]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityDependencyReference);
    }

    [Fact]
    public void Validate_RejectsInvalidCapabilityDependencyVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                dependencies:
                [
                    new CapabilityDependency
                    {
                        Capability = CreateCapabilityReference(),
                        MinimumContractVersion = "1.0",
                    },
                ]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityDependencyVersion);
    }

    [Fact]
    public void Validate_RejectsDuplicateCapabilityDependencies()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                dependencies:
                [
                    new CapabilityDependency { Capability = CreateCapabilityReference() },
                    new CapabilityDependency { Capability = CreateCapabilityReference() },
                ]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateCapabilityDependency);
    }

    [Fact]
    public void Validate_RejectsSelfCapabilityDependency()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                dependencies:
                [
                    new CapabilityDependency
                    {
                        Capability = new CapabilityReference
                        {
                            PluginId = ValidPluginId,
                            CapabilityId = ValidCapabilityId,
                        },
                    },
                ]),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.SelfCapabilityDependency);
    }

    [Fact]
    public void Validate_RejectsInvalidCapabilityOrderingReference()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                ordering: new CapabilityOrdering
                {
                    Before =
                    [
                        new CapabilityReference
                        {
                            PluginId = "com.example.audit",
                            CapabilityId = "not a valid id",
                        },
                    ],
                }),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidCapabilityOrderingReference);
    }

    [Fact]
    public void Validate_RejectsDuplicateCapabilityOrdering()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                ordering: new CapabilityOrdering
                {
                    Before = [CreateCapabilityReference(), CreateCapabilityReference()],
                }),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateCapabilityOrdering);
    }

    [Fact]
    public void Validate_RejectsSelfCapabilityOrdering()
    {
        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                ordering: new CapabilityOrdering
                {
                    After =
                    [
                        new CapabilityReference
                        {
                            PluginId = ValidPluginId,
                            CapabilityId = ValidCapabilityId,
                        },
                    ],
                }),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.SelfCapabilityOrdering);
    }

    [Fact]
    public void Validate_RejectsConflictingCapabilityOrdering()
    {
        var release = CreateCapabilityReference();

        var manifest = CreateValidManifest();
        manifest.Capabilities =
        [
            CreateCapability(
                ordering: new CapabilityOrdering
                {
                    Before = [release],
                    After = [CreateCapabilityReference()],
                }),
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.ConflictingCapabilityOrdering);
    }

    [Fact]
    public void Validate_RejectsInvalidDependencyPluginId()
    {
        var manifest = CreateValidManifest();
        manifest.Dependencies =
        [
            new PluginDependency { PluginId = "not a valid id" },
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidDependencyPluginId);
    }

    [Fact]
    public void Validate_RejectsNullDependency()
    {
        var manifest = CreateValidManifest();
        manifest.Dependencies = [null!];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidDependencyPluginId);
    }

    [Fact]
    public void Validate_RejectsDuplicateDependencyIds()
    {
        var manifest = CreateValidManifest();
        manifest.Dependencies =
        [
            new PluginDependency { PluginId = "com.example.shared" },
            new PluginDependency { PluginId = "com.example.shared" },
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateDependencyId);
    }

    [Fact]
    public void Validate_RejectsSelfDependency()
    {
        var manifest = CreateValidManifest();
        manifest.Dependencies =
        [
            new PluginDependency { PluginId = ValidPluginId },
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.SelfDependency);
    }

    [Fact]
    public void Validate_RejectsInvalidDependencyVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Dependencies =
        [
            new PluginDependency
            {
                PluginId = "com.example.shared",
                MinimumVersion = "1.0",
            },
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidDependencyVersion);
    }

    [Fact]
    public void Validate_AllowsOptionalDependencyWithoutVersion()
    {
        var manifest = CreateValidManifest();
        manifest.Dependencies =
        [
            new PluginDependency
            {
                PluginId = "com.example.shared",
                IsOptional = true,
            },
        ];

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_RejectsDeprecatedWithoutReason()
    {
        var manifest = CreateValidManifest();
        manifest.Deprecation = new PluginDeprecation { IsDeprecated = true };

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.MissingDeprecationReason);
    }

    [Fact]
    public void Validate_RejectsInvalidReplacementPluginId()
    {
        var manifest = CreateValidManifest();
        manifest.Deprecation = new PluginDeprecation
        {
            IsDeprecated = true,
            Reason = "Replaced.",
            ReplacementPluginId = "not a valid id",
        };

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidReplacementPluginId);
    }

    [Fact]
    public void Validate_RejectsInvalidRetirementDate()
    {
        var manifest = CreateValidManifest();
        manifest.Deprecation = new PluginDeprecation
        {
            IsDeprecated = true,
            Reason = "Retired.",
            RetireAfter = "not-a-date",
        };

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().ContainSingle(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidRetirementDate);
    }

    [Fact]
    public void Validate_AcceptsDeprecationWithReplacementAndRetirementDate()
    {
        var manifest = CreateValidManifest();
        manifest.Deprecation = new PluginDeprecation
        {
            IsDeprecated = true,
            Reason = "Replaced by the new Plugin.",
            ReplacementPluginId = "com.example.replacement",
            RetireAfter = "2027-01-01T00:00:00Z",
        };

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public void Validate_ReportsMultipleDiagnostics()
    {
        var manifest = CreateValidManifest();
        manifest.Name = null;
        manifest.Publisher = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.IsValid.Should().BeFalse();
        result.Diagnostics.Select(diagnostic => diagnostic.Code)
            .Should()
            .Contain(PluginDiagnosticCodes.MissingPluginName)
            .And.Contain(PluginDiagnosticCodes.MissingPublisher);
    }

    [Fact]
    public void Validate_DiagnosticsUseManifestValidationStage()
    {
        var manifest = CreateValidManifest();
        manifest.Name = null;

        var result = PluginManifestValidator.Validate(manifest);

        result.Diagnostics.Should().OnlyContain(
            diagnostic => diagnostic.Stage == DiagnosticStage.ManifestValidation &&
                          diagnostic.Severity == DiagnosticSeverity.Error);
    }

    private static PluginCapabilityDescriptor CreateCapability(
        string id = ValidCapabilityId,
        CapabilityType type = CapabilityType.Middleware,
        PluginHost host = PluginHost.GatewayRuntime,
        string? contractVersion = "1.0.0",
        ConfigurationRequirement requirement = ConfigurationRequirement.Optional,
        IReadOnlyList<ConfigurationScope>? scopes = null,
        ExecutionScope executionScope = ExecutionScope.Request,
        IReadOnlyList<CapabilityDependency>? dependencies = null,
        CapabilityOrdering? ordering = null) => new()
        {
            Id = id,
            Name = "Request header",
            Description = "Adds a request header.",
            Type = type,
            Host = host,
            ContractVersion = contractVersion,
            ConfigurationRequirement = requirement,
            SupportedConfigurationScopes = scopes ?? [ConfigurationScope.Route],
            ExecutionScope = executionScope,
            Dependencies = dependencies,
            Ordering = ordering,
        };

    private static CapabilityReference CreateCapabilityReference() => new()
    {
        PluginId = "com.example.provider",
        CapabilityId = "com.example.provider.consumer-context",
    };

    private static PluginManifest CreateValidManifest() => new()
    {
        ManifestVersion = "1.0",
        Id = ValidPluginId,
        Name = "Sample Plugin",
        Version = "1.2.3",
        Description = "A sample Plugin.",
        Publisher = "Example",
        License = "Apache-2.0",
        DocumentationUrl = "https://example.com/docs",
        SourceRepository = "https://github.com/example/sample-plugin",
        PackageId = "Example.SamplePlugin",
        PackageDigest = "sha256:abc123",
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = ["net10.0"],
            SupportedOcelotVersions = ["18.0.0"],
        },
        Capabilities =
        [
            CreateCapability(),
        ],
        Dependencies =
        [
            new PluginDependency
            {
                PluginId = "com.example.shared",
                MinimumVersion = "1.0.0",
            },
        ],
        Deprecation = new PluginDeprecation { IsDeprecated = false },
    };
}
