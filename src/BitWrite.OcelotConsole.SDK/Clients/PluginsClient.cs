using System.Text.Json;
using BitWrite.OcelotConsole.SDK.Models.Requests;
using BitWrite.OcelotConsole.SDK.Models.Responses;

namespace BitWrite.OcelotConsole.SDK.Clients;

public interface IPluginsClient
{
    Task<PluginCatalogResponse> GetCatalogAsync(
        int page = 1,
        int pageSize = 20,
        string? state = null,
        bool? registered = null,
        CancellationToken cancellationToken = default);

    Task<PluginCatalogEntryResponse> GetCatalogEntryAsync(
        string pluginId,
        CancellationToken cancellationToken = default);

    Task<PluginRegistrationListResponse> GetRegistrationsAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default);

    Task<PluginRegistrationResponse> GetRegistrationAsync(
        string pluginId,
        CancellationToken cancellationToken = default);

    Task<PluginRegistrationResponse> RegisterPluginAsync(
        string pluginId,
        CancellationToken cancellationToken = default);

    Task<PluginRegistrationResponse> ReplacePluginRegistrationAsync(
        string pluginId,
        long expectedIncarnation,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task UnregisterPluginAsync(
        string pluginId,
        long expectedIncarnation,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> SetGlobalActivationAsync(
        string pluginId,
        string activation,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> RemoveGlobalActivationAsync(
        string pluginId,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> SetGatewayActivationAsync(
        string pluginId,
        string activation,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> RemoveGatewayActivationAsync(
        string pluginId,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> SetGatewayConfigurationAsync(
        string pluginId,
        JsonElement? configuration,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> RemoveGatewayConfigurationAsync(
        string pluginId,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> SetGatewayOrderAsync(
        List<string> pluginIds,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<PluginSettingsResponse> SetServiceRouteOrderAsync(
        List<string> pluginIds,
        long expectedRevision,
        CancellationToken cancellationToken = default);

    Task<List<PluginBindingResponse>> GetServiceBindingsAsync(
        string serviceId,
        CancellationToken cancellationToken = default);

    Task<List<PluginBindingResponse>> SetServiceBindingAsync(
        string serviceId,
        string pluginId,
        PluginBindingRequest request,
        CancellationToken cancellationToken = default);

    Task<List<PluginBindingResponse>> RemoveServiceBindingAsync(
        string serviceId,
        string pluginId,
        CancellationToken cancellationToken = default);

    Task<List<PluginBindingResponse>> GetRouteBindingsAsync(
        string routeId,
        CancellationToken cancellationToken = default);

    Task<List<PluginBindingResponse>> SetRouteBindingAsync(
        string routeId,
        string pluginId,
        PluginBindingRequest request,
        CancellationToken cancellationToken = default);

    Task<List<PluginBindingResponse>> RemoveRouteBindingAsync(
        string routeId,
        string pluginId,
        CancellationToken cancellationToken = default);

    Task<PluginObservationsResponse> GetPluginObservationsAsync(
        string pluginId,
        CancellationToken cancellationToken = default);

    Task<GatewayPluginObservationsResponse> GetGatewayPluginObservationsAsync(
        string gatewayId,
        CancellationToken cancellationToken = default);
}

public class PluginsClient : IPluginsClient
{
    private readonly OcelotConsoleClient _client;

    public PluginsClient(OcelotConsoleClient client)
    {
        _client = client;
    }

    public Task<PluginCatalogResponse> GetCatalogAsync(
        int page = 1,
        int pageSize = 20,
        string? state = null,
        bool? registered = null,
        CancellationToken cancellationToken = default)
    {
        var query = $"page={page}&pageSize={pageSize}";
        if (!string.IsNullOrWhiteSpace(state))
            query += $"&state={Uri.EscapeDataString(state)}";
        if (registered is { } value)
            query += $"&registered={value.ToString().ToLowerInvariant()}";

        return _client.GetAsync<PluginCatalogResponse>(
            $"api/v1/plugin-catalog?{query}", cancellationToken);
    }

    public Task<PluginCatalogEntryResponse> GetCatalogEntryAsync(
        string pluginId,
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<PluginCatalogEntryResponse>(
            $"api/v1/plugin-catalog/{Uri.EscapeDataString(pluginId)}", cancellationToken);

    public Task<PluginRegistrationListResponse> GetRegistrationsAsync(
        int page = 1,
        int pageSize = 20,
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<PluginRegistrationListResponse>(
            $"api/v1/plugin-registrations?page={page}&pageSize={pageSize}", cancellationToken);

    public Task<PluginRegistrationResponse> GetRegistrationAsync(
        string pluginId,
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<PluginRegistrationResponse>(
            $"api/v1/plugin-registrations/{Uri.EscapeDataString(pluginId)}", cancellationToken);

    public Task<PluginRegistrationResponse> RegisterPluginAsync(
        string pluginId,
        CancellationToken cancellationToken = default) =>
        _client.PostAsync<PluginRegistrationResponse, RegisterPluginRequest>(
            "api/v1/plugin-registrations",
            new RegisterPluginRequest(pluginId),
            cancellationToken);

    public Task<PluginRegistrationResponse> ReplacePluginRegistrationAsync(
        string pluginId,
        long expectedIncarnation,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        _client.PutAsync<PluginRegistrationResponse, ReplacePluginRegistrationRequest>(
            $"api/v1/plugin-registrations/{Uri.EscapeDataString(pluginId)}",
            new ReplacePluginRegistrationRequest(pluginId),
            "If-Match",
            LifecycleEtag(expectedIncarnation, expectedRevision),
            cancellationToken);

    public Task UnregisterPluginAsync(
        string pluginId,
        long expectedIncarnation,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        _client.DeleteAsync(
            $"api/v1/plugin-registrations/{Uri.EscapeDataString(pluginId)}",
            "If-Match",
            LifecycleEtag(expectedIncarnation, expectedRevision),
            cancellationToken);

    public Task<PluginSettingsResponse> GetSettingsAsync(
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<PluginSettingsResponse>("api/v1/plugin-settings", cancellationToken);

    public Task<PluginSettingsResponse> SetGlobalActivationAsync(
        string pluginId,
        string activation,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        SetActivationAsync("global", pluginId, activation, expectedRevision, cancellationToken);

    public Task<PluginSettingsResponse> RemoveGlobalActivationAsync(
        string pluginId,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        RemoveActivationAsync("global", pluginId, expectedRevision, cancellationToken);

    public Task<PluginSettingsResponse> SetGatewayActivationAsync(
        string pluginId,
        string activation,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        SetActivationAsync("gateway", pluginId, activation, expectedRevision, cancellationToken);

    public Task<PluginSettingsResponse> RemoveGatewayActivationAsync(
        string pluginId,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        RemoveActivationAsync("gateway", pluginId, expectedRevision, cancellationToken);

    public Task<PluginSettingsResponse> SetGatewayConfigurationAsync(
        string pluginId,
        JsonElement? configuration,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        _client.PutAsync<PluginSettingsResponse, GatewayPluginConfigurationRequest>(
            $"api/v1/plugin-settings/configuration/gateway/{Uri.EscapeDataString(pluginId)}",
            new GatewayPluginConfigurationRequest(configuration),
            "If-Match",
            RevisionEtag(expectedRevision),
            cancellationToken);

    public Task<PluginSettingsResponse> RemoveGatewayConfigurationAsync(
        string pluginId,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        _client.DeleteAsync<PluginSettingsResponse>(
            $"api/v1/plugin-settings/configuration/gateway/{Uri.EscapeDataString(pluginId)}",
            "If-Match",
            RevisionEtag(expectedRevision),
            cancellationToken);

    public Task<PluginSettingsResponse> SetGatewayOrderAsync(
        List<string> pluginIds,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        _client.PutAsync<PluginSettingsResponse, PluginOrderRequest>(
            "api/v1/plugin-settings/order/gateway",
            new PluginOrderRequest(pluginIds),
            "If-Match",
            RevisionEtag(expectedRevision),
            cancellationToken);

    public Task<PluginSettingsResponse> SetServiceRouteOrderAsync(
        List<string> pluginIds,
        long expectedRevision,
        CancellationToken cancellationToken = default) =>
        _client.PutAsync<PluginSettingsResponse, PluginOrderRequest>(
            "api/v1/plugin-settings/order/service-route",
            new PluginOrderRequest(pluginIds),
            "If-Match",
            RevisionEtag(expectedRevision),
            cancellationToken);

    public Task<List<PluginBindingResponse>> GetServiceBindingsAsync(
        string serviceId,
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<List<PluginBindingResponse>>(
            $"api/v1/services/{Uri.EscapeDataString(serviceId)}/plugins", cancellationToken);

    public Task<List<PluginBindingResponse>> SetServiceBindingAsync(
        string serviceId,
        string pluginId,
        PluginBindingRequest request,
        CancellationToken cancellationToken = default) =>
        _client.PutAsync<List<PluginBindingResponse>, PluginBindingRequest>(
            $"api/v1/services/{Uri.EscapeDataString(serviceId)}/plugins/{Uri.EscapeDataString(pluginId)}",
            request,
            cancellationToken);

    public Task<List<PluginBindingResponse>> RemoveServiceBindingAsync(
        string serviceId,
        string pluginId,
        CancellationToken cancellationToken = default) =>
        _client.DeleteAsync<List<PluginBindingResponse>>(
            $"api/v1/services/{Uri.EscapeDataString(serviceId)}/plugins/{Uri.EscapeDataString(pluginId)}",
            cancellationToken);

    public Task<List<PluginBindingResponse>> GetRouteBindingsAsync(
        string routeId,
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<List<PluginBindingResponse>>(
            $"api/v1/routes/{Uri.EscapeDataString(routeId)}/plugins", cancellationToken);

    public Task<List<PluginBindingResponse>> SetRouteBindingAsync(
        string routeId,
        string pluginId,
        PluginBindingRequest request,
        CancellationToken cancellationToken = default) =>
        _client.PutAsync<List<PluginBindingResponse>, PluginBindingRequest>(
            $"api/v1/routes/{Uri.EscapeDataString(routeId)}/plugins/{Uri.EscapeDataString(pluginId)}",
            request,
            cancellationToken);

    public Task<List<PluginBindingResponse>> RemoveRouteBindingAsync(
        string routeId,
        string pluginId,
        CancellationToken cancellationToken = default) =>
        _client.DeleteAsync<List<PluginBindingResponse>>(
            $"api/v1/routes/{Uri.EscapeDataString(routeId)}/plugins/{Uri.EscapeDataString(pluginId)}",
            cancellationToken);

    public Task<PluginObservationsResponse> GetPluginObservationsAsync(
        string pluginId,
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<PluginObservationsResponse>(
            $"api/v1/plugin-observations?pluginId={Uri.EscapeDataString(pluginId)}",
            cancellationToken);

    public Task<GatewayPluginObservationsResponse> GetGatewayPluginObservationsAsync(
        string gatewayId,
        CancellationToken cancellationToken = default) =>
        _client.GetAsync<GatewayPluginObservationsResponse>(
            $"api/v1/gateways/{Uri.EscapeDataString(gatewayId)}/plugin-observations",
            cancellationToken);

    private Task<PluginSettingsResponse> SetActivationAsync(
        string scope,
        string pluginId,
        string activation,
        long expectedRevision,
        CancellationToken cancellationToken) =>
        _client.PutAsync<PluginSettingsResponse, ActivationRequest>(
            $"api/v1/plugin-settings/activation/{scope}/{Uri.EscapeDataString(pluginId)}",
            new ActivationRequest(activation),
            "If-Match",
            RevisionEtag(expectedRevision),
            cancellationToken);

    private Task<PluginSettingsResponse> RemoveActivationAsync(
        string scope,
        string pluginId,
        long expectedRevision,
        CancellationToken cancellationToken) =>
        _client.DeleteAsync<PluginSettingsResponse>(
            $"api/v1/plugin-settings/activation/{scope}/{Uri.EscapeDataString(pluginId)}",
            "If-Match",
            RevisionEtag(expectedRevision),
            cancellationToken);

    private static string LifecycleEtag(long incarnation, long revision) =>
        $"\"inc-{incarnation}:rev-{revision}\"";

    private static string RevisionEtag(long revision) => $"\"rev-{revision}\"";
}
