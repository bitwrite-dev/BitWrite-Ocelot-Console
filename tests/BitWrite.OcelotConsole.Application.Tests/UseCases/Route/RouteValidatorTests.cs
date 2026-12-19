using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Moq;
using Xunit;
using DomainConfigurationHash = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.ConfigurationHash;
using DomainGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginBinding = BitWrite.OcelotConsole.Domain.Aggregates.Route.PluginBinding;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using DomainRoute = BitWrite.OcelotConsole.Domain.Aggregates.Route.Route;
using DomainService = BitWrite.OcelotConsole.Domain.Aggregates.Service.Service;
using DomainValidationError = BitWrite.OcelotConsole.Domain.Services.ValidationError;
using MinimalGlobalConfig = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using PluginGroup = BitWrite.OcelotConsole.Plugin.Abstractions.PluginGroup;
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
        IReadOnlyList<DomainPluginBinding>? pluginBindings = null,
        string? friendlyKey = "test-route") =>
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
                FriendlyKey = friendlyKey,
                PluginBindings = pluginBindings ?? Array.Empty<DomainPluginBinding>()
            },
            RouteKey.Create(DomainHttpMethod.Get, UpstreamPath.From("/api/test")),
            existingId,
            features ?? new List<string>());

    private void ServiceExists(ServiceId id) =>
        _serviceRepository.Setup(r => r.GetAsync(id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DomainService.Create("svc"));

    [Fact]
    public async Task ValidateAsync_ShouldRejectARequiredMissingPlugin()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin.required") });
        var input = ValidInput(pluginBindings: new[]
        {
            new DomainPluginBinding(DomainPluginId.From("plugin.required"), Required: true)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error =>
            error.Field == "pluginBindings[0]" &&
            error.Code == "PLUGIN_BINDING_REQUIRED_MISSING");
    }

    [Fact]
    public async Task ValidateAsync_ShouldWarnForAnOptionalMissingPlugin()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin.optional") });
        var input = ValidInput(pluginBindings: new[]
        {
            new DomainPluginBinding(DomainPluginId.From("plugin.optional"), Required: false)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Warnings.Should().ContainSingle(warning =>
            warning.Field == "pluginBindings[0]" &&
            warning.Code == "PLUGIN_BINDING_OPTIONAL_MISSING");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectAnUnknownOptionalPlugin()
    {
        var input = ValidInput(pluginBindings: new[]
        {
            new DomainPluginBinding(DomainPluginId.From("plugin.unknown"), Required: false)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error =>
            error.Field == "pluginBindings[0]" &&
            error.Code == "PLUGIN_BINDING_UNKNOWN");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectARequiredPluginWithoutImplementation()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin.disabled") });
        _pluginRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainPlugin> { Registered("plugin.disabled") });
        var input = ValidInput(pluginBindings: new[]
        {
            new DomainPluginBinding(DomainPluginId.From("plugin.disabled"), Required: true)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(error =>
            error.Field == "pluginBindings[0]" &&
            error.Code == "PLUGIN_BINDING_REQUIRED_UNAVAILABLE");
    }

    [Fact]
    public async Task ValidateAsync_ShouldWarnForAnOptionalPluginWithoutImplementation()
    {
        _pluginCatalog.SetupGet(c => c.Manifests)
            .Returns(new[] { Manifest("plugin.disabled-optional") });
        _pluginRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainPlugin> { Registered("plugin.disabled-optional") });
        var input = ValidInput(pluginBindings: new[]
        {
            new DomainPluginBinding(
                DomainPluginId.From("plugin.disabled-optional"),
                Required: false)
        });
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeTrue();
        result.Warnings.Should().ContainSingle(warning =>
            warning.Field == "pluginBindings[0]" &&
            warning.Code == "PLUGIN_BINDING_OPTIONAL_UNAVAILABLE");
    }

    private static PluginManifest Manifest(string pluginId) =>
        new()
        {
            Id = pluginId,
            Group = PluginGroup.ServiceRoute
        };

    private static DomainPlugin Registered(string pluginId) =>
        DomainPlugin.Register(
            DomainPluginId.From(pluginId),
            new BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationMetadata(
                "1.0",
                "Test",
                "1.0.0",
                null,
                "BitWrite",
                null,
                null,
                null,
                "test.package",
                "sha256:test",
                BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.ServiceRoute,
                new BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginCompatibilityMetadata(
                    "1.0.0", ["net10.0"], ["20.0.0"]),
                [],
                [],
                [],
                null));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task ValidateAsync_ShouldRejectAMissingRouteKey(string? key)
    {
        var input = ValidInput(friendlyKey: key);
        ServiceExists(input.Configuration.ServiceId);

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error =>
            error.Field == "key" && error.Code == "ROUTE_KEY_REQUIRED");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectADuplicateRouteKeyWithinTheSameService()
    {
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);
        _routeRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainRoute>
            {
                ARoute("test-route", input.Configuration.ServiceId),
            });

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error =>
            error.Field == "key" && error.Code == "DUPLICATE_ROUTE_KEY");
    }

    [Fact]
    public async Task ValidateAsync_ShouldRejectADuplicateRouteKeyAcrossServices()
    {
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);
        _routeRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainRoute>
            {
                // Same key, different Service: uniqueness is deployment-wide.
                ARoute("test-route", ServiceId.From(Guid.NewGuid())),
            });

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(error =>
            error.Field == "key" && error.Code == "DUPLICATE_ROUTE_KEY");
    }

    [Fact]
    public async Task ValidateAsync_ShouldAcceptAUniqueRouteKeyAcrossServices()
    {
        var input = ValidInput();
        ServiceExists(input.Configuration.ServiceId);
        _routeRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainRoute>
            {
                ARoute("another-route", ServiceId.From(Guid.NewGuid())),
            });

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().NotContain(error => error.Field == "key");
    }

    [Fact]
    public async Task ValidateAsync_ShouldExcludeTheRouteBeingEditedFromKeyUniqueness()
    {
        var existing = ARoute("test-route", ServiceId.New());
        var input = ValidInput(existingId: existing.Id);
        ServiceExists(input.Configuration.ServiceId);
        _routeRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainRoute> { existing });

        var result = await _validator.ValidateAsync(input);

        result.IsValid.Should().BeTrue();
        result.Errors.Should().NotContain(error => error.Code == "DUPLICATE_ROUTE_KEY");
    }

    private static DomainRoute ARoute(string key, ServiceId serviceId) =>
        DomainRoute.Create(
            DomainHttpMethod.Get,
            UpstreamPath.From($"/api/{key}"),
            serviceId,
            new List<DownstreamTarget> { DownstreamTarget.Create("http", "localhost", 5001) },
            key);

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
    public async Task ValidateAsync_ShouldPointAnOcelotFeatureFailureAtTheFieldThatEnabledIt()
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
