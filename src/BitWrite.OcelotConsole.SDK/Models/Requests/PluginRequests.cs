using System.Text.Json;

namespace BitWrite.OcelotConsole.SDK.Models.Requests;

public record RegisterPluginRequest(string PluginId);

public record ReplacePluginRegistrationRequest(string PluginId);

public record ActivationRequest(string Activation);

public record GatewayPluginConfigurationRequest(JsonElement? Configuration);

public record PluginOrderRequest(List<string> PluginIds);

public record PluginBindingRequest(
    bool Required = true,
    string? Configuration = null,
    string Activation = "Inherit");
