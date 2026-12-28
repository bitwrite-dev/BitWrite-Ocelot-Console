using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.ResponseModifier;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Xunit;

namespace BitWrite.OcelotConsole.Plugin.ResponseModifier.Tests;

public sealed class ResponseModifierMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_AppliesStatusAndHeadersAfterDownstreamCompletes()
    {
        var context = new DefaultHttpContext();
        var callOrder = 0;
        var responseModifier = new RecordingResponseModifier(() => ++callOrder);
        context.Items[typeof(IRuntimeDownstreamResponseModifier)] = responseModifier;

        var middleware = CreateMiddleware(
            """{"statusCode":202,"headers":{"X-Response-Stage":"after-downstream"}}""",
            _ =>
            {
                callOrder.Should().Be(0);
                callOrder++;
                return Task.CompletedTask;
            });

        await middleware.InvokeAsync(context);

        callOrder.Should().Be(2);
        responseModifier.StatusCode.Should().Be(StatusCodes.Status202Accepted);
        responseModifier.Headers.Should().ContainKey("X-Response-Stage")
            .WhoseValue.Should().Be("after-downstream");
    }

    [Fact]
    public async Task InvokeAsync_PreservesDownstreamStatusWhenNoOverrideIsConfigured()
    {
        var context = new DefaultHttpContext();
        var responseModifier = new RecordingResponseModifier(() => 1, expectedOrder: 1);
        context.Items[typeof(IRuntimeDownstreamResponseModifier)] = responseModifier;
        var middleware = CreateMiddleware(
            """{"headers":{"X-BitWrite-Response-Modified":"true"}}""",
            _ => Task.CompletedTask);

        await middleware.InvokeAsync(context);

        responseModifier.StatusCode.Should().BeNull();
        responseModifier.Headers.Should().ContainKey("X-BitWrite-Response-Modified")
            .WhoseValue.Should().Be("true");
    }

    [Fact]
    public async Task InvokeAsync_FailsWhenGatewayDoesNotProvideResponseModifier()
    {
        var context = new DefaultHttpContext();
        var nextCalled = false;
        var middleware = CreateMiddleware(
            """{"statusCode":202}""",
            _ =>
            {
                nextCalled = true;
                return Task.CompletedTask;
            });

        var act = () => middleware.InvokeAsync(context);

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*did not provide the Runtime downstream response modifier*");
        nextCalled.Should().BeFalse();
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

    private sealed class RecordingResponseModifier(Func<int> nextOrder, int expectedOrder = 2) : IRuntimeDownstreamResponseModifier
    {
        public int? StatusCode { get; private set; }

        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);

        public void Apply(int? statusCode, IReadOnlyDictionary<string, string> headers)
        {
            nextOrder().Should().Be(expectedOrder);
            StatusCode = statusCode;
            foreach (var header in headers)
                Headers[header.Key] = header.Value;
        }
    }
}
