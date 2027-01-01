using System.Net;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Moq;
using StackExchange.Redis;
using Xunit;


namespace BitWrite.OcelotConsole.Gateway.Tests;

/// <summary>
/// Exercises every Gateway Node's own registrations and pipeline rather than
/// hand-written copies of them.
/// </summary>
public sealed class GatewayNodeStartupTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ProductionHost_ResolvesActivationServices_AndKeepsHealthOutsideTheGate(int node)
    {
        Action<WebHostBuilderContext, IServiceCollection> configureServices;
        Func<IApplicationBuilder, Task> configurePipeline;
        Type gateType;
        Type optionsType;

        switch (node)
        {
            case 1:
                configureServices = ocelot.gateway.node1.GatewayNodeStartup.ConfigureServices;
                configurePipeline = ocelot.gateway.node1.GatewayNodeStartup.UseGatewayPipelineAsync;
                gateType = typeof(ocelot.gateway.node1.Activation.RequestGate);
                optionsType = typeof(ocelot.gateway.node1.Activation.RequestGateOptions);
                break;

            case 2:
                configureServices = ocelot.gateway.node2.GatewayNodeStartup.ConfigureServices;
                configurePipeline = ocelot.gateway.node2.GatewayNodeStartup.UseGatewayPipelineAsync;
                gateType = typeof(ocelot.gateway.node2.Activation.RequestGate);
                optionsType = typeof(ocelot.gateway.node2.Activation.RequestGateOptions);
                break;

            default:
                configureServices = ocelot.gateway.node3.GatewayNodeStartup.ConfigureServices;
                configurePipeline = ocelot.gateway.node3.GatewayNodeStartup.UseGatewayPipelineAsync;
                gateType = typeof(ocelot.gateway.node3.Activation.RequestGate);
                optionsType = typeof(ocelot.gateway.node3.Activation.RequestGateOptions);
                break;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:redis"] = "localhost:6379",
                ["Gateway:NodeName"] = $"node-{node}",
                ["Security:SigningKey"] = "gateway-startup-test-key-material-at-least-32-bytes",
                ["Security:Issuer"] = "BitWrite.Gateway.Tests",
                ["Security:Audience"] = "BitWrite.Gateway.Tests",
                ["Routes:0:UpstreamPathTemplate"] = "/orders",
                ["Routes:0:DownstreamPathTemplate"] = "/",
                ["Routes:0:DownstreamScheme"] = "http",
                ["Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Routes:0:DownstreamHostAndPorts:0:Port"] = "65535",
                ["Routes:0:Key"] = "orders",
            })
            .Build();

        Task? pipelineTask = null;
        var multiplexer = new Mock<IConnectionMultiplexer>();

        using var host = Host.CreateDefaultBuilder().UseEnvironment("Development")
            .ConfigureWebHostDefaults(web =>
            {
                web.UseTestServer();
                web.ConfigureAppConfiguration((_, configurationBuilder) =>
                    configurationBuilder.AddConfiguration(configuration));

                web.ConfigureServices((context, services) =>
                {
                    services.AddSingleton<IConfiguration>(configuration);
                    configureServices(context, services);

                    // The Redis-backed background services are not part of this
                    // pipeline-ordering test.
                    services.RemoveAll<IHostedService>();
                    services.AddSingleton(multiplexer.Object);
                });

                web.Configure(app => pipelineTask = configurePipeline(app));
            })
            .Build();

        var cache = host.Services.GetRequiredService<ReleaseDispatchCache>();
        host.Services.GetRequiredService<ReleaseDispatchCache>().Should().BeSameAs(cache);

        var gate = host.Services.GetRequiredService(gateType);
        var options = host.Services.GetRequiredService(optionsType);
        optionsType.GetProperty("Gate")!.GetValue(options).Should().BeSameAs(gate);

        host.Services.GetRequiredService<IOcelotConfigurationActivation>()
            .Should().BeOfType<OcelotConfigurationActivation>();

        var authenticationSchemes = host.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        (await authenticationSchemes.GetSchemeAsync(JwtBearerDefaults.AuthenticationScheme))
            .Should().NotBeNull("all Gateway Node hosts register the configured native Bearer scheme");

        using var scope1 = host.Services.CreateScope();
        using var scope2 = host.Services.CreateScope();
        scope1.ServiceProvider.GetRequiredService<RequestReleaseScope>().Should()
            .NotBeSameAs(scope2.ServiceProvider.GetRequiredService<RequestReleaseScope>());

        await host.StartAsync();

        pipelineTask.Should().NotBeNull();
        await pipelineTask!;

        // Closing admission proves health is outside the Gate and Ocelot is inside it.
        var drain = gateType.GetMethod("DrainAsync")!;
        var drained = (Task<bool>)drain.Invoke(gate, [TimeSpan.Zero, CancellationToken.None])!;
        (await drained).Should().BeTrue();

        var client = host.GetTestClient();
        (await client.GetAsync("/health")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/orders")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        await host.StopAsync();
    }
}
