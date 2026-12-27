using System.Security.Claims;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Consumers;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Xunit;

namespace BitWrite.OcelotConsole.Plugin.Consumers.Tests;

public sealed class ConsumerResolutionMiddlewareTests
{
    [Fact]
    public async Task HeaderSource_ResolvesTrimmedConsumerId()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Consumer-Id"] = "  customer-42  ";
        var nextCalled = false;
        var middleware = CreateMiddleware("""{"source":"Header","headerName":"X-Consumer-Id"}""", _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        await middleware.InvokeAsync(context);
        nextCalled.Should().BeTrue();
        context.GetConsumerContext()!.ConsumerId.Should().Be("customer-42");
        context.GetConsumerContext()!.Source.Should().Be(ConsumerIdentitySource.Header);
    }

    [Fact]
    public async Task ClaimSource_ResolvesExactAuthenticatedClaim()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "customer-claim-7")], "test")),
        };
        var middleware = CreateMiddleware("""{"source":"Claim","claimType":"sub"}""", _ => Task.CompletedTask);
        await middleware.InvokeAsync(context);
        context.GetConsumerContext()!.ConsumerId.Should().Be("customer-claim-7");
        context.GetConsumerContext()!.Source.Should().Be(ConsumerIdentitySource.Claim);
    }

    [Fact]
    public async Task ClaimOnUnauthenticatedIdentity_IsRejected()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "untrusted-customer")])),
        };
        var nextCalled = false;
        var middleware = CreateMiddleware("""{"source":"Claim","claimType":"sub"}""", _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        await middleware.InvokeAsync(context);
        nextCalled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        context.GetConsumerContext().Should().BeNull();
    }

    [Fact]
    public async Task MissingHeader_FailsClosedWithoutCallingNext()
    {
        var context = new DefaultHttpContext();
        var nextCalled = false;
        var middleware = CreateMiddleware("""{"source":"Header","headerName":"X-Consumer-Id"}""", _ =>
        {
            nextCalled = true;
            return Task.CompletedTask;
        });
        await middleware.InvokeAsync(context);
        nextCalled.Should().BeFalse();
        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        context.GetConsumerContext().Should().BeNull();
    }

    [Fact]
    public async Task MultipleHeaderValues_AreRejectedAsAmbiguous()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Consumer-Id"] = new StringValues(["customer-a", "customer-b"]);
        var middleware = CreateMiddleware("""{"source":"Header","headerName":"X-Consumer-Id"}""", _ => Task.CompletedTask);
        await middleware.InvokeAsync(context);
        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        context.GetConsumerContext().Should().BeNull();
    }

    [Fact]
    public async Task MultipleMatchingClaims_AreRejectedAsAmbiguous()
    {
        var context = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim("sub", "customer-a"), new Claim("sub", "customer-b")], "test")),
        };
        var middleware = CreateMiddleware("""{"source":"Claim","claimType":"sub"}""", _ => Task.CompletedTask);
        await middleware.InvokeAsync(context);
        context.Response.StatusCode.Should().Be(StatusCodes.Status401Unauthorized);
        context.GetConsumerContext().Should().BeNull();
    }

    [Fact]
    public async Task ConcurrentRequestContexts_DoNotShareConsumerIdentity()
    {
        const int requestCount = 32;
        var middleware = CreateMiddleware("""{"source":"Header","headerName":"X-Consumer-Id"}""", _ => Task.CompletedTask);
        var contexts = Enumerable.Range(0, requestCount).Select(index =>
        {
            var context = new DefaultHttpContext();
            context.Request.Headers["X-Consumer-Id"] = $"customer-{index}";
            return context;
        }).ToArray();
        await Task.WhenAll(contexts.Select(middleware.InvokeAsync));
        for (var index = 0; index < requestCount; index++)
            contexts[index].GetConsumerContext()!.ConsumerId.Should().Be($"customer-{index}");
    }

    [Fact]
    public async Task ConsumerContext_UsesFrameworkNeutralValueForIndependentPlugins()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers["X-Consumer-Id"] = "customer-independent";
        var middleware = CreateMiddleware("""{"source":"Header","headerName":"X-Consumer-Id"}""", _ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        context.Items.TryGetValue(ConsumerContextExtensions.ContextItemKey, out var value).Should().BeTrue();
        value.Should().BeAssignableTo<IReadOnlyDictionary<string, string>>();
        var data = (IReadOnlyDictionary<string, string>)value!;
        data["consumerId"].Should().Be("customer-independent");
        data["source"].Should().Be("Header");
    }

    [Theory]
    [InlineData("""{"source":"Cookie","name":"consumer"}""")]
    [InlineData("""{"source":"Header"}""")]
    [InlineData("""{"source":"Claim"}""")]
    [InlineData("""{"source":"Claim","claimType":" "}""")]
    [InlineData("""{"source":"Header","headerName":"X-Consumer-Id","claimType":"sub"}""")]
    [InlineData("""{"source":"Header","headerName":"X-Consumer-Id","unknown":"value"}""")]
    public void InvalidConfiguration_IsRejectedAtMiddlewareConstruction(string json)
    {
        var act = () => CreateMiddleware(json, _ => Task.CompletedTask);
        act.Should().Throw<InvalidOperationException>();
    }

    private static ConsumerResolutionMiddleware CreateMiddleware(string configurationJson, RequestDelegate next) =>
        new(next, new RuntimePluginExecutionContext(
            PluginId.Create(ConsumersPlugin.StablePluginId),
            RuntimeConfiguration.FromJson(configurationJson)));
}
