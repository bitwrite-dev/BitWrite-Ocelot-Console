using System.Text.Json;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using FluentAssertions;
using Moq;
using Xunit;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public class PluginCatalogUseCasesTests
{
    [Fact]
    public void CatalogContractDoesNotExposeAssemblyPaths()
    {
        var json = JsonSerializer.Serialize(
            new PluginCatalogEntryResponse(
                "plugin-a",
                null,
                "Available",
                false,
                []),
            new JsonSerializerOptions(JsonSerializerDefaults.Web));

        json.Should().Contain("pluginId");
        json.Should().NotContain("assemblyPath");
        json.Should().NotContain("plugin.dll");
    }

    [Fact]
    public async Task CatalogDiscoveryDoesNotMutateRegistrationState()
    {
        var fake = new FakePlugin();
        fake.Manifest.Id = "Com.Example_Plugin";
        var catalog = new Mock<IConfigurationPluginCatalog>();
        catalog.SetupGet(value => value.Discovery)
            .Returns(new PluginDiscoveryResult(
            [
                new PluginDiscoveryEntry(
                    fake.Manifest,
                    "plugin.dll",
                    PluginDiscoveryState.Available,
                    []),
            ],
            []));
        var registrations = new Mock<IPluginRepository>();
        registrations.Setup(repository => repository.GetAsync(
                It.IsAny<BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((DomainPlugin?)null);
        var manifests = new Mock<IPluginManifestCatalog>();
        manifests.Setup(source => source.ListAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([fake.Manifest]);
        var handler = new GetPluginCatalogQueryHandler(catalog.Object, manifests.Object, registrations.Object);

        var result = await handler.HandleAsync(new PluginCatalogQuery());

        result.Plugins.Should().ContainSingle();
        result.Plugins[0].PluginId.Should().Be("Com.Example_Plugin");
        result.Plugins[0].Registered.Should().BeFalse();
        registrations.Verify(repository => repository.AddAsync(
            It.IsAny<DomainPlugin>(),
            It.IsAny<CancellationToken>()), Times.Never);
        registrations.Verify(repository => repository.UpdateAsync(
            It.IsAny<DomainPlugin>(),
            It.IsAny<CancellationToken>()), Times.Never);
        registrations.Verify(repository => repository.DeleteAsync(
            It.IsAny<BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }
}
