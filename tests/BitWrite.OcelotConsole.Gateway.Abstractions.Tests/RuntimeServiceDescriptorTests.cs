namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeServiceDescriptorTests
{
    [Fact]
    public void ForType_StoresTypeRegistration()
    {
        var descriptor = RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Scoped,
            typeof(ISampleService),
            typeof(SampleService));

        descriptor.Lifetime.Should().Be(RuntimeServiceLifetime.Scoped);
        descriptor.ServiceType.Should().Be(typeof(ISampleService));
        descriptor.ImplementationType.Should().Be(typeof(SampleService));
        descriptor.Instance.Should().BeNull();
        descriptor.Factory.Should().BeNull();
    }

    [Fact]
    public void ForInstance_StoresSingletonInstance()
    {
        var instance = new SampleService();
        var descriptor = RuntimeServiceDescriptor.ForInstance(typeof(ISampleService), instance);

        descriptor.Lifetime.Should().Be(RuntimeServiceLifetime.Singleton);
        descriptor.Instance.Should().BeSameAs(instance);
        descriptor.ImplementationType.Should().BeNull();
        descriptor.Factory.Should().BeNull();
    }

    [Fact]
    public void ForFactory_StoresFactoryRegistration()
    {
        Func<IServiceProvider, object> factory = _ => new SampleService();

        var descriptor = RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Transient,
            typeof(ISampleService),
            factory);

        descriptor.Lifetime.Should().Be(RuntimeServiceLifetime.Transient);
        descriptor.Factory.Should().BeSameAs(factory);
        descriptor.Instance.Should().BeNull();
        descriptor.ImplementationType.Should().BeNull();
    }

    [Fact]
    public void ForType_RejectsUndefinedLifetime()
    {
        Action act = () => RuntimeServiceDescriptor.ForType(
            (RuntimeServiceLifetime)999,
            typeof(ISampleService),
            typeof(SampleService));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ForType_RejectsNullTypes()
    {
        Action serviceType = () => RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            null!,
            typeof(SampleService));
        Action implementationType = () => RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(ISampleService),
            null!);

        serviceType.Should().Throw<ArgumentNullException>();
        implementationType.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ForInstance_RejectsNullArguments()
    {
        Action serviceType = () => RuntimeServiceDescriptor.ForInstance(null!, new SampleService());
        Action instance = () => RuntimeServiceDescriptor.ForInstance(typeof(ISampleService), null!);

        serviceType.Should().Throw<ArgumentNullException>();
        instance.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void ForFactory_RejectsNullFactory()
    {
        Action act = () => RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Singleton,
            typeof(ISampleService),
            null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Extensions_RegisterAllSupportedLifetimes()
    {
        var registry = new FakeRuntimeServiceRegistry();

        registry.AddSingleton<ISampleService, SampleService>();
        registry.AddScoped<ISampleService, SampleService>();
        registry.AddTransient<ISampleService, SampleService>();

        registry.Descriptors.Select(descriptor => descriptor.Lifetime).Should().Equal(
            RuntimeServiceLifetime.Singleton,
            RuntimeServiceLifetime.Scoped,
            RuntimeServiceLifetime.Transient);
    }

    [Fact]
    public void Extensions_RegisterInstanceAndFactory()
    {
        var registry = new FakeRuntimeServiceRegistry();
        var instance = new SampleService();

        registry.AddSingleton<ISampleService>(instance);
        registry.AddSingleton<ISampleService>(_ => new SampleService());

        registry.Descriptors[0].Instance.Should().BeSameAs(instance);
        registry.Descriptors[1].Factory.Should().NotBeNull();
    }

    [Fact]
    public void Extensions_RegisterSelfTypes()
    {
        var registry = new FakeRuntimeServiceRegistry();

        registry.AddSingleton<SampleService>();
        registry.AddScoped<SampleService>();
        registry.AddTransient<SampleService>();

        registry.Descriptors.Should().OnlyContain(
            descriptor => descriptor.ServiceType == typeof(SampleService) &&
                          descriptor.ImplementationType == typeof(SampleService));
    }

    [Fact]
    public void Extensions_RejectNullRegistry()
    {
        IRuntimeServiceRegistry registry = null!;

        Action act = () => registry.AddSingleton<SampleService>();

        act.Should().Throw<ArgumentNullException>();
    }

    private interface ISampleService
    {
    }

    private sealed class SampleService : ISampleService
    {
    }
}
