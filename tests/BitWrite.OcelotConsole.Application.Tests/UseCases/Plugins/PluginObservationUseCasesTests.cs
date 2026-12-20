using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using FluentAssertions;
using Moq;
using Xunit;
using DomainGateway = BitWrite.OcelotConsole.Domain.Aggregates.Gateway.Gateway;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginObservationUseCasesTests
{
    [Fact]
    public async Task EveryRegisteredGatewayIsRepresentedAndStaleValuesAreRetained()
    {
        var pluginId = DomainPluginId.From("plugin-a");
        var plugins = new Mock<IPluginRepository>();
        plugins.Setup(repository => repository.GetAsync(pluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(DomainPlugin.Register(
                pluginId,
                new Domain.Aggregates.Plugin.PluginRegistrationMetadata(
                    "1.0", "Plugin A", "1.0.0", null, "BitWrite", null, null, null,
                    "plugin-a.package", "sha256:a",
                    Domain.Aggregates.Plugin.PluginRegistrationGroup.ServiceRoute,
                    new Domain.Aggregates.Plugin.PluginCompatibilityMetadata(
                        "1.0.0", ["net10.0"], ["20.0.0"]),
                    [], [], [], null)));
        var reported = DomainGateway.Register(
            "reported", null, EnvironmentName.From("development"));
        var silent = DomainGateway.Register(
            "silent", null, EnvironmentName.From("development"));
        var gateways = new Mock<IGatewayRepository>();
        gateways.Setup(repository => repository.GetAllAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([reported, silent]);
        var inventory = new Mock<IGatewayInventoryReadService>();
        inventory.Setup(service => service.GetAsync(reported.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Reported(pluginId, reported.Id));
        inventory.Setup(service => service.GetAsync(silent.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync((GatewayInventoryReadModel?)null);
        var handler = new GetPluginObservationsQueryHandler(
            plugins.Object,
            gateways.Object,
            inventory.Object);

        var result = await handler.HandleAsync(new GetPluginObservationsQuery(pluginId.Value));

        result.Observations.Should().HaveCount(2);
        result.Observations.Single(row => row.GatewayId == reported.Id.Value.ToString())
            .Should()
            .Match<PluginObservationResponse>(row =>
                row.ObservationState == "Reported" &&
                row.Freshness == "Stale" &&
                row.Health == "Healthy" &&
                row.Active == "Active" &&
                row.ActiveRouteKeys.SequenceEqual(new[] { "orders" }));
        result.Observations.Single(row => row.GatewayId == silent.Id.Value.ToString())
            .Should()
            .Match<PluginObservationResponse>(row =>
                row.ObservationState == "NotReported" &&
                row.Freshness == "NeverReported" &&
                row.PackagePresence == "Unknown" &&
                row.Active == "Unknown");
    }

    private static GatewayInventoryReadModel Reported(
        DomainPluginId pluginId,
        Domain.ValueObjects.Identity.GatewayId gatewayId) =>
        new(
            gatewayId,
            "session",
            "SessionAware",
            "Complete",
            3,
            "1:session:3",
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(-5),
            DateTimeOffset.UtcNow.AddMinutes(-5),
            IsStale: true,
            "development",
            "publication-a",
            "snapshot-a",
            "1",
            [
                new GatewayPluginObservation(
                    pluginId,
                    "Unknown",
                    "Registered",
                    "Initialized",
                    "NotEvaluated",
                    "Healthy",
                    "Active",
                    ["orders"],
                    ["diagnostic.one"]),
            ],
            null,
            null,
            null,
            []);
}
