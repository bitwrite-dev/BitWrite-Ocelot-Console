using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Gateway;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Domain.ValueObjects.Status;
using FluentAssertions;
using Moq;
using Xunit;
using AppIRuntimeInstanceRepository = BitWrite.OcelotConsole.Application.Interfaces.IRuntimeInstanceRepository;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;
using DomainRuntimeInstance = BitWrite.OcelotConsole.Domain.Aggregates.RuntimeInstance.RuntimeInstance;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Gateway;

public class RegisterGatewayCommandHandlerTests
{
    private readonly Mock<IGatewayRepository> _mockRepository;
    private readonly Mock<AppIRuntimeInstanceRepository> _mockRuntimeInstanceRepository;
    private readonly Mock<IDomainEventDispatcher> _mockEventDispatcher;
    private readonly RegisterGatewayCommandHandler _handler;

    public RegisterGatewayCommandHandlerTests()
    {
        _mockRepository = new Mock<IGatewayRepository>();
        _mockRuntimeInstanceRepository = new Mock<AppIRuntimeInstanceRepository>();
        _mockEventDispatcher = new Mock<IDomainEventDispatcher>();
        _handler = new RegisterGatewayCommandHandler(
            _mockRepository.Object,
            _mockRuntimeInstanceRepository.Object,
            _mockEventDispatcher.Object,
            new FixedEnvironmentContext(EnvironmentName.From("development")));
    }

    [Fact]
    public async Task HandleAsync_ShouldCreateAndPersistGateway()
    {
        // Arrange
        var command = new RegisterGatewayCommand("Test Gateway", "A test gateway", "test-user");

        _mockRepository.Setup(r => r.AddAsync(It.IsAny<DomainGateway>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _mockRuntimeInstanceRepository.Setup(r => r.AddAsync(It.IsAny<DomainRuntimeInstance>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        _mockEventDispatcher.Setup(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is DomainEvent), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _handler.HandleAsync(command);

        // Assert
        result.Should().NotBeNull();
        result.Name.Should().Be("Test Gateway");
        result.Description.Should().Be("A test gateway");
        result.Status.Should().Be(RuntimeStatus.Disconnected);

        _mockRepository.Verify(r => r.AddAsync(It.IsAny<DomainGateway>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockRuntimeInstanceRepository.Verify(r => r.AddAsync(It.IsAny<DomainRuntimeInstance>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockEventDispatcher.Verify(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is GatewayRegistered), It.IsAny<CancellationToken>()), Times.Once);
        _mockEventDispatcher.Verify(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is AuditRecorded), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_ExistingGateway_InitializesItsSession()
    {
        var existing = DomainGateway.Register("Test Gateway", null, EnvironmentName.From("development"));
        _mockRepository.Setup(repository => repository.GetByNameAsync(
                "Test Gateway",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        var sessions = new Mock<IGatewaySessionRepository>();
        sessions.Setup(repository => repository.InitializeRegistrationAsync(
                existing.Id,
                EnvironmentName.From("development"),
                It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        var handler = new RegisterGatewayCommandHandler(
            _mockRepository.Object,
            _mockRuntimeInstanceRepository.Object,
            _mockEventDispatcher.Object,
            new FixedEnvironmentContext(EnvironmentName.From("development")),
            sessions.Object);

        await handler.HandleAsync(new RegisterGatewayCommand(
            "Test Gateway", null, "test-user"));

        sessions.Verify(repository => repository.InitializeRegistrationAsync(
            existing.Id,
            EnvironmentName.From("development"),
            It.IsAny<CancellationToken>()), Times.Once);
        _mockRepository.Verify(repository => repository.AddAsync(
            It.IsAny<DomainGateway>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_DecommissionedGatewayCannotRegisterAgain()
    {
        var existing = DomainGateway.Register("Test Gateway", null, EnvironmentName.From("development"));
        existing.Decommission();
        _mockRepository.Setup(repository => repository.GetByNameAsync(
                "Test Gateway",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(existing);
        var handler = new RegisterGatewayCommandHandler(
            _mockRepository.Object,
            _mockRuntimeInstanceRepository.Object,
            _mockEventDispatcher.Object,
            new FixedEnvironmentContext(EnvironmentName.From("development")));

        var act = () => handler.HandleAsync(new RegisterGatewayCommand(
            "Test Gateway", null, "test-user"));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("GATEWAY_DECOMMISSIONED");
    }

    [Fact]
    public async Task HandleAsync_ShouldThrowOnEmptyName()
    {
        // Arrange
        var command = new RegisterGatewayCommand("", "A test gateway", "test-user");

        // Act & Assert
        await _handler.Invoking(h => h.HandleAsync(command))
            .Should().ThrowAsync<DomainException>()
            .WithMessage("*empty*");
    }
}

public class GetGatewayQueryHandlerTests
{
    private readonly Mock<IGatewayRepository> _mockRepository;
    private readonly GetGatewayQueryHandler _handler;

    public GetGatewayQueryHandlerTests()
    {
        _mockRepository = new Mock<IGatewayRepository>();
        _handler = new GetGatewayQueryHandler(_mockRepository.Object);
    }

    [Fact]
    public async Task HandleAsync_ShouldReturnGateway_WhenExists()
    {
        // Arrange
        var gateway = DomainGateway.Register("Test Gateway", "Description", EnvironmentName.From("development"));
        var query = new GetGatewayQuery(gateway.Id);

        _mockRepository.Setup(r => r.GetAsync(query.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(gateway);

        // Act
        var result = await _handler.HandleAsync(query);

        // Assert
        result.Should().NotBeNull();
        result!.Id.Value.Should().Be(gateway.Id.Value);
        result.Name.Should().Be("Test Gateway");
    }

    [Fact]
    public async Task HandleAsync_ReportsStaleGatewayAsDisconnected()
    {
        var gateway = DomainGateway.Reconstitute(
            GatewayId.New(),
            "Stale Gateway",
            null,
            RuntimeStatus.Active,
            EnvironmentName.From("development"),
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(-5));

        _mockRepository.Setup(r => r.GetAsync(gateway.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(gateway);

        var result = await _handler.HandleAsync(new GetGatewayQuery(gateway.Id));

        result!.Status.Should().Be(RuntimeStatus.Disconnected);
    }

    [Fact]
    public async Task HandleAsync_ShouldReturnNull_WhenNotExists()
    {
        // Arrange
        var query = new GetGatewayQuery(GatewayId.New());

        _mockRepository.Setup(r => r.GetAsync(query.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainGateway?)null);

        // Act
        var result = await _handler.HandleAsync(query);

        // Assert
        result.Should().BeNull();
    }
}

public class ListGatewaysQueryHandlerTests
{
    private readonly Mock<IGatewayRepository> _mockRepository;
    private readonly Mock<IRuntimeInstanceRepository> _mockRuntimeInstances;
    private readonly ListGatewaysQueryHandler _handler;

    public ListGatewaysQueryHandlerTests()
    {
        _mockRepository = new Mock<IGatewayRepository>();
        _mockRuntimeInstances = new Mock<AppIRuntimeInstanceRepository>();
        // No runtime has reported, so no heartbeat is available to join in.
        _mockRuntimeInstances
            .Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainRuntimeInstance>());
        _handler = new ListGatewaysQueryHandler(_mockRepository.Object, _mockRuntimeInstances.Object);
    }

    [Fact]
    public async Task HandleAsync_ShouldReturnPagedResults()
    {
        // Arrange
        var gateways = new List<DomainGateway>
        {
            DomainGateway.Register("Gateway 1", null, EnvironmentName.From("development")),
            DomainGateway.Register("Gateway 2", null, EnvironmentName.From("development")),
            DomainGateway.Register("Gateway 3", null, EnvironmentName.From("development"))
        };

        var query = new ListGatewaysQuery(Page: 1, PageSize: 2);

        _mockRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(gateways);

        // Act
        var result = await _handler.HandleAsync(query);

        // Assert
        result.Should().NotBeNull();
        result.Gateways.Should().HaveCount(2);
        result.TotalCount.Should().Be(3);
        result.Page.Should().Be(1);
        result.PageSize.Should().Be(2);
    }

    [Fact]
    public async Task HandleAsync_ShouldReturnEmpty_WhenNoGateways()
    {
        // Arrange
        var query = new ListGatewaysQuery();

        _mockRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<DomainGateway>());

        // Act
        var result = await _handler.HandleAsync(query);

        // Assert
        result.Should().NotBeNull();
        result.Gateways.Should().BeEmpty();
        result.TotalCount.Should().Be(0);
    }

    [Fact]
    public async Task HandleAsync_ReportsOnlyStaleGatewaysAsDisconnected()
    {
        var stale = DomainGateway.Reconstitute(
            GatewayId.New(),
            "Stale Gateway",
            null,
            RuntimeStatus.Active,
            EnvironmentName.From("development"),
            DateTimeOffset.UtcNow.AddDays(-1),
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(-5));
        var fresh = DomainGateway.Register("Fresh Gateway", null, EnvironmentName.From("development"));
        fresh.SetStatus(RuntimeStatus.Active);

        _mockRepository.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([stale, fresh]);

        var result = await _handler.HandleAsync(new ListGatewaysQuery(Page: 1, PageSize: 10));

        result.Gateways.Single(g => g.Id.Value == stale.Id.Value).Status
            .Should().Be(RuntimeStatus.Disconnected);
        result.Gateways.Single(g => g.Id.Value == fresh.Id.Value).Status
            .Should().Be(RuntimeStatus.Active);
    }
}

public class UpdateGatewayCommandHandlerTests
{
    private readonly Mock<IGatewayRepository> _mockRepository;
    private readonly Mock<IDomainEventDispatcher> _mockEventDispatcher;
    private readonly UpdateGatewayCommandHandler _handler;

    public UpdateGatewayCommandHandlerTests()
    {
        _mockRepository = new Mock<IGatewayRepository>();
        _mockEventDispatcher = new Mock<IDomainEventDispatcher>();
        _handler = new UpdateGatewayCommandHandler(_mockRepository.Object, _mockEventDispatcher.Object);
    }

    [Fact]
    public async Task HandleAsync_ShouldUpdateGateway()
    {
        // Arrange
        var gateway = DomainGateway.Register("Original Name", "Original Description", EnvironmentName.From("development"));
        var command = new UpdateGatewayCommand(gateway.Id, "Updated Name", "Updated Description", "test-user");

        _mockRepository.Setup(r => r.GetAsync(command.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(gateway);
        _mockRepository.Setup(r => r.UpdateAsync(It.IsAny<DomainGateway>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mockEventDispatcher.Setup(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is GatewayUpdated), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mockEventDispatcher.Setup(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is AuditRecorded), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _handler.HandleAsync(command);

        // Assert
        result.Should().NotBeNull();
        result.Name.Should().Be("Updated Name");
        result.Description.Should().Be("Updated Description");

        _mockRepository.Verify(r => r.UpdateAsync(It.IsAny<DomainGateway>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockEventDispatcher.Verify(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is GatewayUpdated), It.IsAny<CancellationToken>()), Times.Once);
        _mockEventDispatcher.Verify(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is AuditRecorded), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_ShouldThrow_WhenGatewayNotFound()
    {
        // Arrange
        var command = new UpdateGatewayCommand(GatewayId.New(), "Updated Name", null, "test-user");

        _mockRepository.Setup(r => r.GetAsync(command.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainGateway?)null);

        // Act & Assert
        await _handler.Invoking(h => h.HandleAsync(command))
            .Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*not found*");
    }
}

public class UpdateGatewayStatusCommandHandlerTests
{
    private readonly Mock<IGatewayRepository> _mockRepository;
    private readonly Mock<IDomainEventDispatcher> _mockEventDispatcher;
    private readonly UpdateGatewayStatusCommandHandler _handler;

    public UpdateGatewayStatusCommandHandlerTests()
    {
        _mockRepository = new Mock<IGatewayRepository>();
        _mockEventDispatcher = new Mock<IDomainEventDispatcher>();
        _handler = new UpdateGatewayStatusCommandHandler(
            _mockRepository.Object,
            _mockEventDispatcher.Object,
            new FixedEnvironmentContext(EnvironmentName.From("development")));
    }

    [Fact]
    public async Task HandleAsync_ShouldUpdateStatus()
    {
        // Arrange
        var gateway = DomainGateway.Register("Test Gateway", null, EnvironmentName.From("development"));
        var command = new UpdateGatewayStatusCommand(gateway.Id, RuntimeStatus.Active, "test-user");

        _mockRepository.Setup(r => r.GetAsync(command.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(gateway);
        _mockRepository.Setup(r => r.UpdateAsync(It.IsAny<DomainGateway>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mockEventDispatcher.Setup(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is GatewayStatusChanged), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _mockEventDispatcher.Setup(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is AuditRecorded), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        // Act
        var result = await _handler.HandleAsync(command);

        // Assert
        result.Should().NotBeNull();
        result!.Status.Should().Be(RuntimeStatus.Active);

        _mockRepository.Verify(r => r.UpdateAsync(It.IsAny<DomainGateway>(), It.IsAny<CancellationToken>()), Times.Once);
        _mockEventDispatcher.Verify(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is GatewayStatusChanged), It.IsAny<CancellationToken>()), Times.Once);
        _mockEventDispatcher.Verify(d => d.DispatchAsync(It.Is<DomainEvent>(e => e is AuditRecorded), It.IsAny<CancellationToken>()), Times.Once);
    }
}
