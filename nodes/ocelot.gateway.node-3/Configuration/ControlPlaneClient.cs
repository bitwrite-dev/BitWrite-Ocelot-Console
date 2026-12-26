using System.Net.Http.Json;
using System.Text.Json;

namespace ocelot.gateway.node3.Configuration;

/// <summary>
/// The two calls a node makes to the control plane: register itself, and report
/// that it is still here.
/// </summary>
/// <remarks>
/// An interface rather than an <see cref="HttpClient"/> used directly, so a test can
/// host the registrar against a fake and assert on what the node would send — the
/// same reason the configuration subscriber takes a writer it can be handed.
/// </remarks>
public interface IControlPlaneClient
{
    /// <summary>
    /// Registers the node, and returns the gateway id the control plane assigned it.
    /// </summary>
    Task<string> RegisterAsync(
        string nodeName,
        string? description,
        string gatewayId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Finds an existing gateway by name, or null if none exists.
    /// Used so a restarting node reuses its existing registration instead of
    /// minting a new gateway id every time Redis is flushed.
    /// </summary>
    Task<string?> FindGatewayByNameAsync(
        string nodeName,
        CancellationToken cancellationToken);

    /// <summary>Acquires a Runtime Session for this process startup.</summary>
    Task<GatewaySessionCredentials> AcquireSessionAsync(
        string gatewayId,
        long registrationGeneration,
        string nonce,
        string sessionId,
        string bootstrapSecret,
        CancellationToken cancellationToken);

    /// <summary>Downloads exact immutable Plugin package bytes using the active Gateway session.</summary>
    Task<byte[]> DownloadPluginPackageAsync(
        string gatewayId,
        string pluginId,
        string packageVersion,
        string contentDigest,
        GatewaySessionCredentials session,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("Plugin package download is not implemented by this Control Plane client.");

    /// <summary>Gets trusted publisher fingerprints for the active Gateway session.</summary>
    Task<IReadOnlyList<string>> GetTrustedPublisherFingerprintsAsync(
        string gatewayId,
        GatewaySessionCredentials session,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException("Trusted publisher retrieval is not implemented by this Control Plane client.");

    /// <summary>Reports status with session credentials.</summary>
    Task ReportSessionStatusAsync(
        string gatewayId,
        string status,
        GatewaySessionCredentials session,
        GatewayInventoryWire? inventory,
        CancellationToken cancellationToken);
}

/// <summary>
/// Inventory carried by a session-aware heartbeat. The JSON is the serialized
/// Stage 2 snapshot; metadata fields are carried separately for CP validation.
/// </summary>
/// <param name="Sequence">The per-session inventory sequence.</param>
/// <param name="CollectedAtUtc">The Gateway collection timestamp.</param>
/// <param name="Outcome">Complete, Partial, or Failed.</param>
/// <param name="Json">The serialized inventory snapshot.</param>
public sealed record GatewayInventoryWire(
    long Sequence,
    DateTimeOffset CollectedAtUtc,
    string Outcome,
    string Json);


/// <summary>
/// Session credentials held by one Gateway process. Never logged.
/// </summary>
/// <param name="SessionId">The active session identity.</param>
/// <param name="SessionToken">The fencing token.</param>
/// <param name="RegistrationGeneration">The registration generation.</param>
public sealed record GatewaySessionCredentials(
    string SessionId,
    long SessionToken,
    long RegistrationGeneration);


/// <summary>
/// The control plane's HTTP surface, as a node uses it.
/// </summary>
/// <remarks>
/// Every request names the environment the node serves, because that is what scopes a
/// gateway to one environment's data: a node registered without it would be listed
/// under whichever environment the control plane defaulted to, and could be published
/// to from another one. The name comes from the same setting the Redis keys use, so
/// neither can be right while the other is wrong.
/// </remarks>
public sealed class HttpControlPlaneClient : IControlPlaneClient
{
    private readonly HttpClient _http;
    private readonly PublishedEnvironment _environment;

    public HttpControlPlaneClient(HttpClient http, PublishedEnvironment environment)
    {
        _http = http;
        _environment = environment;
    }

    public async Task<string> RegisterAsync(
        string nodeName,
        string? description,
        string gatewayId,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "api/v1/gateways")
        {
            Content = JsonContent.Create(new
            {
                name = nodeName,
                description,
                gatewayId,
            }),
        };
        request.Headers.Add("X-Environment", _environment.KeySegment);

        var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);

        // The id is the only thing taken from the answer. The name was ours, and the
        // status and timestamps are the control plane's business — a node that echoed
        // any of them back would be asserting something it does not know.
        var id = document.RootElement.TryGetProperty("id", out var idElement)
            ? idElement.GetString()
            : null;

        if (string.IsNullOrWhiteSpace(id))
            throw new InvalidOperationException(
                "The control plane answered a registration without a gateway id.");

        if (!string.Equals(id, gatewayId, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                $"The control plane assigned Gateway {id}, not the configured logical Gateway {gatewayId}.");

        return id;
    }

    public async Task<string?> FindGatewayByNameAsync(
        string nodeName,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/v1/gateways");
        request.Headers.Add("X-Environment", _environment.KeySegment);

        var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);

        // The response is { gateways: [...], totalCount, page, pageSize }
        // Find the first gateway whose name matches nodeName.
        var root = document.RootElement;
        if (!root.TryGetProperty("gateways", out var gateways))
            return null;

        foreach (var gateway in gateways.EnumerateArray())
        {
            if (gateway.TryGetProperty("name", out var nameElement) &&
                string.Equals(nameElement.GetString(), nodeName, StringComparison.OrdinalIgnoreCase))
            {
                if (gateway.TryGetProperty("id", out var idElement))
                    return idElement.GetString();
                break;
            }
        }

        return null;
    }
    public async Task<GatewaySessionCredentials> AcquireSessionAsync(
        string gatewayId,
        long registrationGeneration,
        string nonce,
        string sessionId,
        string bootstrapSecret,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"api/v1/gateways/{Uri.EscapeDataString(gatewayId)}/sessions")
        {
            Content = JsonContent.Create(new
            {
                registrationGeneration,
                nonce,
                sessionId,
            }),
        };
        request.Headers.Add("X-Environment", _environment.KeySegment);
        request.Headers.Add("X-Gateway-Bootstrap-Secret", bootstrapSecret);

        var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();

        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        var root = document.RootElement;

        return new GatewaySessionCredentials(
            root.GetProperty("sessionId").GetString()!,
            root.GetProperty("sessionToken").GetInt64(),
            root.GetProperty("registrationGeneration").GetInt64());
    }

    public async Task<byte[]> DownloadPluginPackageAsync(
        string gatewayId,
        string pluginId,
        string packageVersion,
        string contentDigest,
        GatewaySessionCredentials session,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gatewayId);
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentDigest);
        ArgumentNullException.ThrowIfNull(session);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/v1/gateways/{Uri.EscapeDataString(gatewayId)}/plugin-packages/" +
            $"{Uri.EscapeDataString(pluginId)}/{Uri.EscapeDataString(packageVersion)}/" +
            Uri.EscapeDataString(contentDigest));
        request.Headers.Add("X-Environment", _environment.KeySegment);
        request.Headers.Add("X-Gateway-Session-Id", session.SessionId);
        request.Headers.Add("X-Gateway-Session-Token", session.SessionToken.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("X-Gateway-Registration-Generation", session.RegistrationGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture));

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        if (response.Content.Headers.ContentLength is > 100L * 1024 * 1024)
        {
            throw new InvalidDataException("Plugin package exceeds the 100 MB download limit.");
        }

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (true)
        {
            var read = await source.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            if (buffer.Length + read > 100L * 1024 * 1024)
            {
                throw new InvalidDataException("Plugin package exceeds the 100 MB download limit.");
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        if (buffer.Length == 0)
        {
            throw new InvalidDataException("Control Plane returned an empty Plugin package.");
        }

        return buffer.ToArray();
    }

    public async Task<IReadOnlyList<string>> GetTrustedPublisherFingerprintsAsync(
        string gatewayId,
        GatewaySessionCredentials session,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gatewayId);
        ArgumentNullException.ThrowIfNull(session);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"api/v1/gateways/{Uri.EscapeDataString(gatewayId)}/plugin-packages/trusted-publishers");
        request.Headers.Add("X-Environment", _environment.KeySegment);
        request.Headers.Add("X-Gateway-Session-Id", session.SessionId);
        request.Headers.Add("X-Gateway-Session-Token", session.SessionToken.ToString(System.Globalization.CultureInfo.InvariantCulture));
        request.Headers.Add("X-Gateway-Registration-Generation", session.RegistrationGeneration.ToString(System.Globalization.CultureInfo.InvariantCulture));

        using var response = await _http.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<string[]>(
            cancellationToken: cancellationToken).ConfigureAwait(false) ?? [];
    }

    public async Task ReportSessionStatusAsync(
        string gatewayId,
        string status,
        GatewaySessionCredentials session,
        GatewayInventoryWire? inventory,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Patch,
            $"api/v1/gateways/{Uri.EscapeDataString(gatewayId)}/status")
        {
            Content = JsonContent.Create(new
            {
                status,
                registrationGeneration = session.RegistrationGeneration,
                sessionId = session.SessionId,
                sessionToken = session.SessionToken,
                inventorySequence = inventory?.Sequence,
                inventoryCollectedAtUtc = inventory?.CollectedAtUtc,
                inventoryOutcome = inventory?.Outcome,
                inventory = inventory is null
                    ? (JsonElement?)null
                    : JsonDocument.Parse(inventory.Json).RootElement,
            }),
        };
        request.Headers.Add("X-Environment", _environment.KeySegment);

        using var response = await _http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

}
