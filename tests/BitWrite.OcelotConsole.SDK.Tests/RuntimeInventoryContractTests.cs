using System.Reflection;
using BitWrite.OcelotConsole.SDK.Clients;
using BitWrite.OcelotConsole.SDK.Models.Responses;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.SDK.Tests;

public sealed class RuntimeInventoryContractTests
{
    [Fact]
    public void RuntimeClientQueriesPerGatewayInventory()
    {
        var methods = typeof(IRuntimeClient).GetMethods().Select(method => method.Name).ToArray();

        methods.Should().Contain(new[] { "GetGatewaysAsync", "GetGatewayAsync" });
    }

    [Fact]
    public void RuntimeResponseSeparatesInventorySnapshots()
    {
        var names = typeof(GatewayInventoryResponse)
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        names.Should().Contain(new[]
        {
            "LastAcceptedInventory",
            "LastCompleteInventory",
            "LastCollectionAttempt",
            "CollectionOutcome",
            "Sequence",
            "ReportId",
            "IsStale",
        });
        names.Should().NotContain("SessionToken");
    }
}
