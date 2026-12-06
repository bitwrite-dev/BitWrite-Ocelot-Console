using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;

namespace BitWrite.OcelotConsole.Gateway.Abstractions.Tests;

public sealed class RuntimeServiceRegistryTests
{
    [Fact]
    public void Add_AcceptsValidDescriptorsInRegistrationOrder()
    {
        var registry = new RuntimeServiceRegistry();

        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(IDisposable),
            typeof(MemoryStream)));
        registry.Add(RuntimeServiceDescriptor.ForInstance(
            typeof(string),
            "instance"));
        registry.Add(RuntimeServiceDescriptor.ForFactory(
            RuntimeServiceLifetime.Transient,
            typeof(Uri),
            provider => new Uri("https://example.test/")));

        registry.Descriptors.Should().HaveCount(3);
        registry.Descriptors[0].Lifetime.Should().Be(RuntimeServiceLifetime.Singleton);
        registry.Descriptors[1].Lifetime.Should().Be(RuntimeServiceLifetime.Singleton);
        registry.Descriptors[2].Lifetime.Should().Be(RuntimeServiceLifetime.Transient);
    }

    [Fact]
    public void Add_Null_Throws()
    {
        var registry = new RuntimeServiceRegistry();

        var act = () => registry.Add(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Add_RejectsDuplicateServiceTypeAcrossCallers()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(IDisposable),
            typeof(MemoryStream)));

        var act = () => registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Scoped,
            typeof(IDisposable),
            typeof(MemoryStream)));

        var exception = act.Should().Throw<RuntimePluginRegistrationException>().Which;
        exception.Diagnostics.Should().Contain(
            diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicateRuntimeService);
        registry.Descriptors.Should().HaveCount(1);
    }

    [Fact]
    public void Descriptors_ReturnsSnapshotThatCannotMutateRegistry()
    {
        var registry = new RuntimeServiceRegistry();
        registry.Add(RuntimeServiceDescriptor.ForType(
            RuntimeServiceLifetime.Singleton,
            typeof(IDisposable),
            typeof(MemoryStream)));

        var snapshot = (RuntimeServiceDescriptor[])registry.Descriptors;
        Array.Clear(snapshot);

        registry.Descriptors.Should().HaveCount(1);
    }
}
