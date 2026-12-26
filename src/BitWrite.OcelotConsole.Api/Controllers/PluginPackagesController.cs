using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

[ApiController]
[Route("api/v1/plugin-packages")]
[Authorize]
public sealed class PluginPackagesController : BaseApiController
{
    private readonly PluginPackageStore _packages;
    private readonly PluginPublisherTrustStore _publishers;

    public PluginPackagesController(PluginPackageStore packages, PluginPublisherTrustStore publishers)
    {
        _packages = packages;
        _publishers = publishers;
    }

    [HttpGet]
    [Authorize(Policy = "perm:plugins.read")]
    public async Task<ActionResult<IReadOnlyList<PluginPackageMetadata>>> List(
        [FromQuery] string? pluginId,
        [FromQuery] string? packageVersion,
        [FromQuery] string? digest,
        CancellationToken ct)
    {
        try { return Ok(await _packages.ListAsync(pluginId, packageVersion, digest, ct)); }
        catch (Exception ex) { return HandleError(ex); }
    }

    [HttpGet("{packageId}/{packageVersion}")]
    [Authorize(Policy = "perm:plugins.read")]
    public async Task<ActionResult<PluginPackageMetadata>> Get(string packageId, string packageVersion, CancellationToken ct)
    {
        try
        {
            var item = await _packages.GetAsync(packageId, packageVersion, ct);
            return item is null ? NotFound() : Ok(item);
        }
        catch (Exception ex) { return HandleError(ex); }
    }

    [HttpGet("{packageId}/{packageVersion}/content")]
    [Authorize(Policy = "perm:plugins.read")]
    public async Task<IActionResult> Download(string packageId, string packageVersion, CancellationToken ct)
    {
        try
        {
            var item = await _packages.GetAsync(packageId, packageVersion, ct);
            if (item is null) return NotFound();
            var path = await _packages.GetContentPathAsync(packageId, packageVersion, ct);
            if (path is null) return NotFound();
            Response.Headers.ETag = "\"sha256-" + item.ContentDigest + "\"";
            return PhysicalFile(path, "application/octet-stream", $"{item.PackageId}.{item.PackageVersion}.nupkg");
        }
        catch (Exception ex) { return HandleError(ex); }
    }

    [HttpPost]
    [Authorize(Policy = "perm:plugins.manage")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(105 * 1024 * 1024)]
    public async Task<ActionResult<PluginPackageMetadata>> Import([FromForm] IFormFile package, CancellationToken ct)
    {
        if (package is null || package.Length == 0)
            return BadRequest(new { error = "A non-empty .nupkg file is required." });
        if (!string.Equals(Path.GetExtension(package.FileName), ".nupkg", StringComparison.OrdinalIgnoreCase))
            return BadRequest(new { error = "Only NuGet .nupkg files can be imported." });
        if (package.Length > 100L * 1024 * 1024)
            return BadRequest(new { error = "The Plugin package cannot exceed 100 MB." });

        try
        {
            await using var stream = package.OpenReadStream();
            var trustedFingerprints = await _publishers.GetTrustedFingerprintsAsync(ct);
            await PublisherPackageSignatureVerifier.VerifyAsync(stream, trustedFingerprints, ct);
            stream.Position = 0;
            var actor = string.IsNullOrWhiteSpace(User.Identity?.Name) ? "authenticated-user" : User.Identity!.Name!;
            var item = await _packages.ImportAsync(stream, actor, ct);
            return CreatedAtAction(nameof(Get), new { packageId = item.PackageId, packageVersion = item.PackageVersion }, item);
        }
        catch (InvalidDataException ex) { return BadRequest(new { error = ex.Message, errorCode = "PLUGIN_PACKAGE_SIGNATURE_INVALID" }); }
        catch (InvalidOperationException ex) { return Conflict(new { error = ex.Message, errorCode = "PLUGIN_PACKAGE_CONFLICT" }); }
        catch (Exception ex) { return HandleError(ex); }
    }
}
