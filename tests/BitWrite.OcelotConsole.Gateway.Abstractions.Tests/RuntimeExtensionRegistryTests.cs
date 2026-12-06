namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeExtensionRegistryTests
{
    [Fact]
    public void AddMiddleware_StoresRegistration()
    {
        var registry = new RuntimeExtensionRegistry();

        registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication,
            typeof(TestMiddleware)));

        registry.Middleware.Should().ContainSingle(
            registration => registration.MiddlewareType == typeof(TestMiddleware));
    }

    [Fact]
    public void AddDelegatingHandler_StoresRegistration()
    {
        var registry = new RuntimeExtensionRegistry();

        registry.AddDelegatingHandler(RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(TestDelegatingHandler)));

        registry.DelegatingHandlers.Should().ContainSingle(
            registration => registration.HandlerType == typeof(TestDelegatingHandler));
    }

    [Fact]
    public void AddAuthenticationScheme_StoresRegistration()
    {
        var registry = new RuntimeExtensionRegistry();

        registry.AddAuthenticationScheme(new RuntimeAuthenticationSchemeRegistration(
            "test-scheme",
            typeof(object)));

        registry.AuthenticationSchemes.Should().ContainSingle(
            registration => registration.Scheme == "test-scheme");
    }

    [Fact]
    public void Add_Null_Throws()
    {
        var registry = new RuntimeExtensionRegistry();

        registry.Invoking(registry => registry.AddMiddleware(null!))
            .Should().Throw<ArgumentNullException>();
        registry.Invoking(registry => registry.AddDelegatingHandler(null!))
            .Should().Throw<ArgumentNullException>();
        registry.Invoking(registry => registry.AddAuthenticationScheme(null!))
            .Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Views_ReturnSnapshotsThatCannotMutateRegistry()
    {
        var registry = new RuntimeExtensionRegistry();
        registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication,
            typeof(TestMiddleware)));

        var snapshot = (RuntimeMiddlewareRegistration[])registry.Middleware;
        Array.Clear(snapshot);

        registry.Middleware.Should().ContainSingle();
    }

    private sealed class TestMiddleware
    {
    }
}
