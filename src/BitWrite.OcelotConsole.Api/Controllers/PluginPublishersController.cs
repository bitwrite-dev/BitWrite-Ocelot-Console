using BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/plugin-publishers")]
[Authorize]
public sealed class PluginPublishersController : BaseApiController
{
    private readonly PluginPublisherTrustStore _publishers;

    public PluginPublishersController(PluginPublisherTrustStore publishers) => _publishers = publishers;

    [HttpGet]
    [Authorize(Policy = "perm:plugins.read")]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        try
        {
            var official = new
            {
                fingerprint = OfficialPublisherTrust.Fingerprint,
                subject = "CN=BitWrite Official Publisher, O=BitWrite",
                status = "Approved",
                source = "Product"
            };
            return Ok(new { official, thirdParty = await _publishers.ListAsync(ct) });
        }
        catch (Exception ex) { return HandleError(ex); }
    }

    [HttpPost]
    [Authorize(Policy = "perm:plugins.manage")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(1024 * 1024 + 64 * 1024)]
    public async Task<IActionResult> Import([FromForm] IFormFile certificate, CancellationToken ct)
    {
        if (certificate is null || certificate.Length == 0)
            return BadRequest(new { error = "A public X.509 certificate file is required." });
        if (certificate.Length > 1024 * 1024)
            return BadRequest(new { error = "Publisher certificate cannot exceed 1 MB." });

        try
        {
            await using var stream = certificate.OpenReadStream();
            var actor = string.IsNullOrWhiteSpace(User.Identity?.Name) ? "authenticated-user" : User.Identity!.Name!;
            var item = await _publishers.ImportAsync(stream, certificate.FileName, actor, ct);
            return Ok(item);
        }
        catch (InvalidDataException ex) { return BadRequest(new { error = ex.Message, errorCode = "PLUGIN_PUBLISHER_CERTIFICATE_INVALID" }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message, errorCode = "PLUGIN_PUBLISHER_TRUST_CONFLICT" }); }
        catch (Exception ex) { return HandleError(ex); }
    }

    [HttpPost("{fingerprint}/approve")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<IActionResult> Approve(string fingerprint, [FromBody] ApprovePublisherRequest request, CancellationToken ct)
    {
        try
        {
            var actor = string.IsNullOrWhiteSpace(User.Identity?.Name) ? "authenticated-user" : User.Identity!.Name!;
            return Ok(await _publishers.ApproveAsync(fingerprint, request.ConfirmedFingerprint, actor, ct));
        }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message, errorCode = "PLUGIN_PUBLISHER_TRUST_CONFLICT" }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex) { return HandleError(ex); }
    }

    [HttpDelete("{fingerprint}")]
    [Authorize(Policy = "perm:plugins.manage")]
    public async Task<IActionResult> Withdraw(string fingerprint, CancellationToken ct)
    {
        try
        {
            var actor = string.IsNullOrWhiteSpace(User.Identity?.Name) ? "authenticated-user" : User.Identity!.Name!;
            return Ok(await _publishers.WithdrawAsync(fingerprint, actor, ct));
        }
        catch (KeyNotFoundException) { return NotFound(); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message, errorCode = "PLUGIN_PUBLISHER_TRUST_CONFLICT" }); }
        catch (ArgumentException ex) { return BadRequest(new { error = ex.Message }); }
        catch (Exception ex) { return HandleError(ex); }
    }
}

public sealed record ApprovePublisherRequest(string ConfirmedFingerprint);
