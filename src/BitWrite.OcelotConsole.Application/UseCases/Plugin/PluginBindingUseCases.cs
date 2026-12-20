using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Plugin;
using BitWrite.OcelotConsole.Domain.Aggregates.Route;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Plugin.Abstractions;
using BitWrite.OcelotConsole.Plugin.Configuration;
using PluginId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PluginId;

namespace BitWrite.OcelotConsole.Application.UseCases.Plugin;

public sealed record PluginBindingResponse(
    string PluginId,
    bool Required,
    string? Configuration,
    string Activation);

public sealed record ListServicePluginBindingsQuery(ServiceId ServiceId);

public sealed record ListRoutePluginBindingsQuery(RouteId RouteId);

public sealed record SetServicePluginBindingCommand(
    ServiceId ServiceId,
    PluginId PluginId,
    bool Required,
    string? Configuration,
    PluginActivation Activation);

public sealed record SetRoutePluginBindingCommand(
    RouteId RouteId,
    PluginId PluginId,
    bool Required,
    string? Configuration,
    PluginActivation Activation);

public sealed record RemoveServicePluginBindingCommand(ServiceId ServiceId, PluginId PluginId);

public sealed record RemoveRoutePluginBindingCommand(RouteId RouteId, PluginId PluginId);

public sealed class ServicePluginBindingCommandHandler
{
    private readonly IServiceRepository _services;
    private readonly IPluginRepository _plugins;
    private readonly IConfigurationPluginCatalog _catalog;

    public ServicePluginBindingCommandHandler(
        IServiceRepository services,
        IPluginRepository plugins,
        IConfigurationPluginCatalog catalog)
    {
        _services = services;
        _plugins = plugins;
        _catalog = catalog;
    }

    public async Task<IReadOnlyList<PluginBindingResponse>> HandleAsync(
        ListServicePluginBindingsQuery query,
        CancellationToken cancellationToken = default)
    {
        var service = await _services.GetAsync(query.ServiceId, cancellationToken)
            ?? throw new DomainException(
                $"Service {query.ServiceId} was not found.",
                "SERVICE_NOT_FOUND");
        return service.PluginBindings.Select(Map).ToArray();
    }

    public async Task<IReadOnlyList<PluginBindingResponse>> HandleAsync(
        SetServicePluginBindingCommand command,
        CancellationToken cancellationToken = default)
    {
        var plugin = await _plugins.GetAsync(command.PluginId, cancellationToken)
            ?? throw new DomainException(
                $"Plugin '{command.PluginId.Value}' is not registered.",
                "PLUGIN_NOT_REGISTERED");
        if (plugin.Metadata.Group != PluginRegistrationGroup.ServiceRoute)
        {
            throw new DomainException(
                $"Plugin '{command.PluginId.Value}' is not a ServiceRoute Plugin.",
                "PLUGIN_BINDING_GROUP_INVALID");
        }

        var schema = _catalog.Find(plugin.Id.Value)?.GetSchema(ConfigurationScope.Service);
        ValidateConfiguration(schema, command.Configuration, ConfigurationScope.Service, plugin.Id);

        var service = await _services.GetAsync(command.ServiceId, cancellationToken)
            ?? throw new DomainException(
                $"Service {command.ServiceId} was not found.",
                "SERVICE_NOT_FOUND");
        var bindings = service.PluginBindings.ToList();
        bindings.RemoveAll(binding => binding.PluginId == command.PluginId);
        bindings.Add(new PluginBinding(
            command.PluginId,
            command.Required,
            command.Configuration,
            command.Activation));
        service.SetPluginBindings(bindings);
        await _services.UpdateAsync(service, cancellationToken);
        return service.PluginBindings.Select(Map).ToArray();
    }

    public async Task<IReadOnlyList<PluginBindingResponse>> HandleAsync(
        RemoveServicePluginBindingCommand command,
        CancellationToken cancellationToken = default)
    {
        var service = await _services.GetAsync(command.ServiceId, cancellationToken)
            ?? throw new DomainException(
                $"Service {command.ServiceId} was not found.",
                "SERVICE_NOT_FOUND");
        service.SetPluginBindings(service.PluginBindings
            .Where(binding => binding.PluginId != command.PluginId)
            .ToArray());
        await _services.UpdateAsync(service, cancellationToken);
        return service.PluginBindings.Select(Map).ToArray();
    }

    private static void ValidateConfiguration(
        ConfigurationSchema? schema,
        string? configuration,
        ConfigurationScope scope,
        PluginId pluginId)
    {
        if (string.IsNullOrWhiteSpace(configuration))
            return;
        if (schema is null)
        {
            throw new DomainException(
                $"Configuration schema for '{pluginId.Value}' is unavailable at scope {scope}.",
                "PLUGIN_CONFIGURATION_SCHEMA_UNAVAILABLE");
        }

        if (!ConfigurationDocument.TryFromJson(configuration, out var document, out var error))
        {
            throw new DomainException(
                $"Plugin configuration is not valid JSON: {error}",
                "PLUGIN_CONFIGURATION_INVALID");
        }

        var validation = ConfigurationSchemaValidator.ValidateConfiguration(
            schema,
            document,
            scope,
            BitWrite.OcelotConsole.Plugin.Abstractions.PluginId.Create(pluginId.Value));
        if (!validation.IsValid)
        {
            throw new DomainException(
                string.Join("; ", validation.Diagnostics.Select(d => $"{d.Code}: {d.Message}")),
                "PLUGIN_CONFIGURATION_INVALID");
        }
    }

    private static PluginBindingResponse Map(PluginBinding binding) =>
        new(
            binding.PluginId.Value,
            binding.Required,
            binding.Configuration,
            binding.Activation.ToString());
}

public sealed class RoutePluginBindingCommandHandler
{
    private readonly IRouteRepository _routes;
    private readonly IPluginRepository _plugins;
    private readonly IConfigurationPluginCatalog _catalog;

    public RoutePluginBindingCommandHandler(
        IRouteRepository routes,
        IPluginRepository plugins,
        IConfigurationPluginCatalog catalog)
    {
        _routes = routes;
        _plugins = plugins;
        _catalog = catalog;
    }

    public async Task<IReadOnlyList<PluginBindingResponse>> HandleAsync(
        ListRoutePluginBindingsQuery query,
        CancellationToken cancellationToken = default)
    {
        var route = await _routes.GetAsync(query.RouteId, cancellationToken)
            ?? throw new DomainException(
                $"Route {query.RouteId} was not found.",
                "ROUTE_NOT_FOUND");
        return route.PluginBindings.Select(Map).ToArray();
    }

    public async Task<IReadOnlyList<PluginBindingResponse>> HandleAsync(
        SetRoutePluginBindingCommand command,
        CancellationToken cancellationToken = default)
    {
        var plugin = await _plugins.GetAsync(command.PluginId, cancellationToken)
            ?? throw new DomainException(
                $"Plugin '{command.PluginId.Value}' is not registered.",
                "PLUGIN_NOT_REGISTERED");
        if (plugin.Metadata.Group != PluginRegistrationGroup.ServiceRoute)
        {
            throw new DomainException(
                $"Plugin '{command.PluginId.Value}' is not a ServiceRoute Plugin.",
                "PLUGIN_BINDING_GROUP_INVALID");
        }

        var schema = _catalog.Find(plugin.Id.Value)?.GetSchema(ConfigurationScope.Route);
        if (!string.IsNullOrWhiteSpace(command.Configuration))
        {
            if (schema is null)
            {
                throw new DomainException(
                    $"Configuration schema for '{plugin.Id.Value}' is unavailable at Route scope.",
                    "PLUGIN_CONFIGURATION_SCHEMA_UNAVAILABLE");
            }

            if (!ConfigurationDocument.TryFromJson(command.Configuration, out var document, out var error))
            {
                throw new DomainException(
                    $"Plugin configuration is not valid JSON: {error}",
                    "PLUGIN_CONFIGURATION_INVALID");
            }

            var validation = ConfigurationSchemaValidator.ValidateConfiguration(
                schema,
                document,
                ConfigurationScope.Route,
                BitWrite.OcelotConsole.Plugin.Abstractions.PluginId.Create(plugin.Id.Value));
            if (!validation.IsValid)
            {
                throw new DomainException(
                    string.Join("; ", validation.Diagnostics.Select(d => $"{d.Code}: {d.Message}")),
                    "PLUGIN_CONFIGURATION_INVALID");
            }
        }

        var route = await _routes.GetAsync(command.RouteId, cancellationToken)
            ?? throw new DomainException(
                $"Route {command.RouteId} was not found.",
                "ROUTE_NOT_FOUND");
        var bindings = route.PluginBindings.ToList();
        bindings.RemoveAll(binding => binding.PluginId == command.PluginId);
        bindings.Add(new PluginBinding(
            command.PluginId,
            command.Required,
            command.Configuration,
            command.Activation));
        route.SetPluginBindings(bindings);
        await _routes.UpdateAsync(route, cancellationToken);
        return route.PluginBindings.Select(Map).ToArray();
    }

    public async Task<IReadOnlyList<PluginBindingResponse>> HandleAsync(
        RemoveRoutePluginBindingCommand command,
        CancellationToken cancellationToken = default)
    {
        var route = await _routes.GetAsync(command.RouteId, cancellationToken)
            ?? throw new DomainException(
                $"Route {command.RouteId} was not found.",
                "ROUTE_NOT_FOUND");
        route.SetPluginBindings(route.PluginBindings
            .Where(binding => binding.PluginId != command.PluginId)
            .ToArray());
        await _routes.UpdateAsync(route, cancellationToken);
        return route.PluginBindings.Select(Map).ToArray();
    }

    private static PluginBindingResponse Map(PluginBinding binding) =>
        new(
            binding.PluginId.Value,
            binding.Required,
            binding.Configuration,
            binding.Activation.ToString());
}
