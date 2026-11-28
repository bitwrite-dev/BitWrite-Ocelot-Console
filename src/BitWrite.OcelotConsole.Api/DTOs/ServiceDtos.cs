using System.ComponentModel.DataAnnotations;

namespace BitWrite.OcelotConsole.Api.DTOs;

/// <summary>
/// One endpoint of a service, as the domain actually stores one.
/// </summary>
/// <remarks>
/// This used to be the route's <c>DownstreamTargetRequest</c>, which also carries a
/// scheme and a path. A <c>ServiceEndpoint</c> has host, port, weight and isActive and
/// nothing else, so the two fields were accepted and then dropped — and echoed back
/// as the invented constants "http" and "/". A caller could type a path, see it come
/// back as "/", and have no way to tell it was never stored.
/// <para>
/// Weight is here because the domain has it and uses it for load balancing, but it
/// appeared in neither the request nor the response: a caller could neither see what
/// an endpoint weighed nor change it.
/// </para>
/// </remarks>
public record ServiceEndpointRequest(
    [Required][MaxLength(200)] string Host,
    [Required][Range(1, 65535)] int Port,
    [Range(1, 1000)] int Weight = 1
);

/// <summary>
/// A service endpoint as stored, which is the same four fields and no more.
/// </summary>
public record ServiceEndpointResponse(
    string Host,
    int Port,
    int Weight,
    bool IsActive
);

public record CreateServiceRequest(
    [Required][MaxLength(200)] string Name,
    [MaxLength(1000)] string? Description,
    List<ServiceEndpointRequest>? DownstreamTargets
);

public record UpdateServiceRequest(
    [MaxLength(200)] string? Name,
    [MaxLength(1000)] string? Description,
    List<ServiceEndpointRequest>? DownstreamTargets
);

public record ServiceResponse(
    string Id,
    string Name,
    string? Description,
    List<ServiceEndpointResponse> DownstreamTargets,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    /// <summary>
    /// Whether this service has changed since a snapshot last captured it.
    /// </summary>
    /// <remarks>
    /// The create page counts these; see <see cref="RouteResponse.IsDraft"/>.
    /// </remarks>
    bool IsDraft
);

public record ServiceListResponse(
    List<ServiceResponse> Services,
    int TotalCount,
    int Page,
    int PageSize
);

/// <summary>
/// A route that belongs to a service, in the reduced shape this endpoint reports.
/// </summary>
/// <remarks>
/// Deliberately not a <see cref="RouteResponse"/>: the query behind this endpoint
/// returns a summary, so projecting it onto the full route shape meant filling
/// the missing fields with invented values — a disabled route was reported as
/// enabled, and the service id and timestamps were blank. A caller can now tell
/// what is known from what is not.
/// </remarks>
public record ServiceRouteSummaryResponse(
    string Id,
    string Key,
    string Method,
    string UpstreamPath,
    bool IsEnabled,
    bool IsDraft
);

public record ServiceRoutesResponse(
    List<ServiceRouteSummaryResponse> Routes
);
