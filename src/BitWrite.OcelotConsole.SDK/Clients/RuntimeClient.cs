using System;
using System.Threading;
using System.Threading.Tasks;
using BitWrite.OcelotConsole.SDK.Models.Responses;

namespace BitWrite.OcelotConsole.SDK.Clients;

/// <summary>
/// Runtime status queries for Gateways.
/// </summary>
public interface IRuntimeClient
{
    Task<RuntimeGatewaysResponse> GetGatewaysAsync(CancellationToken cancellationToken = default);

    Task<RuntimeStatusResponse> GetGatewayAsync(
        string gatewayId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Default <see cref="IRuntimeClient"/> implementation.
/// </summary>
public sealed class RuntimeClient : IRuntimeClient
{
    private readonly OcelotConsoleClient _client;

    public RuntimeClient(OcelotConsoleClient client)
    {
        _client = client;
    }

    public async Task<RuntimeGatewaysResponse> GetGatewaysAsync(
        CancellationToken cancellationToken = default) =>
        await _client.GetAsync<RuntimeGatewaysResponse>(
            "api/v1/runtime/gateways",
            cancellationToken);

    public async Task<RuntimeStatusResponse> GetGatewayAsync(
        string gatewayId,
        CancellationToken cancellationToken = default) =>
        await _client.GetAsync<RuntimeStatusResponse>(
            $"api/v1/runtime/gateways/{Uri.EscapeDataString(gatewayId)}",
            cancellationToken);
}
