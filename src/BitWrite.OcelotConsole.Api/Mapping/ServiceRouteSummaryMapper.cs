using ApiDtos = BitWrite.OcelotConsole.Api.DTOs;
using AppService = BitWrite.OcelotConsole.Application.UseCases.Service;

namespace BitWrite.OcelotConsole.Api.Mapping;

/// <summary>
/// Projects a service's route summary onto the API response shape.
/// </summary>
/// <remarks>
/// The service-routes query returns a reduced <see cref="AppService.RouteSummary"/>.
/// It used to be mapped onto the full <c>RouteResponse</c>, which forced the
/// fields the summary does not carry to be filled with placeholders: every route
/// was reported enabled, and the service id, targets and timestamps were blank or
/// <see cref="DateTimeOffset.MinValue"/>. Keeping the mapping here lets a test
/// assert that the values the summary does carry survive unchanged.
/// </remarks>
public static class ServiceRouteSummaryMapper
{
    public static ApiDtos.ServiceRouteSummaryResponse Map(AppService.RouteSummary route) =>
        new(
            route.Id.Value.ToString(),
            route.Key,
            route.Method,
            route.UpstreamPath,
            route.IsEnabled,
            route.IsDraft);
}
