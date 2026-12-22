using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/plugin-catalog")]
[Authorize(Policy = "perm:plugins.read")]
public sealed class PluginCatalogController : BaseApiController
{
    private readonly GetPluginCatalogQueryHandler _list;
    private readonly GetPluginCatalogEntryQueryHandler _get;

    public PluginCatalogController(
        GetPluginCatalogQueryHandler list,
        GetPluginCatalogEntryQueryHandler get)
    {
        _list = list;
        _get = get;
    }

    [HttpGet]
    public async Task<ActionResult<PluginCatalogResponse>> Get(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? state = null,
        [FromQuery] bool? registered = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return HandleResult(await _list.HandleAsync(
                new PluginCatalogQuery(page, pageSize, state, registered),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    [HttpGet("{pluginId}")]
    public async Task<ActionResult<PluginCatalogEntryResponse>> GetOne(
        string pluginId,
        CancellationToken cancellationToken)
    {
        try
        {
            return HandleResult(await _get.HandleAsync(
                new GetPluginCatalogEntryQuery(pluginId),
                cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }
}
