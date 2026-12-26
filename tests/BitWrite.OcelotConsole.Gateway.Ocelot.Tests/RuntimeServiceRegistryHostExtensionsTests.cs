using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

public sealed class RuntimeServiceRegistryHostExtensionsTests
{
    [Fact]
    public void ApplyTo_RejectsNullRegistry()
    {
        var act = () => RuntimeServiceRegistryHostExtensions.ApplyTo(
            null!,
            new ServiceCollection());

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ApplyTo_RejectsNullServices()
    {
        var act = () => new RuntimeServiceRegistry().ApplyTo(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ApplyTo_SingletonResolvesSameInstance()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(ISingletonProbe),
            typeof(SingletonProbe)));
        var services = new ServiceCollection();

        registry.ApplyTo(services);

        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<ISingletonProbe>();
        var second = provider.GetRequiredService<ISingletonProbe>();
        second.Should().BeSameAs(first);
    }

    [Fact]
    public void ApplyTo_ScopedResolvesPerScope()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Scoped,
            typeof(IScopedProbe),
            typeof(ScopedProbe)));
        var services = new ServiceCollection();

        registry.ApplyTo(services);

        using var provider = services.BuildServiceProvider();
        using var scopeA = provider.CreateScope();
        using var scopeB = provider.CreateScope();
        var fromA = scopeA.ServiceProvider.GetRequiredService<IScopedProbe>();
        var fromB = scopeB.ServiceProvider.GetRequiredService<IScopedProbe>();
        fromB.Should().NotBeSameAs(fromA);
        scopeA.ServiceProvider.GetRequiredService<IScopedProbe>().Should().BeSameAs(fromA);
    }

    [Fact]
    public void ApplyTo_TransientResolvesNewInstance()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Transient,
            typeof(ITransientProbe),
            typeof(TransientProbe)));
        var services = new ServiceCollection();

        registry.ApplyTo(services);

        using var provider = services.BuildServiceProvider();
        var first = provider.GetRequiredService<ITransientProbe>();
        var second = provider.GetRequiredService<ITransientProbe>();
        second.Should().NotBeSameAs(first);
    }

    [Fact]
    public void ApplyTo_InstanceRegistrationResolvesTheSameObject()
    {
        var probe = new SingletonProbe();
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForInstance(typeof(ISingletonProbe), probe));
        var services = new ServiceCollection();

        registry.ApplyTo(services);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ISingletonProbe>().Should().BeSameAs(probe);
    }

    [Fact]
    public void ApplyTo_FactoryRegistrationInvokesTheFactory()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Singleton,
            typeof(ISingletonProbe),
            _ => new SingletonProbe()));
        var services = new ServiceCollection();

        registry.ApplyTo(services);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<ISingletonProbe>().Should().NotBeNull();
    }

    [Fact]
    public void ApplyTo_AppliesEveryAcceptedDescriptor()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(ISingletonProbe),
            typeof(SingletonProbe)));
        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Transient,
            typeof(ITransientProbe),
            typeof(TransientProbe)));
        var services = new ServiceCollection();

        var result = registry.ApplyTo(services);

        result.Should().BeSameAs(services);
        services.Count(descriptor => descriptor.ServiceType == typeof(ISingletonProbe)).Should().Be(1);
        services.Count(descriptor => descriptor.ServiceType == typeof(ITransientProbe)).Should().Be(1);
    }

    private interface ISingletonProbe
    {
    }

    private interface IScopedProbe
    {
    }

    private interface ITransientProbe
    {
    }

    private sealed class SingletonProbe : ISingletonProbe
    {
    }

    private sealed class ScopedProbe : IScopedProbe
    {
    }

    private sealed class TransientProbe : ITransientProbe
    {
    }
}
