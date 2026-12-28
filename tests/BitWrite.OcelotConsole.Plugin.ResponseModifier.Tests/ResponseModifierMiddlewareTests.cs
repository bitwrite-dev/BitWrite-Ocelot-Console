using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.ResponseModifier;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Xunit;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier.Tests;

public sealed class ResponseModifierMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_AppliesStatusAndHeadersBeforeResponseStarts_AndPreservesBody()
    {
        var context = new DefaultHttpContext();
        var responseFeature = new TestResponseFeature();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        await using var output = new MemoryStream();
        context.Response.Body = output;

        var middleware = CreateMiddleware(
            """{"statusCode":202,"headers":{"X-Response-Stage":"before-start"}}""",
            async httpContext =>
            {
                httpContext.Response.StatusCode = StatusCodes.Status201Created;
                httpContext.Response.Headers["X-Downstream"] = "completed";
                await responseFeature.StartAsync();
                await httpContext.Response.WriteAsync("downstream-body");
            });

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status202Accepted);
        context.Response.Headers["X-Downstream"].ToString().Should().Be("completed");
        context.Response.Headers["X-Response-Stage"].ToString().Should().Be("before-start");
        output.Position = 0;
        using var reader = new StreamReader(output);
        (await reader.ReadToEndAsync()).Should().Be("downstream-body");
    }

    [Fact]
    public async Task InvokeAsync_PreservesDownstreamStatusWhenNoOverrideIsConfigured()
    {
        var context = new DefaultHttpContext();
        var responseFeature = new TestResponseFeature();
        context.Features.Set<IHttpResponseFeature>(responseFeature);
        await using var output = new MemoryStream();
        context.Response.Body = output;
        var middleware = CreateMiddleware(
            """{"headers":{"X-BitWrite-Response-Modified":"true"}}""",
            async httpContext =>
            {
                httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                await responseFeature.StartAsync();
            });

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status404NotFound);
        context.Response.Headers["X-BitWrite-Response-Modified"].ToString().Should().Be("true");
        output.Length.Should().Be(0);
    }

    [Theory]
    [InlineData("""{"statusCode":199}""")]
    [InlineData("""{"statusCode":600}""")]
    [InlineData("""{"headers":{"Content-Length":"12"}}""")]
    [InlineData("""{"headers":{"X-Test":"bad\r\nvalue"}}""")]
    [InlineData("""{"unknown":true}""")]
    public void InvalidConfiguration_IsRejectedAtMiddlewareConstruction(string json)
    {
        var act = () => CreateMiddleware(json, _ => Task.CompletedTask);
        act.Should().Throw<InvalidOperationException>();
    }

    private static ResponseModifierMiddleware CreateMiddleware(string configurationJson, RequestDelegate next) =>
        new(next, new RuntimePluginExecutionContext(
            PluginId.Create(ResponseModifierPlugin.StablePluginId),
            RuntimeConfiguration.FromJson(configurationJson)));

    private sealed class TestResponseFeature : IHttpResponseFeature
    {
        private readonly Stack<(Func<object, Task> Callback, object State)> _onStarting = new();

        public int StatusCode { get; set; } = StatusCodes.Status200OK;

        public string? ReasonPhrase { get; set; }

        public IHeaderDictionary Headers { get; set; } = new HeaderDictionary();

        public Stream Body { get; set; } = Stream.Null;

        public bool HasStarted { get; private set; }

        public void OnStarting(Func<object, Task> callback, object state)
        {
            if (HasStarted)
                throw new InvalidOperationException("The response has already started.");

            _onStarting.Push((callback, state));
        }

        public void OnCompleted(Func<object, Task> callback, object state)
        {
        }

        public async Task StartAsync()
        {
            while (_onStarting.TryPop(out var entry))
                await entry.Callback(entry.State);

            HasStarted = true;
        }
    }
}
