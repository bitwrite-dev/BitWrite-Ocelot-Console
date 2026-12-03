using BitWrite.OcelotConsole.Plugin.Abstractions;

namespace BitWrite.OcelotConsole.Plugin.Configuration.Tests;

public sealed class ConfigurationTargetTests
{
    [Fact]
    public void Global_HasGlobalScopeAndNoIdentity()
    {
        ConfigurationTarget.Global.Scope.Should().Be(ConfigurationScope.Global);
        ConfigurationTarget.Global.TargetId.Should().BeNull();
    }

    [Fact]
    public void ForGateway_CreatesGatewayTarget()
    {
        var target = ConfigurationTarget.ForGateway("gateway-a");

        target.Scope.Should().Be(ConfigurationScope.Gateway);
        target.TargetId.Should().Be("gateway-a");
    }

    [Fact]
    public void ForService_CreatesServiceTarget()
    {
        var target = ConfigurationTarget.ForService("orders");

        target.Scope.Should().Be(ConfigurationScope.Service);
        target.TargetId.Should().Be("orders");
    }

    [Fact]
    public void ForRoute_CreatesRouteTarget()
    {
        var target = ConfigurationTarget.ForRoute("orders-route");

        target.Scope.Should().Be(ConfigurationScope.Route);
        target.TargetId.Should().Be("orders-route");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Factories_RejectMissingIdentity(string? targetId)
    {
        Action gateway = () => ConfigurationTarget.ForGateway(targetId!);
        Action service = () => ConfigurationTarget.ForService(targetId!);
        Action route = () => ConfigurationTarget.ForRoute(targetId!);

        gateway.Should().Throw<ArgumentException>();
        service.Should().Throw<ArgumentException>();
        route.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Context_ExposesTargetScope()
    {
        var context = TestData.CreateContext(ConfigurationTarget.ForGateway("gateway-a"));

        context.Scope.Should().Be(ConfigurationScope.Gateway);
        context.Target.TargetId.Should().Be("gateway-a");
    }
}
