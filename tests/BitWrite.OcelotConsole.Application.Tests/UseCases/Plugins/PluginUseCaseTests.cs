using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using Xunit;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;
using PublicCapabilityId = BitWrite.OcelotConsole.Plugin.Abstractions.CapabilityId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class ListAvailablePluginsQueryHandlerTests
{
    [Fact]
    public async Task HandleAsync_ShouldReturnManifestsFromCatalog()
    {
        var plugin = new FakePlugin();
        var catalog = new Mock<IConfigurationPluginCatalog>();
        catalog.SetupGet(c => c.Manifests).Returns(new[] { plugin.Manifest });
        catalog.Setup(c => c.Find(plugin.Manifest.Id!)).Returns(plugin);
        var handler = new ListAvailablePluginsQueryHandler(catalog.Object);

        var result = await handler.HandleAsync(new ListAvailablePluginsQuery());

        result.Should().ContainSingle();
        result[0].Id.Should().Be("plugin-rate-limiting");
        result[0].Name.Should().Be("Rate Limiting");
        result[0].Scope.Should().Be(PluginScope.Route);
        result[0].DefaultConfiguration.Should().Be("""{"limit":100,"period":"Minute"}""");
    }
}

public class InstallPluginCommandHandlerTests
{
    private readonly Mock<IPluginRepository> _repository = new();
    private readonly Mock<IDomainEventDispatcher> _dispatcher = new();
    private readonly Mock<IConfigurationPluginCatalog> _catalog = new();

    [Fact]
    public async Task HandleAsync_ShouldRejectPluginThatIsNotDeployed()
    {
        _catalog.Setup(c => c.Find("plugin-unknown")).Returns((IConfigurationPlugin?)null);
        var handler = new InstallPluginCommandHandler(_repository.Object, _dispatcher.Object, _catalog.Object);

        var act = () => handler.HandleAsync(new InstallPluginCommand("plugin-unknown", "X", "1.0.0"));

        var exception = await act.Should().ThrowAsync<DomainException>();
        exception.Which.ErrorCode.Should().Be("PLUGIN_NOT_AVAILABLE");
        _repository.Verify(
            r => r.AddAsync(It.IsAny<DomainPlugin>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task HandleAsync_ShouldDeriveMetadataFromManifest()
    {
        var plugin = new FakePlugin();
        _catalog.Setup(c => c.Find(plugin.Manifest.Id!)).Returns(plugin);
        _repository
            .Setup(r => r.GetAsync(It.IsAny<DomainPluginId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPlugin?)null);
        _repository
            .Setup(r => r.AddAsync(It.IsAny<DomainPlugin>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _dispatcher
            .Setup(d => d.DispatchAsync(It.IsAny<DomainEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var handler = new InstallPluginCommandHandler(_repository.Object, _dispatcher.Object, _catalog.Object);

        // The client-supplied name/version/description/scope must be ignored.
        var result = await handler.HandleAsync(new InstallPluginCommand(
            plugin.Manifest.Id!, "Client Name", "9.9.9", "client description", "Route"));

        result.Id.Value.Should().Be(plugin.Manifest.Id);
        result.Name.Should().Be(plugin.Manifest.Name);
        result.Version.Should().Be(plugin.Manifest.Version);
        result.Scope.Should().Be(PluginScope.Route);
        result.Capabilities.Should().Contain("plugin-rate-limiting");
        result.Configuration.Should().Be("""{"limit":100,"period":"Minute"}""");
    }

    [Fact]
    public async Task HandleAsync_ShouldRejectDuplicateInstall()
    {
        var plugin = new FakePlugin();
        _catalog.Setup(c => c.Find(plugin.Manifest.Id!)).Returns(plugin);
        _repository
            .Setup(r => r.GetAsync(It.IsAny<DomainPluginId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DomainPlugin.Install(
                plugin.Manifest.Id!,
                plugin.Manifest.Name!,
                plugin.Manifest.Version!));

        var handler = new InstallPluginCommandHandler(_repository.Object, _dispatcher.Object, _catalog.Object);

        var act = () => handler.HandleAsync(
            new InstallPluginCommand(plugin.Manifest.Id!, "X", "1.0.0"));

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}

internal sealed class FakePlugin : IConfigurationPlugin
{
    public PluginManifest Manifest { get; } = new()
    {
        ManifestVersion = "1.0",
        Id = "plugin-rate-limiting",
        Name = "Rate Limiting",
        Version = "1.0.0",
        Description = "Enforces a rate limit.",
        Publisher = "BitWrite",
        Compatibility = new PluginCompatibility
        {
            MinimumBitWriteVersion = "1.0.0",
            SupportedTargetFrameworks = new[] { "net10.0" },
            SupportedOcelotVersions = new[] { "18.0.0" }
        },
        Capabilities = new[]
        {
            new PluginCapabilityDescriptor
            {
                Id = "plugin-rate-limiting",
                Name = "Rate Limiting",
                Type = CapabilityType.ConfigurationContribution,
                Host = PluginHost.ControlPlane,
                ContractVersion = "1.0.0",
                ConfigurationRequirement = ConfigurationRequirement.Optional,
                SupportedConfigurationScopes = new[] { ConfigurationScope.Route },
                ExecutionScope = ExecutionScope.Unspecified
            }
        }
    };

    public IReadOnlyList<IConfigurationCapability> ConfigurationCapabilities { get; } =
        new IConfigurationCapability[] { new FakeCapability() };
}

internal sealed class FakeCapability : IConfigurationCapability
{
    public PublicCapabilityId Id { get; } = PublicCapabilityId.Create("plugin-rate-limiting");

    public ConfigurationSchema? GetSchema(ConfigurationScope scope) =>
        scope == ConfigurationScope.Route
            ? new ConfigurationSchema
            {
                Scope = ConfigurationScope.Route,
                SchemaVersion = "1.0.0",
                JsonSchema = """{"type":"object"}""",
                DefaultConfiguration = """{"limit":100,"period":"Minute"}"""
            }
            : null;

    public ValueTask<ConfigurationContributionResult> ContributeAsync(
        ConfigurationContributionContext context,
        CancellationToken cancellationToken) =>
        ValueTask.FromResult(ConfigurationContributionResult.NoOp);
}
