using System.Reflection;
using BitWrite.OcelotConsole.Api.DTOs;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

public sealed class GatewayInventoryQueryContractTests
{
    [Fact]
    public void InventoryResponseDoesNotExposeCredentialsOrFingerprints()
    {
        var names = typeof(GatewayInventoryResponse)
            .GetProperties()
            .Select(property => property.Name)
            .ToArray();

        names.Should().NotContain(new[]
        {
            "BootstrapSecret",
            "BootstrapFingerprint",
            "SessionToken",
            "SessionId",
            "Nonce",
        });
    }

    [Fact]
    public void InventoryResponseSeparatesAcceptedCompleteAndAttempt()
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
            "CollectedAtUtc",
            "AcceptedAtUtc",
            "IsStale",
            "ProtocolMode",
        });
    }

    [Fact]
    public void RuntimeStatusResponseCarriesOptionalInventory()
    {
        typeof(RuntimeStatusResponse)
            .GetProperty("Inventory")!
            .PropertyType.Should().Be<GatewayInventoryResponse?>();
    }
}
