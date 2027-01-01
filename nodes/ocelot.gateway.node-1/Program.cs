using BitWrite.OcelotConsole.Gateway.Ocelot;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ocelot.gateway.node1;
using ocelot.gateway.node1.Activation;
using ocelot.gateway.node1.Configuration;
using Ocelot.Configuration.Repository;
using Ocelot.DependencyInjection;
using StackExchange.Redis;

// Built through ConfigureWebHostDefaults rather than WebApplication.CreateBuilder,
// because Ocelot 18's AddOcelot extends IConfigurationBuilder and needs an
// IWebHostEnvironment, and neither is reachable from the minimal hosting model.
// The environment this node serves is a setting: the file Ocelot reads and the
// key the published snapshot is read from both follow from it, and a fleet of
// nodes differs by that setting rather than by a fork of this file.
Task? runtimePipelineTask = null;

var host = Host.CreateDefaultBuilder(args)
    .ConfigureWebHostDefaults(web =>
    {
        web.ConfigureAppConfiguration((context, config) =>
        {
            var applicationConfiguration = config.Build();
            var published = PublishedEnvironment.FromConfiguration(applicationConfiguration);

            // Ocelot 20's DiskFileConfigurationRepository resolves its file from
            // AppContext.BaseDirectory. Startup seeding and AddOcelot must use that
            // exact directory; the host content root can be the project directory
            // when launched from source and would make the subscriber write a file
            // that Ocelot never polls.
            var contentRoot = AppContext.BaseDirectory;

            // Ocelot resolves its configuration file from the content root, so this has to
            // be set before the callback below reads it — and it is itself a configuration
            // callback, so it comes first in the chain. The assembly's own directory, rather
            // than the working directory: that is the project folder when launched from
            // there and the output folder when deployed, and only the assembly's directory
            // is the same place in both.
            // Ocelot reads a file. This is that file, and it is a real requirement: Ocelot
            // loads it during startup, before the subscriber can act on a publication.
            // What fills it afterwards is the subscriber.
            //
            // The file has to exist under the name this node's environment spells, and
            // Ocelot reads it as required — so a node configured for an environment whose
            // file was never shipped would fail to start over a name rather than over a
            // configuration. The shipped template is copied there once, before Ocelot
            // looks, and only when the file is missing.
            PublishedEnvironment.EnsureConfigurationFile(contentRoot, published);

            config.AddOcelot(contentRoot, context.HostingEnvironment);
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
