using System.Reflection;
using BitWrite.OcelotConsole.Api.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

public class PluginControllerContractTests
{
    [Theory]
    [InlineData(typeof(PluginCatalogController), nameof(PluginCatalogController.Get), "api/v1/plugin-catalog", "GET", "perm:plugins.read")]
    [InlineData(typeof(PluginCatalogController), nameof(PluginCatalogController.GetOne), "api/v1/plugin-catalog/{pluginId}", "GET", "perm:plugins.read")]
    [InlineData(typeof(PluginRegistrationsController), nameof(PluginRegistrationsController.Get), "api/v1/plugin-registrations", "GET", "perm:plugins.read")]
    [InlineData(typeof(PluginRegistrationsController), nameof(PluginRegistrationsController.GetOne), "api/v1/plugin-registrations/{pluginId}", "GET", "perm:plugins.read")]
    [InlineData(typeof(PluginRegistrationsController), nameof(PluginRegistrationsController.GetReferences), "api/v1/plugin-registrations/{pluginId}/references", "GET", "perm:plugins.read")]
    [InlineData(typeof(PluginRegistrationsController), nameof(PluginRegistrationsController.Register), "api/v1/plugin-registrations", "POST", "perm:plugins.manage")]
    [InlineData(typeof(PluginRegistrationsController), nameof(PluginRegistrationsController.Replace), "api/v1/plugin-registrations/{pluginId}", "PUT", "perm:plugins.manage")]
    [InlineData(typeof(PluginRegistrationsController), nameof(PluginRegistrationsController.Unregister), "api/v1/plugin-registrations/{pluginId}", "DELETE", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.Get), "api/v1/plugin-settings", "GET", "perm:plugins.read")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.SetGlobalActivation), "api/v1/plugin-settings/activation/global/{pluginId}", "PUT", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.RemoveGlobalActivation), "api/v1/plugin-settings/activation/global/{pluginId}", "DELETE", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.SetGatewayActivation), "api/v1/plugin-settings/activation/gateway/{pluginId}", "PUT", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.RemoveGatewayActivation), "api/v1/plugin-settings/activation/gateway/{pluginId}", "DELETE", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.SetGatewayConfiguration), "api/v1/plugin-settings/configuration/gateway/{pluginId}", "PUT", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.RemoveGatewayConfiguration), "api/v1/plugin-settings/configuration/gateway/{pluginId}", "DELETE", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.SetGatewayOrder), "api/v1/plugin-settings/order/gateway", "PUT", "perm:plugins.manage")]
    [InlineData(typeof(PluginSettingsController), nameof(PluginSettingsController.SetServiceRouteOrder), "api/v1/plugin-settings/order/service-route", "PUT", "perm:plugins.manage")]
    [InlineData(typeof(PluginBindingsController), nameof(PluginBindingsController.GetServiceBindings), "api/v1/services/{serviceId}/plugins", "GET", "perm:services.read")]
    [InlineData(typeof(PluginBindingsController), nameof(PluginBindingsController.SetServiceBinding), "api/v1/services/{serviceId}/plugins/{pluginId}", "PUT", "perm:services.manage")]
    [InlineData(typeof(PluginBindingsController), nameof(PluginBindingsController.RemoveServiceBinding), "api/v1/services/{serviceId}/plugins/{pluginId}", "DELETE", "perm:services.manage")]
    [InlineData(typeof(PluginBindingsController), nameof(PluginBindingsController.GetRouteBindings), "api/v1/routes/{routeId}/plugins", "GET", "perm:routes.read")]
    [InlineData(typeof(PluginBindingsController), nameof(PluginBindingsController.SetRouteBinding), "api/v1/routes/{routeId}/plugins/{pluginId}", "PUT", "perm:routes.manage")]
    [InlineData(typeof(PluginBindingsController), nameof(PluginBindingsController.RemoveRouteBinding), "api/v1/routes/{routeId}/plugins/{pluginId}", "DELETE", "perm:routes.manage")]
    [InlineData(typeof(PluginObservationsController), nameof(PluginObservationsController.GetByPlugin), "api/v1/plugin-observations", "GET", "perm:plugins.read")]
    [InlineData(typeof(PluginObservationsController), nameof(PluginObservationsController.GetByGateway), "api/v1/gateways/{gatewayId}/plugin-observations", "GET", "perm:plugins.read")]
    public void PluginRouteExposesExpectedMethodPathAndPolicy(
        Type controllerType,
        string methodName,
        string expectedPath,
        string expectedMethod,
        string expectedPolicy)
    {
        var method = controllerType.GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public);
        method.Should().NotBeNull();

        var controllerRoute = controllerType.GetCustomAttributes<RouteAttribute>()
            .Select(attribute => attribute.Template!)
            .Distinct(StringComparer.Ordinal)
            .Where(template => expectedPath.StartsWith(template, StringComparison.Ordinal))
            .OrderByDescending(template => template.Length)
            .First();
        var methodRoute = method!.GetCustomAttribute<HttpMethodAttribute>();
        methodRoute.Should().NotBeNull();
        var path = string.IsNullOrWhiteSpace(methodRoute!.Template)
            ? controllerRoute
            : $"{controllerRoute.TrimEnd('/')}/{methodRoute.Template}";

        path.Should().Be(expectedPath);
        methodRoute.HttpMethods.Single().Should().Be(expectedMethod);

        var authorize = method!.GetCustomAttribute<AuthorizeAttribute>()
            ?? controllerType.GetCustomAttribute<AuthorizeAttribute>();
        authorize.Should().NotBeNull();
        authorize!.Policy.Should().Be(expectedPolicy);
    }
}
