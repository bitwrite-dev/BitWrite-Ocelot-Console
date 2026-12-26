using System.Collections.Concurrent;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

/// <summary>
/// PE-05.05 G1: chains are composed per exact release and never shared across
/// releases.
/// </summary>
public sealed class PluginDispatchChainFactoryTests
{
    [Fact]
    public void Create_OwnsTheExactRelease_AndUsesItsConfiguration()
    {
        var services = new ServiceCollection();
        services.AddSingleton<RuntimeExtensionRegistry>();
        services.AddSingleton<ChainMarker>();
        using var provider = services.BuildServiceProvider();
        var app = new ApplicationBuilder(provider);
        var registry = provider.GetRequiredService<RuntimeExtensionRegistry>();

        new RuntimePluginExtensionRegistry(registry, PluginId.Create("plugin-a"))
            .AddMiddleware(new RuntimeMiddlewareRegistration(
                GatewayPipelineStage.PreAuthentication,
                typeof(MarkingMiddleware)));

        var factory = new PluginDispatchChainFactory(app.ApplicationServices, registry.Middleware);
        var releaseA = ActiveGatewayRelease.Create("A", "{}", Plan("""{"v":"A"}"""));
        var releaseB = ActiveGatewayRelease.Create("B", "{}", Plan("""{"v":"B"}"""));
        RequestDelegate terminal = _ => Task.CompletedTask;
        var marker = provider.GetRequiredService<ChainMarker>();

        var chainsA = factory.Create(releaseA, terminal, terminal);
        var chainsB = factory.Create(releaseB, terminal, terminal);

        chainsA.Release.Should().BeSameAs(releaseA);
        chainsB.Release.Should().BeSameAs(releaseB);
        chainsA.For(GatewayPipelineStage.PreAuthentication).Should().NotBeNull();

        var context = new DefaultHttpContext { RequestServices = provider };
        chainsA.For(GatewayPipelineStage.PreAuthentication)!.GatewayChain(context).GetAwaiter().GetResult();
        chainsB.For(GatewayPipelineStage.PreAuthentication)!.GatewayChain(context).GetAwaiter().GetResult();

        marker.Observations.Should().Equal(
            """plugin-a:{"v":"A"}""",
            """plugin-a:{"v":"B"}""");
    }

    private static PluginExecutionPlan Plan(string configuration) =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [
                new PluginExecutionEntry(
                    PluginId.Create("plugin-a"),
                    SemanticVersion.Parse("1.0.0"),
                    "sha256:abc",
                    RuntimeConfiguration.FromJson(configuration)),
            ],
            []);

    public sealed class ChainMarker
    {
        private readonly ConcurrentQueue<string> _observations = new();

        public IReadOnlyList<string> Observations => _observations.ToArray();

        public void Add(string observation) => _observations.Enqueue(observation);
    }

    private sealed class MarkingMiddleware
    {
        private readonly RequestDelegate _next;
        private readonly RuntimePluginExecutionContext _context;
        private readonly ChainMarker _marker;

        public MarkingMiddleware(
            RequestDelegate next,
            RuntimePluginExecutionContext context,
            ChainMarker marker)
        {
            _next = next;
            _context = context;
            _marker = marker;
        }

        public Task InvokeAsync(HttpContext context)
        {
            _marker.Add($"{_context.PluginId.Value}:{_context.Configuration.Json}");
            return _next(context);
        }
    }
}
