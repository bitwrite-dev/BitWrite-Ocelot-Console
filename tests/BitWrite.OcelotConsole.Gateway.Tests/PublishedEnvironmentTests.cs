using System.Collections.Generic;
using System.IO;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Node1Config = ocelot.gateway.node1.Configuration;
using Node2Config = ocelot.gateway.node2.Configuration;
using Node3Config = ocelot.gateway.node3.Configuration;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Tests;

/// <summary>
/// Focused tests for <see cref="Node1Config.PublishedEnvironment"/> configuration loading.
/// </summary>
public sealed class PublishedEnvironmentTests
{
    public static readonly IEnumerable<object[]> Nodes =
    [
        ["ocelot.gateway.node-1", "0a1b2c3d-0000-4000-8000-000000000001"],
        ["ocelot.gateway.node-2", "0a1b2c3d-0000-4000-8000-000000000002"],
        ["ocelot.gateway.node-3", "0a1b2c3d-0000-4000-8000-000000000003"],
    ];

    [Theory]
    [MemberData(nameof(Nodes))]
    public void FromConfiguration_ReadsValidGatewayIdFromApplicationConfiguration(string node, string gatewayId)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Gateway:Environment"] = "Development",
                ["Gateway:NodeName"] = node,
                ["Gateway:GatewayId"] = gatewayId,
                ["Gateway:ControlPlaneUrl"] = "http://localhost:5039",
            })
            .Build();

        var (publishedGatewayId, configured) = Read(node, configuration);

        publishedGatewayId.Should().Be(gatewayId);
        configured.Should().Be("Development");
    }

    [Theory]
    [MemberData(nameof(Nodes))]
    public void FromConfiguration_ThrowsWhenGatewayIdMissing(string node, string gatewayId)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Gateway:Environment"] = "Development",
                ["Gateway:NodeName"] = node,
                ["Gateway:ControlPlaneUrl"] = "http://localhost:5039",
            })
            .Build();

        _ = gatewayId;
        var act = () => Read(node, configuration);

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("Gateway:GatewayId must be a non-empty provisioned Gateway identity.");
    }

    [Theory]
    [MemberData(nameof(Nodes))]
    public void FromConfiguration_ThrowsWhenGatewayIdEmpty(string node, string gatewayId)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Gateway:Environment"] = "Development",
                ["Gateway:NodeName"] = node,
                ["Gateway:GatewayId"] = "",
                ["Gateway:ControlPlaneUrl"] = "http://localhost:5039",
            })
            .Build();

        _ = gatewayId;
        var act = () => Read(node, configuration);

        act.Should()
            .Throw<InvalidOperationException>()
            .WithMessage("Gateway:GatewayId must be a non-empty provisioned Gateway identity.");
    }

    [Theory]
    [MemberData(nameof(Nodes))]
    public void DevelopmentConfiguration_IsLoadedForEachNodeProject(string node, string gatewayId)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(NodeDirectory(node))
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: false)
            .AddJsonFile("appsettings.Development.json", optional: true, reloadOnChange: false)
            .Build();

        var (publishedGatewayId, configured) = Read(node, configuration);

        publishedGatewayId.Should().Be(gatewayId);
        configured.Should().Be("Development");
    }

    [Fact]
    public void EachNodeRetainsItsOwnDistinctGatewayId()
    {
        var ids = new HashSet<string>();
        foreach (var data in Nodes)
        {
            var node = (string)data[0];
            var gatewayId = (string)data[1];
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Gateway:Environment"] = "Development",
                    ["Gateway:GatewayId"] = gatewayId,
                })
                .Build();

            var (publishedGatewayId, _) = Read(node, configuration);
            ids.Add(publishedGatewayId);
        }

        ids.Should().HaveCount(3);
        ids.Should().Contain("0a1b2c3d-0000-4000-8000-000000000001");
        ids.Should().Contain("0a1b2c3d-0000-4000-8000-000000000002");
        ids.Should().Contain("0a1b2c3d-0000-4000-8000-000000000003");
    }

    [Fact]
    public void EnvironmentVariableOverride_TakesPrecedenceOverAppConfiguration()
    {
        try
        {
            Environment.SetEnvironmentVariable("Gateway__GatewayId", "0a1b2c3d-0000-4000-8000-000000000099");
            Environment.SetEnvironmentVariable("Gateway__Environment", "Development");

            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Gateway:Environment"] = "Development",
                    ["Gateway:GatewayId"] = "0a1b2c3d-0000-4000-8000-000000000001",
                })
                .AddEnvironmentVariables()
                .Build();

            var (publishedGatewayId, _) = Read("ocelot.gateway.node-1", configuration);

            publishedGatewayId.Should().Be("0a1b2c3d-0000-4000-8000-000000000099");
        }
        finally
        {
            Environment.SetEnvironmentVariable("Gateway__GatewayId", null);
            Environment.SetEnvironmentVariable("Gateway__Environment", null);
        }
    }

    private static (string GatewayId, string Configured) Read(string node, IConfiguration configuration)
    {
        var published = node switch
        {
            "ocelot.gateway.node-1" => (object)Node1Config.PublishedEnvironment.FromConfiguration(configuration),
            "ocelot.gateway.node-2" => (object)Node2Config.PublishedEnvironment.FromConfiguration(configuration),
            "ocelot.gateway.node-3" => (object)Node3Config.PublishedEnvironment.FromConfiguration(configuration),
            _ => throw new ArgumentOutOfRangeException(nameof(node)),
        };

        dynamic environment = published;
        return (environment.GatewayId, environment.Configured);
    }

    private static string NodeDirectory(string node)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "nodes", node)))
        {
            directory = directory.Parent;
        }

        return directory is null
            ? throw new InvalidOperationException("Repository root could not be located.")
            : Path.Combine(directory.FullName, "nodes", node);
    }
}
