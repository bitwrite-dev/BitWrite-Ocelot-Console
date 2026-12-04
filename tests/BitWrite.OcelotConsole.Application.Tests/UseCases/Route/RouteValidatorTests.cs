using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Moq;
using Xunit;
using DomainCapabilityBinding = BitWrite.OcelotConsole.Domain.Aggregates.Route.CapabilityBinding;
using DomainCapabilityId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.CapabilityId;
using DomainConfigurationHash = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.ConfigurationHash;
using DomainGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginCapability = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginCapability;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using DomainService = BitWrite.OcelotConsole.Domain.Aggregates.Service.Service;
using DomainValidationError = BitWrite.OcelotConsole.Domain.Services.ValidationError;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PluginCapabilityDescriptor = BitWrite.OcelotConsole.Plugin.Abstractions.PluginCapabilityDescriptor;
using PluginManifest = BitWrite.OcelotConsole.Plugin.Abstractions.PluginManifest;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Route;

public class RouteValidatorTests
{
    private readonly Mock<IRouteRepository> _routeRepository;
    private readonly Mock<IServiceRepository> _serviceRepository;
    private readonly Mock<IPluginRepository> _pluginRepository;
    private readonly Mock<IConfigurationPluginCatalog> _pluginCatalog;
    private readonly Mock<IConfigurationBuilder> _configurationBuilder;
    private readonly Mock<IRouteConflictDetector> _conflictDetector;
    private readonly Mock<IConfigurationConsistencyValidator> _consistencyValidator;
    private readonly Mock<IConfigurationCanonicalizer> _canonicalizer;
    private readonly Mock<ISnapshotIntegrityVerifier> _integrityVerifier;
    private readonly RouteValidator _validator;

    public RouteValidatorTests()
    {
        _routeRepository = new Mock<IRouteRepository>();
        _serviceRepository = new Mock<IServiceRepository>();
        _pluginRepository = new Mock<IPluginRepository>();
        _pluginCatalog = new Mock<IConfigurationPluginCatalog>();
        _configurationBuilder = new Mock<IConfigurationBuilder>();
        _conflictDetector = new Mock<IRouteConflictDetector>();
        _consistencyValidator = new Mock<IConfigurationConsistencyValidator>();
        _canonicalizer = new Mock<IConfigurationCanonicalizer>();
        _integrityVerifier = new Mock<ISnapshotIntegrityVerifier>();

        // Defaults for a route with nothing wrong with it.
        _routeRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainRoute>());
        _pluginRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>());
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(Array.Empty<BitWrite.OcelotConsole.Plugin.Abstractions.PluginManifest>());
        _conflictDetector.Setup(d => d.DetectConflicts(
                It.IsAny<RouteKey>(),
                It.IsAny<IEnumerable<(RouteId Id, RouteKey Key)>>(),
                It.IsAny<RouteId?>()))
            .Returns(Array.Empty<RouteKey>());
        _consistencyValidator.Setup(v => v.ValidateDownstreamTargets(It.IsAny<IEnumerable<DownstreamTarget>>()))
            .Returns(Array.Empty<DomainValidationError>());
        _consistencyValidator.Setup(v => v.ValidateGlobalConfiguration(
                It.IsAny<OcelotVersion>(), It.IsAny<IEnumerable<string>>()))
            .Returns(Array.Empty<DomainValidationError>());
        _configurationBuilder.Setup(b => b.BuildConfiguration(
                It.IsAny<IReadOnlyList<RouteConfiguration>>(),
                It.IsAny<DomainGlobalConfig>(),
                It.IsAny<OcelotVersion>(),
                It.IsAny<IReadOnlyList<BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin>>()))
            .Returns(new OcelotConfiguration());
        _canonicalizer.Setup(c => c.CanonicalizeJson(It.IsAny<OcelotConfiguration>()))
            .Returns("{}");
        _integrityVerifier.Setup(v => v.ComputeHash(It.IsAny<string>()))
            .Returns(DomainConfigurationHash.FromString(new string('a', 64)));

        _validator = new RouteValidator(
            _routeRepository.Object,
            _serviceRepository.Object,
            _pluginRepository.Object,
            _pluginCatalog.Object,
            _configurationBuilder.Object,
            _conflictDetector.Object,
            _consistencyValidator.Object,
            _canonicalizer.Object,
            _integrityVerifier.Object);
    }

    private RouteValidationInput ValidInput(
        RouteId? existingId = null,
        IReadOnlyList<string>? features = null,
        IReadOnlyList<DomainCapabilityBinding>? capabilityBindings = null) =>
        new(
            new RouteConfiguration
            {
                Id = default!,
                Host = null,
                Method = DomainHttpMethod.Get,
                UpstreamPath = UpstreamPath.From("/api/test"),
                ServiceId = ServiceId.From(Guid.NewGuid()),
                DownstreamTargets = new List<DownstreamTarget>
                {
                    DownstreamTarget.Create("http", "localhost", 5001)
                },
                CapabilityBindings = capabilityBindings ?? Array.Empty<DomainCapabilityBinding>()
            },
            RouteKey.Create(DomainHttpMethod.Get, UpstreamPath.From("/api/test")),
            existingId,
            features ?? new List<string>());

    private void ServiceExists(ServiceId id) =>
        _serviceRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DomainService.Create("svc"));

    [Fact]
    public async Task ValidateAsync_ShouldRejectARequiredMissingCapability()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin-test", "capability.required") });
        var input = ValidInput(capabilityBindings: new[]
        {
            new DomainCapabilityBinding(DomainCapabilityId.From("capability.required"), Required: true)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error =>
            error.Field == "capabilityBindings[0]" &&
            error.Code == "CAPABILITY_BINDING_REQUIRED_MISSING");
    }

    [Fact]
    public async Task ValidateAsync_ShouldWarnForAnOptionalMissingCapability()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin-test", "capability.optional") });
        var input = ValidInput(capabilityBindings: new[]
        {
            new DomainCapabilityBinding(DomainCapabilityId.From("capability.optional"), Required: false)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Warnings.Should().ContainSingle(warning =>
            warning.Field == "capabilityBindings[0]" &&
            warning.Code == "CAPABILITY_BINDING_OPTIONAL_MISSING");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectAnUnknownOptionalCapability()
    {
        var input = ValidInput(capabilityBindings: new[]
        {
            new DomainCapabilityBinding(DomainCapabilityId.From("capability.unknown"), Required: false)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error =>
            error.Field == "capabilityBindings[0]" &&
            error.Code == "CAPABILITY_BINDING_UNKNOWN");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectARequiredDisabledCapability()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin-test", "capability.disabled") });
        _pluginRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainPlugin> { Installed("capability.disabled", enabled: false) });
        var input = ValidInput(capabilityBindings: new[]
        {
            new DomainCapabilityBinding(DomainCapabilityId.From("capability.disabled"), Required: true)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error =>
            error.Field == "capabilityBindings[0]" &&
            error.Code == "CAPABILITY_BINDING_REQUIRED_DISABLED");
    }

    [Fact]
    public async Task ValidateAsync_ShouldWarnForAnOptionalDisabledCapability()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin-test", "capability.disabled-optional") });
        _pluginRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainPlugin> { Installed("capability.disabled-optional", enabled: false) });
        var input = ValidInput(capabilityBindings: new[]
        {
            new DomainCapabilityBinding(
                DomainCapabilityId.From("capability.disabled-optional"),
                Required: false)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeTrue();
        result.Warnings.Should().ContainSingle(warning =>
            warning.Field == "capabilityBindings[0]" &&
            warning.Code == "CAPABILITY_BINDING_OPTIONAL_DISABLED");
    }

    private static PluginManifest Manifest(string pluginId, params string[] capabilityIds) =>
        new()
        {
            Id = pluginId,
            Capabilities = capabilityIds
                .Select(capabilityId => new PluginCapabilityDescriptor
                {
                    Id = capabilityId,
                    Name = capabilityId
                })
                .ToArray()
        };

    private static DomainPlugin Installed(string capabilityId, bool enabled)
    {
        var plugin = DomainPlugin.Install(
            "plugin-test",
            "Test",
            "1.0.0",
            capabilities: new[]
            {
                new DomainPluginCapability
                {
                    Key = capabilityId,
                    Name = capabilityId
                }
            });

        if (!enabled)
        {
            plugin.Disable();
        }

        return plugin;
    }

    [Fact]
    public async Task ValidateAsync_ShouldBeValid_WhenNothingIsWrong()
    {
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public async Task ValidateAsync_ShouldTagAMissingServiceWithItsField()
    {
        var input = ValidInput();
        // No service registered, so the lookup returns null.

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Should().Match<RouteValidationError>(e =>
                e.Field == "serviceId" && e.Code == "SERVICE_NOT_FOUND");
    }

    [Fact]
    public async Task ValidateAsync_ShouldTagAConflictWithTheKeyField()
    {
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);
        _conflictDetector.Setup(d => d.DetectConflicts(
                It.IsAny<RouteKey>(),
                It.IsAny<IEnumerable<(RouteId Id, RouteKey Key)>>(),
                It.IsAny<RouteId?>()))
            .Returns(new[] { input.Key });

        var result = await _validator.ValidateAsync(input);

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<RouteValidationError>(e => e.Field == "key" && e.Code == "ROUTE_CONFLICT");
    }

    [Fact]
    public async Task ValidateAsync_ShouldTagDownstreamTargetProblems()
    {
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);
        _consistencyValidator.Setup(v => v.ValidateDownstreamTargets(It.IsAny<IEnumerable<DownstreamTarget>>()))
            .Returns(new[] { new DomainValidationError("NO_TARGETS", "at least one target is required") });

        var result = await _validator.ValidateAsync(input);

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<RouteValidationError>(e =>
                e.Field == "downstreamTargets" && e.Code == "NO_TARGETS");
    }

    [Fact]
    public async Task ValidateAsync_ShouldPointACapabilityFailureAtTheFieldThatEnabledIt()
    {
        var input = ValidInput(features: new List<string> { "rate-limiting" });
        ServiceExists(input.Configuration.ServiceId);
        _consistencyValidator.Setup(v => v.ValidateGlobalConfiguration(
                It.IsAny<OcelotVersion>(), It.IsAny<IEnumerable<string>>()))
            .Returns(new[]
            {
                new DomainValidationError("UNSUPPORTED_CAPABILITY", "rate-limiting is not supported")
            });

        var result = await _validator.ValidateAsync(input);

        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("rateLimitOptions");
    }

    [Fact]
    public async Task ValidateAsync_ShouldLeaveWholeRouteProblemsWithoutAField()
    {
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);
        _canonicalizer.Setup(c => c.CanonicalizeJson(It.IsAny<OcelotConfiguration>()))
            .Throws(new InvalidOperationException("bad shape"));

        var result = await _validator.ValidateAsync(input);

        result.Errors.Should().ContainSingle()
            .Which.Should().Match<RouteValidationError>(e =>
                e.Field == null && e.Code == "CONFIGURATION_INVALID");
    }

    [Fact]
    public async Task ValidateAsync_ShouldPassTheDraftIdThroughAsNull()
    {
        // A draft is not stored, so nothing should be excluded from conflicts.
        var input = ValidInput(existingId: null);
        ServiceExists(input.Configuration.ServiceId);

        await _validator.ValidateAsync(input);

        _conflictDetector.Verify(d => d.DetectConflicts(
            It.IsAny<RouteKey>(),
            It.IsAny<IEnumerable<(RouteId Id, RouteKey Key)>>(),
            null));
    }

    [Fact]
    public async Task ValidateAsync_ShouldExcludeAStoredRouteFromItsOwnConflicts()
    {
        var input = ValidInput(existingId: RouteId.New());
        ServiceExists(input.Configuration.ServiceId);

        await _validator.ValidateAsync(input);

        _conflictDetector.Verify(d => d.DetectConflicts(
            It.IsAny<RouteKey>(),
            It.IsAny<IEnumerable<(RouteId Id, RouteKey Key)>>(),
            input.ExistingRouteId));
    }

    [Fact]
    public async Task ValidateAsync_ShouldPersistNothing()
    {
        // The whole point of a draft check: no writes, no events.
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);

        await _validator.ValidateAsync(input);

        _routeRepository.Verify(
            r => r.AddAsync(It.IsAny<DomainRoute>(), It.IsAny<CancellationToken>()),
            Times.Never);
        _routeRepository.Verify(
            r => r.UpdateAsync(It.IsAny<DomainRoute>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }
}
