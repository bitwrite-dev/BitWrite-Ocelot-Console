using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.Plugins;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using FluentAssertions;
using Moq;
using Xunit;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class ListAvailablePluginsQueryHandlerTests
{
    [Fact]
    public async Task HandleAsync_ShouldReturnManifestsFromRegistry()
    {
        var manifest = new PluginManifest(
            "plugin-a",
            "Plugin A",
            "1.0.0",
            "First plugin",
            PluginScope.Global,
            new[] { "plugin-a" },
            DefaultConfiguration: """{"limit":5}""");
        var registry = new Mock<IPluginRegistry>();
        registry.SetupGet(r => r.Manifests).Returns(new[] { manifest });
        var handler = new ListAvailablePluginsQueryHandler(registry.Object);

        var result = await handler.HandleAsync(new ListAvailablePluginsQuery());

        result.Should().ContainSingle();
        result[0].Id.Should().Be("plugin-a");
        result[0].Name.Should().Be("Plugin A");
        result[0].Scope.Should().Be(PluginScope.Global);
        result[0].DefaultConfiguration.Should().Be("""{"limit":5}""");
    }
}

public class InstallPluginCommandHandlerTests
{
    private readonly Mock<IPluginRepository> _repository = new();
    private readonly Mock<IDomainEventDispatcher> _dispatcher = new();
    private readonly Mock<IPluginRegistry> _registry = new();

    [Fact]
    public async Task HandleAsync_ShouldRejectPluginThatIsNotDeployed()
    {
        _registry.Setup(r => r.Find("plugin-unknown")).Returns((IOcelotPlugin?)null);
        var handler = new InstallPluginCommandHandler(_repository.Object, _dispatcher.Object, _registry.Object);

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
        _registry.Setup(r => r.Find(plugin.Manifest.Id)).Returns(plugin);
        _repository
            .Setup(r => r.GetAsync(It.IsAny<PluginId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPlugin?)null);
        _repository
            .Setup(r => r.AddAsync(It.IsAny<DomainPlugin>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _dispatcher
            .Setup(d => d.DispatchAsync(It.IsAny<DomainEvent>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var handler = new InstallPluginCommandHandler(_repository.Object, _dispatcher.Object, _registry.Object);

        // The client-supplied name/version/description/scope must be ignored.
        var result = await handler.HandleAsync(new InstallPluginCommand(
            plugin.Manifest.Id, "Client Name", "9.9.9", "client description", "Route"));

        result.Id.Value.Should().Be(plugin.Manifest.Id);
        result.Name.Should().Be(plugin.Manifest.Name);
        result.Version.Should().Be(plugin.Manifest.Version);
        result.Scope.Value.Should().Be(plugin.Manifest.Scope.Value);
        result.Capabilities.Should().Contain(plugin.Manifest.Capabilities[0]);
        result.Configuration.Should().Be(plugin.Manifest.DefaultConfiguration);
    }

    [Fact]
    public async Task HandleAsync_ShouldRejectDuplicateInstall()
    {
        var plugin = new FakePlugin();
        _registry.Setup(r => r.Find(plugin.Manifest.Id)).Returns(plugin);
        _repository
            .Setup(r => r.GetAsync(It.IsAny<PluginId>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DomainPlugin.Install(
                plugin.Manifest.Id,
                plugin.Manifest.Name,
                plugin.Manifest.Version));

        var handler = new InstallPluginCommandHandler(_repository.Object, _dispatcher.Object, _registry.Object);

        var act = () => handler.HandleAsync(
            new InstallPluginCommand(plugin.Manifest.Id, "X", "1.0.0"));

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    private sealed class FakePlugin : IOcelotPlugin
    {
        public PluginManifest Manifest { get; } = new(
            "plugin-rate-limiting",
            "Rate Limiting",
            "1.0.0",
            "Enforces a rate limit.",
            PluginScope.Global,
            new[] { "plugin-rate-limiting" },
            DefaultConfiguration: """{"limit":100,"period":"Minute"}""");

        public void ConfigureRoute(PluginRouteContext context)
        {
        }
    }
}
