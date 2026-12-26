using System.Net.Http;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Ocelot.Middleware;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

/// <summary>
/// Task 7: every Runtime contribution is attributed to its owning Plugin.
/// </summary>
public sealed class RuntimePluginRegistrationOwnershipTests
{
    [Fact]
    public void ExtensionFacade_StampsMiddlewareHandlerAndSchemeOwners()
    {
        var registry = new RuntimeExtensionRegistry();
        var facade = new RuntimePluginExtensionRegistry(registry, PluginId.Create("plugin-a"));

        facade.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(MarkerMiddleware)));
        facade.AddDelegatingHandler(RuntimeDelegatingHandlerRegistration.ForGlobal(
            typeof(MarkerHandler)));
        facade.AddAuthenticationScheme(new RuntimeAuthenticationSchemeRegistration(
            "sample", typeof(MarkerMiddleware)));

        registry.Middleware.Should().ContainSingle()
            .Which.OwnerPluginId!.Value.Should().Be("plugin-a");
        registry.DelegatingHandlers.Should().ContainSingle()
            .Which.OwnerPluginId!.Value.Should().Be("plugin-a");
        registry.AuthenticationSchemes.Should().ContainSingle()
            .Which.OwnerPluginId!.Value.Should().Be("plugin-a");
    }

    [Fact]
    public void ServiceFacade_StampsServiceOwner()
    {
        var services = new RuntimeServiceRegistry();
        var facade = new RuntimePluginServiceRegistry(services, PluginId.Create("plugin-a"));

        facade.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(MarkerService),
            typeof(MarkerService)));

        services.Descriptors.Should().ContainSingle()
            .Which.OwnerPluginId!.Value.Should().Be("plugin-a");
    }

    [Fact]
    public void TwoPluginsMayRegisterTheSameMiddlewareType()
    {
        var serviceCollection = new ServiceCollection();
        serviceCollection.AddSingleton<RuntimeExtensionRegistry>();
        serviceCollection.AddSingleton<RuntimeDiagnostics>();
        serviceCollection.AddSingleton<IRuntimeDiagnostics>(
            provider => provider.GetRequiredService<RuntimeDiagnostics>());
        using var provider = serviceCollection.BuildServiceProvider();
        var registry = provider.GetRequiredService<RuntimeExtensionRegistry>();

        new RuntimePluginExtensionRegistry(registry, PluginId.Create("plugin-a"))
            .AddMiddleware(new RuntimeMiddlewareRegistration(
                GatewayPipelineStage.PreAuthentication, typeof(MarkerMiddleware)));
        new RuntimePluginExtensionRegistry(registry, PluginId.Create("plugin-b"))
            .AddMiddleware(new RuntimeMiddlewareRegistration(
                GatewayPipelineStage.PreAuthentication, typeof(MarkerMiddleware)));

        var configuration = new OcelotPipelineConfiguration();
        var app = new ApplicationBuilder(provider);

        var act = () => app.ComposeRuntimePipeline(registry.Middleware, configuration, provider);

        act.Should().NotThrow();
        configuration.PreAuthenticationMiddleware.Should().NotBeNull();
    }

    private sealed class MarkerMiddleware
    {
        private readonly RequestDelegate _next;

        public MarkerMiddleware(RequestDelegate next) => _next = next;

        public Task InvokeAsync(HttpContext context) => _next(context);
    }

    private sealed class MarkerService
    {
    }

    private sealed class MarkerHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            base.SendAsync(request, cancellationToken);
    }
}
