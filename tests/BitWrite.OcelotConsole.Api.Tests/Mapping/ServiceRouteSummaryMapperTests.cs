using BitWrite.OcelotConsole.Api.Mapping;
using BitWrite.OcelotConsole.Application.UseCases.Service;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Mapping;

/// <summary>
/// The service-routes endpoint reports a reduced route summary, and the mapper
/// must keep the fields it does carry rather than inventing them.
/// </summary>
public class ServiceRouteSummaryMapperTests
{
    [Fact]
    public void Map_PreservesEveryFieldTheSummaryCarries()
    {
        var id = RouteId.New();
        var route = new RouteSummary(id, "users-list", "GET", "/api/users", IsEnabled: false, IsDraft: true);

        var response = ServiceRouteSummaryMapper.Map(route);

        response.Id.Should().Be(id.Value.ToString());
        response.Key.Should().Be("users-list");
        response.Method.Should().Be("GET");
        response.UpstreamPath.Should().Be("/api/users");
        // The regression: a disabled route used to be reported as enabled because
        // the summary was projected onto the full route shape with a hard-coded true.
        response.IsEnabled.Should().BeFalse();
        response.IsDraft.Should().BeTrue();
    }

    [Fact]
    public void Map_ReportsAnEnabledRouteAsEnabled()
    {
        var route = new RouteSummary(RouteId.New(), "orders-list", "POST", "/api/orders", true, false);

        var response = ServiceRouteSummaryMapper.Map(route);

        response.IsEnabled.Should().BeTrue();
        response.IsDraft.Should().BeFalse();
    }
}
