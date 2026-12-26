using System.Reflection;
using System.Runtime.Loader;
using System.Runtime.Loader;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class GatewayPluginAssemblyLoadContextTests
{
    [Fact]
    public void Constructor_RejectsRelativeEntryAssemblyPath()
    {
        var act = () => new GatewayPluginAssemblyLoadContext("plugin.dll");

        act.Should().Throw<ArgumentException>()
            .WithParameterName("entryAssemblyPath");
    }

    [Fact]
    public void LoadFromAssemblyName_SharesGatewayContractsFromDefaultContext()
    {
        var entryAssemblyPath = Assembly.GetExecutingAssembly().Location;
        var context = new GatewayPluginAssemblyLoadContext(entryAssemblyPath);

        try
        {
            var loaded = context.LoadFromAssemblyName(typeof(IRuntimePlugin).Assembly.GetName());

            loaded.Should().BeSameAs(typeof(IRuntimePlugin).Assembly);
            AssemblyLoadContext.GetLoadContext(loaded).Should().Be(AssemblyLoadContext.Default);
        }
        finally
        {
            context.Unload();
        }
    }
}
