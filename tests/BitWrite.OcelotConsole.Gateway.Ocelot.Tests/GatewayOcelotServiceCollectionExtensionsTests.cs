using System.Reflection;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

public sealed class GatewayOcelotServiceCollectionExtensionsTests
{
    [Fact]
    public void AddBitWriteGateway_RejectsNullServices()
    {
        var config = new ConfigurationBuilder().Build();

        var act = () => GatewayOcelotServiceCollectionExtensions.AddBitWriteGateway(null!, config);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void AddBitWriteGateway_RejectsNullConfiguration()
    {
        var services = new ServiceCollection();

        var act = () => services.AddBitWriteGateway(null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void AddBitWriteGateway_AcceptsValidConfiguration()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ocelot:Routes:0:DownstreamPathTemplate"] = "/api/test",
                ["Ocelot:Routes:0:DownstreamScheme"] = "http",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Port"] = "8080",
                ["Ocelot:GlobalConfiguration:RequestIdKey"] = "X-Request-Id",
            })
            .Build();

        var result = services.AddBitWriteGateway(config);

        result.Should().BeSameAs(services);
    }

    [Fact]
    public void AddBitWriteGateway_ReturnsSameServiceCollectionInstance()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();

        var result = services.AddBitWriteGateway(config);

        result.Should().BeSameAs(services);
    }

    [Fact]
    public void ValidateOcelotVersion_AcceptsTwentyPointZero()
    {
        GatewayOcelotServiceCollectionExtensions.ValidateOcelotVersion(new Version(20, 0, 0));
    }

    [Theory]
    [InlineData(18, 0, 0)]
    [InlineData(19, 0, 0)]
    [InlineData(21, 0, 0)]
    [InlineData(20, 1, 0)]
    [InlineData(20, 0, 1)]
    public void ValidateOcelotVersion_RejectsUnsupportedVersions(int major, int minor, int build)
    {
        var act = () => GatewayOcelotServiceCollectionExtensions.ValidateOcelotVersion(new Version(major, minor, build));

        var ex = act.Should().Throw<InvalidOperationException>().Which;
        ex.Message.Should().Contain("Ocelot version");
        ex.Message.Should().Contain("20.0.0");
    }

    [Fact]
    public void ValidateOcelotVersion_RejectsNullVersion()
    {
        var act = () => GatewayOcelotServiceCollectionExtensions.ValidateOcelotVersion(null);

        var ex = act.Should().Throw<InvalidOperationException>().Which;
        ex.Message.Should().Contain("Ocelot version");
        ex.Message.Should().Contain("20.0.0");
    }

    [Fact]
    public void AddBitWriteGateway_RejectsDownstreamHttpVersionPolicyOnRoute()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ocelot:Routes:0:DownstreamPathTemplate"] = "/api/test",
                ["Ocelot:Routes:0:DownstreamHttpVersionPolicy"] = "RequestVersionExact",
                ["Ocelot:Routes:0:DownstreamScheme"] = "http",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Port"] = "8080",
            })
            .Build();

        var act = () => services.AddBitWriteGateway(config);

        var ex = act.Should().Throw<InvalidOperationException>().Which;
        ex.Message.Should().Contain("DownstreamHttpVersionPolicy");
        ex.Message.Should().Contain("Ocelot:Routes[0]:DownstreamHttpVersionPolicy");
    }

    [Fact]
    public void AddBitWriteGateway_RejectsPooledConnectionLifetimeOnGlobalConfig()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ocelot:GlobalConfiguration:HttpHandlerOptions:PooledConnectionLifetime"] = "300",
            })
            .Build();

        var act = () => services.AddBitWriteGateway(config);

        var ex = act.Should().Throw<InvalidOperationException>().Which;
        ex.Message.Should().Contain("PooledConnectionLifetime");
        ex.Message.Should().Contain("Ocelot:GlobalConfiguration:HttpHandlerOptions:PooledConnectionLifetime");
    }

    [Fact]
    public void AddBitWriteGateway_DoesNotRejectUnrelatedDownstreamHttpVersionPolicy()
    {
        // A similarly named property outside Ocelot:Routes must not trigger rejection.
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SomeOtherSection:DownstreamHttpVersionPolicy"] = "RequestVersionExact",
                ["Ocelot:Routes:0:DownstreamPathTemplate"] = "/api/test",
            })
            .Build();

        var act = () => services.AddBitWriteGateway(config);

        act.Should().NotThrow();
    }

    [Fact]
    public void AddBitWriteGateway_DoesNotRejectUnrelatedPooledConnectionLifetime()
    {
        // A similarly named property outside Ocelot:GlobalConfiguration:HttpHandlerOptions must not trigger rejection.
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["SomeOtherSection:PooledConnectionLifetime"] = "300",
                ["Ocelot:Routes:0:DownstreamPathTemplate"] = "/api/test",
            })
            .Build();

        var act = () => services.AddBitWriteGateway(config);

        act.Should().NotThrow();
    }

    [Fact]
    public void AddBitWriteGateway_AcceptsValidOcelotConfiguration()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Ocelot:Routes:0:DownstreamPathTemplate"] = "/api/test",
                ["Ocelot:Routes:0:DownstreamScheme"] = "http",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Ocelot:Routes:0:DownstreamHostAndPorts:0:Port"] = "8080",
                ["Ocelot:GlobalConfiguration:RequestIdKey"] = "X-Request-Id",
                ["Ocelot:GlobalConfiguration:HttpHandlerOptions:AllowAutoRedirect"] = "false",
                ["Ocelot:GlobalConfiguration:HttpHandlerOptions:UseCookieContainer"] = "true",
                ["Ocelot:GlobalConfiguration:HttpHandlerOptions:UseTracing"] = "false",
                ["Ocelot:GlobalConfiguration:HttpHandlerOptions:UseProxy"] = "true",
                ["Ocelot:GlobalConfiguration:HttpHandlerOptions:MaxConnectionsPerServer"] = "100",
            })
            .Build();

        var act = () => services.AddBitWriteGateway(config);

        act.Should().NotThrow();
    }

    [Fact]
    public void AddBitWriteGateway_DoesNotRegisterDelegatingHandlerAPI()
    {
        // Scope protection: PE-03.02 must not expose Delegating Handler registration.
        var methods = typeof(GatewayOcelotServiceCollectionExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static);

        methods.Should().NotContain(m =>
            m.Name.Contains("DelegatingHandler", StringComparison.OrdinalIgnoreCase) ||
            m.Name.Contains("Handler", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AddBitWriteGateway_DoesNotRegisterAuthenticationSchemeAPI()
    {
        // Scope protection: PE-03.02 must not expose Authentication Scheme registration.
        var methods = typeof(GatewayOcelotServiceCollectionExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static);

        methods.Should().NotContain(m =>
            m.Name.Contains("Authentication", StringComparison.OrdinalIgnoreCase) ||
            m.Name.Contains("Auth", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AddBitWriteGateway_DoesNotExposeMiddlewareCompositionAPI()
    {
        // Scope protection: PE-03.02 must not expose middleware pipeline composition.
        var methods = typeof(GatewayOcelotServiceCollectionExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static);

        methods.Should().NotContain(m =>
            m.Name.Contains("Middleware", StringComparison.OrdinalIgnoreCase) ||
            m.Name.Contains("Pipeline", StringComparison.OrdinalIgnoreCase) ||
            m.Name.Contains("Composition", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AddBitWriteGateway_OnlyExposesAddBitWriteGateway()
    {
        // The only public method should be AddBitWriteGateway.
        var methods = typeof(GatewayOcelotServiceCollectionExtensions)
            .GetMethods(BindingFlags.Public | BindingFlags.Static);

        methods.Should().HaveCount(1);
        methods[0].Name.Should().Be("AddBitWriteGateway");
    }
}
