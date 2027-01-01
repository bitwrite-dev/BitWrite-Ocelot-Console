using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ocelot.gateway.node1.Activation;
using ocelot.gateway.node1.Configuration;
using Ocelot.Configuration;
using Ocelot.Configuration.Repository;
using Ocelot.DependencyInjection;
using StackExchange.Redis;

namespace ocelot.gateway.node1;

/// <summary>
/// The Gateway Node's service registrations and middleware pipeline.
/// </summary>
/// <remarks>
/// Kept out of the entry point so a test host can exercise the same dependency
/// injection and ordering the real node uses.
/// </remarks>
public static class GatewayNodeStartup
{
    /// <summary>Registers every service the node needs before its pipeline is built.</summary>
    public static void ConfigureServices(WebHostBuilderContext context, IServiceCollection services)
    {
        var published = PublishedEnvironment.FromConfiguration(context.Configuration);
        services.AddSingleton(published);

        // Standard JWT is a native Gateway/Ocelot feature; no Runtime Plugin is required.
        services.AddNativeJwtBearerAuthentication(context.Configuration);

        var gateOptions = RequestGateOptions.FromConfiguration(context.Configuration);
        services.AddSingleton(gateOptions);
        services.AddSingleton(gateOptions.Gate);

        services.AddSingleton<ReleaseDispatchCache>();
        services.AddSingleton<IOcelotConfigurationActivation, OcelotConfigurationActivation>();
        services.AddSingleton<GatewayPluginPackageVerifier>();
        services.AddSingleton(serviceProvider => new GatewayPluginPackageLoader(
            context.Configuration["Gateway:PluginPackageCachePath"] ??
            Path.Combine(Path.GetTempPath(), "bitwrite-plugin-packages"),
            serviceProvider.GetRequiredService<GatewayPluginPackageVerifier>()));

        services.AddBitWriteGateway(context.Configuration);
        services.AddSingleton(new GatewayIdentity(
            published.GatewayId,
            published.Configured));

        // Non-dispatch readers see the same publication as dispatch, not a
        // second release state updated alongside it.
        services.AddSingleton(provider =>
            new ActiveGatewayReleaseHolder(provider.GetRequiredService<ReleaseDispatchCache>()));

        services.AddSingleton<IConnectionMultiplexer>(provider =>
        {
            var connectionString = provider
                .GetRequiredService<IConfiguration>()
                .GetConnectionString("redis")
                ?? throw new InvalidOperationException(
                    "No Redis connection string is configured, so the gateway has nowhere to " +
                    "learn what was published. Set ConnectionStrings:redis.");

            return ConnectionMultiplexer.Connect(connectionString);
        });

        services.AddSingleton<GatewayStartupValidator>();
        services.AddSingleton<ConfigurationReloader>();
        services.AddHostedService<FileConfigurationPoller>();

        services.AddSingleton(serviceProvider =>
        {
            // Ocelot 20's disk repository reads from AppContext.BaseDirectory.
            // The writer must target that same file regardless of the process
            // working directory or the host's content root.
            return new OcelotConfigurationWriter(
                AppContext.BaseDirectory,
                published.FileBaseName,
                serviceProvider.GetRequiredService<ConfigurationReloader>());
        });

        services.AddSingleton<GatewaySessionLease>();
        services.AddSingleton<IGatewayLifecycleGate>(serviceProvider =>
            new GatewayLifecycleGate(
                serviceProvider.GetRequiredService<IConnectionMultiplexer>().GetDatabase(),
                published.GatewayId,
                published.KeySegment,
                serviceProvider.GetRequiredService<GatewaySessionLease>()));

        services.AddHostedService(serviceProvider => new ConfigurationSubscriber(
            serviceProvider.GetRequiredService<IConnectionMultiplexer>(),
            serviceProvider.GetRequiredService<OcelotConfigurationWriter>(),
            serviceProvider.GetRequiredService<PublishedEnvironment>(),
            serviceProvider.GetRequiredService<ILogger<ConfigurationSubscriber>>(),
            serviceProvider.GetRequiredService<IConfiguration>(),
            new GatewayReleaseVerifier(
                serviceProvider.GetRequiredService<IRuntimePluginCatalog>()),
            serviceProvider.GetRequiredService<ActiveGatewayReleaseHolder>(),
            serviceProvider.GetRequiredService<RequestGateOptions>(),
            serviceProvider.GetRequiredService<ReleaseDispatchCache>(),
            serviceProvider.GetRequiredService<RuntimeExtensionRegistry>(),
            serviceProvider.GetRequiredService<IOcelotConfigurationActivation>(),
            serviceProvider.GetRequiredService<IGatewayLifecycleGate>(),
            serviceProvider,
            serviceProvider.GetRequiredService<GatewaySessionLease>(),
            serviceProvider.GetRequiredService<IControlPlaneClient>(),
            serviceProvider.GetRequiredService<GatewayPluginPackageLoader>()));

        services.AddHttpClient();
        services.AddSingleton<IControlPlaneClient>(provider =>
        {
            var configuration = provider.GetRequiredService<IConfiguration>();
            var http = provider.GetRequiredService<HttpClient>();
            var controlPlaneUrl = configuration[$"{PublishedEnvironment.SectionName}:ControlPlaneUrl"];
            if (!string.IsNullOrWhiteSpace(controlPlaneUrl))
            {
                http.BaseAddress = new Uri(controlPlaneUrl);
            }

            return new HttpControlPlaneClient(
                http,
                provider.GetRequiredService<PublishedEnvironment>());
        });
        services.AddHostedService<GatewayRegistrar>();

        services.AddHealthChecks();
    }

    /// <summary>
    /// Builds the node pipeline: health outside the Gate, the Gate ahead of
    /// Ocelot, and the awaited BitWrite runtime pipeline last.
    /// </summary>
    public static Task UseGatewayPipelineAsync(IApplicationBuilder app)
    {
        app.UseHealthChecks("/health");
        app.UseRouting();
        app.UseEndpoints(endpoints =>
            endpoints.MapGet("/", () => Results.Ok(new { status = "ok" })));
        app.UseRequestGate();
        return app.UseBitWriteRuntimePipeline();
    }
}
