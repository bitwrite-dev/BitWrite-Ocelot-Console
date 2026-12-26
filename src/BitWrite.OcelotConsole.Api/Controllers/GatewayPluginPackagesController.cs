using System.Globalization;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Infrastructure.Plugins.Trust;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BitWrite.OcelotConsole.Api.Controllers;

/// <summary>
/// Serves exact immutable Plugin package bytes to an authenticated Gateway session.
/// </summary>
/// <remarks>
/// This endpoint deliberately uses the existing Gateway Runtime Session rather than
/// a user JWT. A package can be downloaded only by the active, unexpired session of
/// the provisioned Gateway Node in the request Environment.
/// </remarks>
[ApiController]
[Route("api/v1/gateways/{gatewayId}/plugin-packages")]
[AllowAnonymous]
public sealed class GatewayPluginPackagesController : BaseApiController
{
    private readonly PluginPackageStore _packages;
    private readonly IGatewaySessionRepository _sessions;
    private readonly IEnvironmentContext _environment;
    private readonly PluginPublisherTrustStore _publishers;

    public GatewayPluginPackagesController(
        PluginPackageStore packages,
        IGatewaySessionRepository sessions,
        IEnvironmentContext environment,
        PluginPublisherTrustStore publishers)
    {
        _packages = packages;
        _sessions = sessions;
        _environment = environment;
        _publishers = publishers;
    }

    /// <summary>
    /// Downloads the exact package locked by a Snapshot.
    /// </summary>
    [HttpGet("{pluginId}/{packageVersion}/{contentDigest}")]
    [RequestSizeLimit(105 * 1024 * 1024)]
    public async Task<IActionResult> Download(
        string gatewayId,
        string pluginId,
        string packageVersion,
        string contentDigest,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(gatewayId, out var gatewayGuid) || gatewayGuid == Guid.Empty ||
            string.IsNullOrWhiteSpace(pluginId) ||
            string.IsNullOrWhiteSpace(packageVersion) ||
            !IsSha256Digest(contentDigest))
        {
            return BadRequest(new { error = "A valid Gateway, Plugin, package version, and SHA-256 digest are required." });
        }

        if (!await IsActiveSessionAsync(GatewayId.From(gatewayGuid.ToString()), cancellationToken))
        {
            return Unauthorized(new { error = "An active Gateway Runtime Session is required." });
        }

        try
        {
            var matches = await _packages.ListAsync(
                pluginId,
                packageVersion,
                NormalizeDigest(contentDigest),
                cancellationToken);

            if (matches.Count == 0)
            {
                return NotFound();
            }

            if (matches.Count != 1)
            {
                return Conflict(new { error = "The Plugin package identity is ambiguous in the internal repository." });
            }

            var package = matches[0];
            var path = await _packages.GetContentPathAsync(
                package.PackageId,
                package.PackageVersion,
                cancellationToken);
            if (path is null)
            {
                return NotFound();
            }

            Response.Headers.ETag = "\"" + package.ContentDigest + "\"";
            Response.Headers.CacheControl = "private, no-store";
            return PhysicalFile(
                path,
                "application/octet-stream",
                $"{package.PackageId}.{package.PackageVersion}.nupkg",
                enableRangeProcessing: false);
        }
        catch (FileNotFoundException)
        {
            return NotFound();
        }
        catch (InvalidDataException exception)
        {
            return Conflict(new { error = exception.Message, errorCode = "PLUGIN_PACKAGE_CONTENT_INVALID" });
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    /// <summary>
    /// Returns the Control Plane's currently trusted publisher fingerprints to an active Gateway session.
    /// </summary>
    [HttpGet("trusted-publishers")]
    public async Task<ActionResult<IReadOnlyList<string>>> GetTrustedPublisherFingerprints(
        string gatewayId,
        CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(gatewayId, out var gatewayGuid) || gatewayGuid == Guid.Empty)
        {
            return BadRequest(new { error = "A valid Gateway identity is required." });
        }

        if (!await IsActiveSessionAsync(GatewayId.From(gatewayGuid.ToString()), cancellationToken))
        {
            return Unauthorized(new { error = "An active Gateway Runtime Session is required." });
        }

        try
        {
            return Ok(await _publishers.GetTrustedFingerprintsAsync(cancellationToken));
        }
        catch (Exception exception)
        {
            return HandleError(exception);
        }
    }

    private async Task<bool> IsActiveSessionAsync(
        GatewayId gatewayId,
        CancellationToken cancellationToken)
    {
        var sessionId = Request.Headers["X-Gateway-Session-Id"].FirstOrDefault();
        var sessionTokenText = Request.Headers["X-Gateway-Session-Token"].FirstOrDefault();
        var generationText = Request.Headers["X-Gateway-Registration-Generation"].FirstOrDefault();

        if (string.IsNullOrWhiteSpace(sessionId) ||
            !long.TryParse(sessionTokenText, NumberStyles.None, CultureInfo.InvariantCulture, out var sessionToken) ||
            sessionToken <= 0 ||
            !long.TryParse(generationText, NumberStyles.None, CultureInfo.InvariantCulture, out var generation) ||
            generation <= 0)
        {
            return false;
        }

        var state = await _sessions.GetAsync(gatewayId, _environment.Current, cancellationToken);
        return state is not null &&
               state.ProtocolMode == GatewayProtocolMode.SessionAware &&
               state.RegistrationGeneration == generation &&
               state.SessionToken == sessionToken &&
               string.Equals(state.ActiveSessionId, sessionId, StringComparison.Ordinal) &&
               state.LeaseExpiresAtUtc is { } expiry &&
               expiry > DateTimeOffset.UtcNow;
    }

    private static bool IsSha256Digest(string digest)
    {
        var normalized = NormalizeDigest(digest);
        return normalized.Length == 64 && normalized.All(Uri.IsHexDigit);
    }

    private static string NormalizeDigest(string digest) =>
        digest.Replace(":", string.Empty, StringComparison.Ordinal)
            .Replace("-", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
}
