using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using FluentAssertions;
using Moq;
using Xunit;
using DomainPlugin = BitWrite.OcelotConsole.Domain.Aggregates.Plugin.Plugin;
using DomainPluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Plugins;

public sealed class PluginDefaultConfigurationUseCasesTests
{
    private const string PluginId = "plugin-default-test";
    private const long Incarnation = 12;
    private const string LockToken = "epoch:1:owner";
    private const string SchemaJson = """{"type":"object","properties":{"statusCode":{"type":"integer","minimum":200,"maximum":599}},"required":["statusCode"],"additionalProperties":false}""";
    private readonly Mock<IPluginRepository> _plugins = new();
    private readonly Mock<IPluginDefaultConfigurationRepository> _defaults = new();
    private readonly Mock<IPluginConfigurationSchemaProvider> _schemas = new();
    private readonly Mock<IFencedDistributedLock> _locks = new();

    public PluginDefaultConfigurationUseCasesTests()
    {
        _locks.Setup(item => item.AcquireFencedAsync(
                $"plugin-reference:{PluginId}", It.IsAny<TimeSpan>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FencedLockResult(true, LockToken, null));
        _locks.Setup(item => item.ReleaseAsync(
                $"plugin-reference:{PluginId}", LockToken, It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        _schemas.Setup(item => item.GetSchemaAsync(
                PluginId, "BitWrite.Plugin.Test", "1.0.0", It.IsAny<string>(),
                ConfigurationScope.Service, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ConfigurationSchema
            {
                Scope = ConfigurationScope.Service,
                SchemaVersion = "1.0",
                JsonSchema = SchemaJson,
                DefaultConfiguration = """{"statusCode":200}""",
                ConfigurationRequirement = ConfigurationRequirement.Optional,
            });
    }

    [Fact]
    public async Task Get_ReturnsPackageDefaultWhenNoUserDefaultHasBeenSaved()
    {
        ArrangeRegisteredPlugin();
        _defaults.Setup(item => item.GetAsync(PluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((PluginDefaultConfigurationRecord?)null);

        var result = await UseCases().GetAsync(new GetPluginDefaultConfigurationQuery(PluginId));

        result.Configuration.Should().Be("""{"statusCode":200}""");
        result.RegistrationIncarnation.Should().Be(Incarnation);
        result.Revision.Should().Be(0);
    }

    [Fact]
    public async Task Get_ReturnsSavedDefaultForCurrentRegistration()
    {
        ArrangeRegisteredPlugin();
        _defaults.Setup(item => item.GetAsync(PluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PluginDefaultConfigurationRecord(1, Incarnation, 4, """{"statusCode":201}"""));

        var result = await UseCases().GetAsync(new GetPluginDefaultConfigurationQuery(PluginId));

        result.Configuration.Should().Be("""{"statusCode":201}""");
        result.Revision.Should().Be(4);
    }

    [Fact]
    public async Task Save_ValidatesSchemaAndUsesFencedRevisionWrite()
    {
        ArrangeRegisteredPlugin();
        _defaults.Setup(item => item.TrySaveAsync(
                PluginId, Incarnation, 0, LockToken, """{"statusCode":204}""", It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _defaults.Setup(item => item.GetAsync(PluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PluginDefaultConfigurationRecord(1, Incarnation, 1, """{"statusCode":204}"""));

        var result = await UseCases().SaveAsync(
            new SavePluginDefaultConfigurationCommand(PluginId, Incarnation, 0, """{"statusCode":204}"""));

        result.Revision.Should().Be(1);
        _defaults.Verify(item => item.TrySaveAsync(
            PluginId, Incarnation, 0, LockToken, """{"statusCode":204}""", It.IsAny<CancellationToken>()), Times.Once);
        _locks.Verify(item => item.ReleaseAsync(
            $"plugin-reference:{PluginId}", LockToken, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Save_RejectsInvalidConfigurationWithoutWriting()
    {
        ArrangeRegisteredPlugin();

        var act = () => UseCases().SaveAsync(
            new SavePluginDefaultConfigurationCommand(PluginId, Incarnation, 0, """{"statusCode":99}"""));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_CONFIGURATION_INVALID");
        _defaults.Verify(item => item.TrySaveAsync(
            It.IsAny<string>(), It.IsAny<long>(), It.IsAny<long>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Save_RejectsGatewayPlugin()
    {
        ArrangeRegisteredPlugin(PluginRegistrationGroup.Gateway);

        var act = () => UseCases().SaveAsync(
            new SavePluginDefaultConfigurationCommand(PluginId, Incarnation, 0, """{"statusCode":200}"""));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_DEFAULT_CONFIGURATION_GROUP_INVALID");
    }

    [Fact]
    public async Task Delete_UsesFencedRevisionDelete()
    {
        ArrangeRegisteredPlugin();
        _defaults.Setup(item => item.GetAsync(PluginId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PluginDefaultConfigurationRecord(1, Incarnation, 3, """{"statusCode":201}"""));
        _defaults.Setup(item => item.TryDeleteFencedAsync(
                PluginId, Incarnation, 3, LockToken, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        await UseCases().DeleteAsync(
            new DeletePluginDefaultConfigurationCommand(PluginId, Incarnation, 3));

        _defaults.Verify(item => item.TryDeleteFencedAsync(
            PluginId, Incarnation, 3, LockToken, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Save_RejectsStaleRegistrationIncarnation()
    {
        ArrangeRegisteredPlugin();

        var act = () => UseCases().SaveAsync(
            new SavePluginDefaultConfigurationCommand(PluginId, Incarnation + 1, 0, """{"statusCode":200}"""));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.ErrorCode.Should().Be("PLUGIN_INCARNATION_CONFLICT");
        _locks.Verify(item => item.AcquireFencedAsync(
            It.IsAny<string>(), It.IsAny<TimeSpan>(), It.IsAny<TimeSpan?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private void ArrangeRegisteredPlugin(PluginRegistrationGroup group = PluginRegistrationGroup.ServiceRoute)
    {
        var metadata = new BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginRegistrationMetadata(
            "1.0", "Plugin Test", "1.0.0", null, "BitWrite", null, null, null,
            "BitWrite.Plugin.Test", new string('a', 64), group,
            new BitWrite.OcelotConsole.Domain.Aggregates.Plugin.PluginCompatibilityMetadata(null, [], []),
            [], [], [], null);
        var plugin = DomainPlugin.Register(DomainPluginId.From(PluginId), metadata);
        plugin.AssignRegistrationIncarnation(Incarnation);
        _plugins.Setup(item => item.GetAsync(DomainPluginId.From(PluginId), It.IsAny<CancellationToken>()))
            .ReturnsAsync(plugin);
    }

    private PluginDefaultConfigurationUseCases UseCases() =>
        new(_plugins.Object, _defaults.Object, _schemas.Object, _locks.Object);
}
