using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Moq;
using Xunit;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginRegistrationUseCasesTests
{
    private readonly Mock<IPluginRepository> _plugins = new();
    private readonly Mock<IPluginManifestCatalog> _catalog = new();
    private readonly Mock<IPluginReferenceInspector> _references = new();
    private readonly Mock<IDomainEventDispatcher> _events = new();

    public PluginRegistrationUseCasesTests()
    {
        _events.Setup(dispatcher => dispatcher.DispatchAsync(
                It.IsAny<DomainEvent>(),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    [Fact]
    public async Task Register_PreservesTheExactManifestIdentity()
    {
        var fake = new FakePlugin();
        fake.Manifest.Id = "Com.Example_Plugin";
        fake.Manifest.PackageDigest = new string('a', 64);
        _catalog.Setup(catalog => catalog.FindAsync("Com.Example_Plugin", It.IsAny<CancellationToken>())).ReturnsAsync(fake.Manifest);
        _plugins.Setup(repository => repository.AddFencedAsync(
                It.IsAny<DomainPlugin>(),
                "epoch:1:owner",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PluginRegistrationLifecycleToken(7, 1));
        var fenced = new Mock<IFencedDistributedLock>();
        fenced.Setup(lockService => lockService.AcquireFencedAsync(
                "plugin-reference:Com.Example_Plugin",
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:owner", null));
        fenced.Setup(lockService => lockService.ReleaseAsync(
                "plugin-reference:Com.Example_Plugin",
                "epoch:1:owner",
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var handler = new RegisterPluginCommandHandler(
            _plugins.Object,
            _catalog.Object,
            _events.Object,
            fenced.Object);

        var result = await handler.HandleAsync(new RegisterPluginCommand("Com.Example_Plugin"));

        result.PluginId.Should().Be("Com.Example_Plugin");
        result.Manifest.Id.Should().Be("Com.Example_Plugin");
        result.Manifest.PackageDigest.Should().Be(new string('a', 64));
        result.RegistrationRevision.Should().Be(1);
        _plugins.Verify(repository => repository.AddFencedAsync(
            It.Is<DomainPlugin>(plugin =>
                plugin.Id.Value == "Com.Example_Plugin" &&
                plugin.RegistrationIncarnation == 7),
            "epoch:1:owner",
            It.IsAny<CancellationToken>()), Times.Once);
        _plugins.Verify(repository => repository.AddAsync(
            It.IsAny<DomainPlugin>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Register_RejectsMismatchedRequestedAndManifestIdentity()
    {
        var fake = new FakePlugin();
        fake.Manifest.Id = "Com.Example_Plugin";
        _catalog.Setup(catalog => catalog.FindAsync("Com.Example_Plugin2", It.IsAny<CancellationToken>())).ReturnsAsync(fake.Manifest);
        var fenced = new Mock<IFencedDistributedLock>();
        var handler = new RegisterPluginCommandHandler(
            _plugins.Object,
            _catalog.Object,
            _events.Object,
            fenced.Object);

        var act = () => handler.HandleAsync(new RegisterPluginCommand("Com.Example_Plugin2"));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_ID_MISMATCH");
        fenced.Verify(lockService => lockService.AcquireFencedAsync(
            It.IsAny<string>(),
            It.IsAny<TimeSpan>(),
            It.IsAny<TimeSpan?>(),
            It.IsAny<CancellationToken>()), Times.Never);
        _plugins.Verify(repository => repository.AddFencedAsync(
            It.IsAny<DomainPlugin>(),
            It.IsAny<string>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void LifecycleToken_UsesOpaqueIncarnationAndRevisionIdentity()
    {
        var token = new PluginRegistrationLifecycleToken(7, 3);

        token.ToString().Should().Be("inc-7:rev-3");
        var invalidIncarnation = () => new PluginRegistrationLifecycleToken(0, 1);
        var invalidRevision = () => new PluginRegistrationLifecycleToken(1, 0);
        invalidIncarnation.Should().Throw<DomainException>();
        invalidRevision.Should().Throw<DomainException>();
    }

    [Fact]
    public async Task Replace_IdenticalMetadataIsANoOp()
    {
        var fake = new FakePlugin();
        var existing = DomainPlugin.Register(
            DomainPluginId.From(fake.Manifest.Id!),
            PluginRegistrationMapper.FromManifest(fake.Manifest));
        existing.AssignRegistrationIncarnation(1);
        _catalog.Setup(catalog => catalog.FindAsync(fake.Manifest.Id!, It.IsAny<CancellationToken>())).ReturnsAsync(fake.Manifest);
        _plugins.Setup(repository => repository.GetAsync(
                existing.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _plugins.Setup(repository => repository.ValidateFencedLifecycleAsync(
                existing.Id,
                1,
                1,
                "epoch:1:owner",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var handler = new ReplacePluginRegistrationCommandHandler(
            _plugins.Object,
            _catalog.Object,
            _events.Object,
            FencedLock().Object);

        var result = await handler.HandleAsync(
            new ReplacePluginRegistrationCommand(fake.Manifest.Id!, 1, 1));

        result.RegistrationRevision.Should().Be(1);
        result.UpdatedAt.Should().Be(existing.UpdatedAt);
        _plugins.Verify(repository => repository.ValidateFencedLifecycleAsync(
            existing.Id,
            1,
            1,
            "epoch:1:owner",
            It.IsAny<CancellationToken>()), Times.Once);
        _plugins.Verify(repository => repository.TryUpdateAsync(
            It.IsAny<DomainPlugin>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Never);

    }

    [Fact]
    public async Task Replace_RejectsAStaleRevisionEvenWhenMetadataIsIdentical()
    {
        var fake = new FakePlugin();
        var existing = DomainPlugin.Register(
            DomainPluginId.From(fake.Manifest.Id!),
            PluginRegistrationMapper.FromManifest(fake.Manifest));
        existing.AssignRegistrationIncarnation(1);
        _catalog.Setup(catalog => catalog.FindAsync(fake.Manifest.Id!, It.IsAny<CancellationToken>())).ReturnsAsync(fake.Manifest);
        _plugins.Setup(repository => repository.GetAsync(
                existing.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _plugins.Setup(repository => repository.TryUpdateAsync(
                existing,
                0,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);
        var handler = new ReplacePluginRegistrationCommandHandler(
            _plugins.Object,
            _catalog.Object,
            _events.Object,
            FencedLock().Object);

        var act = () => handler.HandleAsync(
            new ReplacePluginRegistrationCommand(fake.Manifest.Id!, 1, 0));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_REVISION_CONFLICT");
        _plugins.Verify(repository => repository.TryUpdateAsync(
            It.IsAny<DomainPlugin>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Replace_RejectsAGroupChange()
    {
        var fake = new FakePlugin();
        fake.Manifest.Group = PluginGroup.Gateway;
        var existing = DomainPlugin.Register(
            DomainPluginId.From(fake.Manifest.Id!),
            PluginRegistrationMapper.FromManifest(fake.Manifest) with
            {
                Group = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationGroup.ServiceRoute,
            });
        existing.AssignRegistrationIncarnation(1);
        _catalog.Setup(catalog => catalog.FindAsync(fake.Manifest.Id!, It.IsAny<CancellationToken>())).ReturnsAsync(fake.Manifest);
        _plugins.Setup(repository => repository.GetAsync(
                existing.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        var handler = new ReplacePluginRegistrationCommandHandler(
            _plugins.Object,
            _catalog.Object,
            _events.Object,
            FencedLock().Object);

        var act = () => handler.HandleAsync(
            new ReplacePluginRegistrationCommand(fake.Manifest.Id!, 1, 1));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_GROUP_IMMUTABLE");
    }

    [Fact]
    public async Task Unregister_IsRefusedWhileAReferenceExists()
    {
        var fake = new FakePlugin();
        var existing = DomainPlugin.Register(
            DomainPluginId.From(fake.Manifest.Id!),
            PluginRegistrationMapper.FromManifest(fake.Manifest));
        existing.AssignRegistrationIncarnation(1);
        _plugins.Setup(repository => repository.GetAsync(
                existing.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _references.Setup(inspector => inspector.InspectAsync(
                existing.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(
            [
                new PluginReferenceInfo(
                    "RouteBinding",
                    "route-1",
                    "production"),
            ]);
        var handler = new UnregisterPluginCommandHandler(
            _plugins.Object,
            _references.Object,
            _events.Object,
            FencedLock().Object);

        var act = () => handler.HandleAsync(
            new UnregisterPluginCommand(existing.Id.Value, 1, 1));

        (await act.Should().ThrowAsync<PluginReferencedException>())
            .Which.References.Should().ContainSingle();
        _plugins.Verify(repository => repository.TryDeleteAsync(
            It.IsAny<DomainPluginId>(),
            It.IsAny<long>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Unregister_DeletesOnlyAfterTheReferenceScan()
    {
        var fake = new FakePlugin();
        var existing = DomainPlugin.Register(
            DomainPluginId.From(fake.Manifest.Id!),
            PluginRegistrationMapper.FromManifest(fake.Manifest));
        existing.AssignRegistrationIncarnation(1);
        _plugins.Setup(repository => repository.GetAsync(
                existing.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        _references.Setup(inspector => inspector.InspectAsync(
                existing.Id,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);
        _plugins.Setup(repository => repository.TryDeleteFencedAsync(
                existing.Id,
                1,
                1,
                "epoch:1:owner",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        var handler = new UnregisterPluginCommandHandler(
            _plugins.Object,
            _references.Object,
            _events.Object,
            FencedLock().Object);

        await handler.HandleAsync(new UnregisterPluginCommand(existing.Id.Value, 1, 1));

        _plugins.Verify(repository => repository.TryDeleteFencedAsync(
            existing.Id,
            1,
            1,
            "epoch:1:owner",
            It.IsAny<CancellationToken>()), Times.Once);
    }

    private static Mock<IFencedDistributedLock> FencedLock()
    {
        var fenced = new Mock<IFencedDistributedLock>();
        fenced.Setup(lockService => lockService.AcquireFencedAsync(
                It.IsAny<string>(),
                It.IsAny<TimeSpan>(),
                It.IsAny<TimeSpan?>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, "epoch:1:owner", null));
        fenced.Setup(lockService => lockService.ReleaseAsync(
                It.IsAny<string>(),
                "epoch:1:owner",
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        return fenced;
    }
}
