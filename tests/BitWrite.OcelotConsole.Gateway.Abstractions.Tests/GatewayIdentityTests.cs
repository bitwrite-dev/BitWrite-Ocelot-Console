namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class GatewayIdentityTests
{
    [Fact]
    public void Constructor_StoresIdentity()
    {
        var identity = new GatewayIdentity("gateway-a", "Production", "1.2.3", "18.0.0");

        identity.GatewayId.Should().Be("gateway-a");
        identity.Environment.Should().Be("Production");
        identity.GatewayVersion.Should().Be("1.2.3");
        identity.OcelotVersion.Should().Be("18.0.0");
    }

    [Fact]
    public void Constructor_AllowsOptionalVersionsToBeOmitted()
    {
        var identity = new GatewayIdentity("gateway-a", "Production");

        identity.GatewayVersion.Should().BeNull();
        identity.OcelotVersion.Should().BeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_RejectsMissingGatewayId(string? gatewayId)
    {
        Action act = () => new GatewayIdentity(gatewayId!, "Production");

        act.Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_RejectsMissingEnvironment(string? environment)
    {
        Action act = () => new GatewayIdentity("gateway-a", environment!);

        act.Should().Throw<ArgumentException>();
    }
}
