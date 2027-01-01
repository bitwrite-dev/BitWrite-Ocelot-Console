using BitWrite.OcelotConsole.Gateway.Ocelot;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ocelot.gateway.node2;
using ocelot.gateway.node2.Configuration;
using Ocelot.Configuration.Repository;
using Ocelot.DependencyInjection;
using StackExchange.Redis;

// Built through ConfigureWebHostDefaults rather than WebApplication.CreateBuilder,
// because Ocelot 18's AddOcelot extends IConfigurationBuilder and needs an
// IWebHostEnvironment, and neither is reachable from the minimal hosting model.
// The environment this node serves is a setting: the file Ocelot reads and the
// key the published snapshot is read from both follow from it, and a fleet of
// nodes differs by that setting rather than by a fork of this file.
string _contentRoot = AppContext.BaseDirectory;

Task? runtimePipelineTask = null;

var host = Host.CreateDefaultBuilder(args)
    .ConfigureWebHostDefaults(web =>
    {
        web.ConfigureAppConfiguration((context, config) =>
        {
            var applicationConfiguration = config.Build();
            var published = PublishedEnvironment.FromConfiguration(applicationConfiguration);

            // Ocelot's disk repository and the publication writer share this
            // single file. ASPNETCORE_ENVIRONMENT selects host services only; it
            // never changes the Ocelot configuration source.
            var contentRoot = AppContext.BaseDirectory;
            PublishedEnvironment.EnsureConfigurationFile(contentRoot, published);
            PublishedEnvironment.AddOcelotConfiguration(config, contentRoot);
        });

        web.ConfigureServices(GatewayNodeStartup.ConfigureServices);

        web.Configure(app => runtimePipelineTask = GatewayNodeStartup.UseGatewayPipelineAsync(app));
    })
.Build();

await host.StartAsync();

try
{
    // UseOcelot completes asynchronously; awaiting it before serving requests avoids
    // starting the host with a pipeline whose composition is still in flight.
    if (runtimePipelineTask is null)
    {
        throw new InvalidOperationException("The Gateway runtime pipeline was not composed.");
    }

    await runtimePipelineTask;

    // Run startup validation: ensure the published configuration matches this
    // gateway's environment before the gateway starts routing traffic.
    var validator = host.Services.GetRequiredService<GatewayStartupValidator>();
    await validator.ValidateAsync();

    await host.WaitForShutdownAsync();
}
catch
{
    await host.StopAsync();
    throw;
}

/// <summary>Exposed so the tests can host the same pipeline.</summary>
public partial class Program;
