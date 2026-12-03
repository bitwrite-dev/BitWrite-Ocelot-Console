namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeRegistrationTests
{
    [Fact]
    public void Middleware_StoresRegistration()
    {
        var registration = new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication,
            typeof(SampleMiddleware),
            order: 10);

        registration.Stage.Should().Be(GatewayPipelineStage.PreAuthentication);
        registration.MiddlewareType.Should().Be(typeof(SampleMiddleware));
        registration.Order.Should().Be(10);
    }

    [Theory]
    [InlineData(GatewayPipelineStage.Unspecified)]
    [InlineData((GatewayPipelineStage)999)]
    public void Middleware_RejectsUnsupportedStage(GatewayPipelineStage stage)
    {
        Action act = () => new RuntimeMiddlewareRegistration(stage, typeof(SampleMiddleware));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Middleware_RejectsNullType()
    {
        Action act = () => new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication,
            null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Middleware_RejectsNonClassType()
    {
        Action act = () => new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication,
            typeof(IRuntimeCapability));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void DelegatingHandler_StoresGlobalRegistration()
    {
        var registration = RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(TestDelegatingHandler),
            order: 5);

        registration.HandlerType.Should().Be(typeof(TestDelegatingHandler));
        registration.Target.Should().Be(RuntimeExtensionTarget.Global);
        registration.RouteId.Should().BeNull();
        registration.Order.Should().Be(5);
    }

    [Fact]
    public void DelegatingHandler_StoresRouteRegistration()
    {
        var registration = RuntimeDelegatingHandlerRegistration.ForRoute(
            typeof(TestDelegatingHandler),
            "orders",
            order: 5);

        registration.Target.Should().Be(RuntimeExtensionTarget.Route);
        registration.RouteId.Should().Be("orders");
        registration.Order.Should().Be(5);
    }

    [Fact]
    public void DelegatingHandler_RejectsNonHandlerType()
    {
        Action act = () => RuntimeDelegatingHandlerRegistration.ForGlobal(typeof(SampleMiddleware));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void DelegatingHandler_RejectsMissingRouteIdentity()
    {
        Action act = () => new RuntimeDelegatingHandlerRegistration(
            typeof(TestDelegatingHandler),
            RuntimeExtensionTarget.Route);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void DelegatingHandler_RejectsRouteIdentityForGlobalHandler()
    {
        Action act = () => new RuntimeDelegatingHandlerRegistration(
            typeof(TestDelegatingHandler),
            RuntimeExtensionTarget.Global,
            "orders");

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void DelegatingHandler_RejectsUndefinedTarget()
    {
        Action act = () => new RuntimeDelegatingHandlerRegistration(
            typeof(TestDelegatingHandler),
            (RuntimeExtensionTarget)999);

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AuthenticationScheme_StoresRegistration()
    {
        var registration = new RuntimeAuthenticationSchemeRegistration(
            "sample",
            typeof(SampleAuthenticationHandler),
            typeof(SampleAuthenticationOptions),
            order: 2);

        registration.Scheme.Should().Be("sample");
        registration.HandlerType.Should().Be(typeof(SampleAuthenticationHandler));
        registration.OptionsType.Should().Be(typeof(SampleAuthenticationOptions));
        registration.Order.Should().Be(2);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public void AuthenticationScheme_RejectsMissingScheme(string? scheme)
    {
        Action act = () => new RuntimeAuthenticationSchemeRegistration(
            scheme!,
            typeof(SampleAuthenticationHandler));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AuthenticationScheme_RejectsNullHandlerType()
    {
        Action act = () => new RuntimeAuthenticationSchemeRegistration("sample", null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void AuthenticationScheme_RejectsNonClassTypes()
    {
        Action handler = () => new RuntimeAuthenticationSchemeRegistration(
            "sample",
            typeof(IRuntimeCapability));
        Action options = () => new RuntimeAuthenticationSchemeRegistration(
            "sample",
            typeof(SampleAuthenticationHandler),
            typeof(IRuntimeCapability));

        handler.Should().Throw<ArgumentException>();
        options.Should().Throw<ArgumentException>();
    }

    private sealed class SampleMiddleware
    {
    }

    private sealed class SampleAuthenticationHandler
    {
    }

    private sealed class SampleAuthenticationOptions
    {
    }
}
