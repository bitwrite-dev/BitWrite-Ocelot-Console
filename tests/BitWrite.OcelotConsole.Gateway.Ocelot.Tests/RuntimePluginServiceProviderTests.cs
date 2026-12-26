using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class RuntimePluginServiceProviderTests
{
    [Fact]
    public async Task ScopedPluginServices_AreSharedWithinRequestAndIsolatedAcrossRequests()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Scoped,
            typeof(ScopedPluginService),
            _ => new ScopedPluginService()));

        using var host = new ServiceCollection().BuildServiceProvider();
        await using var runtime = new RuntimePluginServiceProvider(host, registry);

        await using var firstRequest = runtime.CreateRequestScope(host);
        await using var secondRequest = runtime.CreateRequestScope(host);

        var first = firstRequest.ServiceProvider.GetRequiredService<ScopedPluginService>();
        var firstAgain = firstRequest.ServiceProvider.GetRequiredService<ScopedPluginService>();
        var second = secondRequest.ServiceProvider.GetRequiredService<ScopedPluginService>();

        firstAgain.Should().BeSameAs(first);
        second.Should().NotBeSameAs(first);
    }

    [Fact]
    public async Task SingletonPluginServices_AreSharedAcrossRequests()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Singleton,
            typeof(SingletonPluginService),
            _ => new SingletonPluginService()));

        using var host = new ServiceCollection().BuildServiceProvider();
        await using var runtime = new RuntimePluginServiceProvider(host, registry);

        await using var firstRequest = runtime.CreateRequestScope(host);
        await using var secondRequest = runtime.CreateRequestScope(host);

        var first = firstRequest.ServiceProvider.GetRequiredService<SingletonPluginService>();
        var second = secondRequest.ServiceProvider.GetRequiredService<SingletonPluginService>();

        second.Should().BeSameAs(first);
    }

    [Fact]
    public async Task HostServices_RemainAvailableAsFallback()
    {
        var expected = new HostService();
        var services = new ServiceCollection();
        services.AddSingleton(expected);
        using var host = services.BuildServiceProvider();
        var registry = new RuntimeServiceRegistry();
        await using var runtime = new RuntimePluginServiceProvider(host, registry);
        await using var request = runtime.CreateRequestScope(host);

        var actual = request.ServiceProvider.GetRequiredService<HostService>();

        actual.Should().BeSameAs(expected);
    }

    [Fact]
    public async Task ScopedPluginService_CannotBeResolvedFromReleaseRoot()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Scoped,
            typeof(ScopedPluginService),
            _ => new ScopedPluginService()));

        using var host = new ServiceCollection().BuildServiceProvider();
        await using var runtime = new RuntimePluginServiceProvider(host, registry);

        var act = () => runtime.GetRequiredService<ScopedPluginService>();

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*cannot be resolved from the Runtime root provider*");
    }

    private sealed class ScopedPluginService { }

    private sealed class SingletonPluginService { }

    private sealed class HostService { }
}
