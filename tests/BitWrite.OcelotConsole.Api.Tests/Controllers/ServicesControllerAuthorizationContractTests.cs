using System.Reflection;
using BitWrite.OcelotConsole.Api.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

/// <summary>
/// The service endpoints must require the permissions they act under.
/// </summary>
/// <remarks>
/// Create, update and delete carried no <c>[Authorize]</c> at all, while the read
/// endpoints required <c>perm:services.read</c>. With no fallback policy configured
/// that left every mutation reachable without a permission check.
/// </remarks>
public class ServicesControllerAuthorizationContractTests
{
    [Theory]
    [InlineData(nameof(ServicesController.GetServices), "perm:services.read")]
    [InlineData(nameof(ServicesController.GetService), "perm:services.read")]
    [InlineData(nameof(ServicesController.GetServiceRoutes), "perm:services.read")]
    [InlineData(nameof(ServicesController.CreateService), "perm:services.manage")]
    [InlineData(nameof(ServicesController.UpdateService), "perm:services.manage")]
    [InlineData(nameof(ServicesController.DeleteService), "perm:services.manage")]
    public void ServicesController_Endpoints_HaveExpectedPermissionPolicy(string methodName, string policy)
    {
        var method = typeof(ServicesController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Single(m => m.Name == methodName);

        method.GetCustomAttributes<AllowAnonymousAttribute>().Should().BeEmpty();
        method.GetCustomAttributes<AuthorizeAttribute>()
            .Select(a => a.Policy)
            .Should().Contain(policy);
    }

    [Fact]
    public void ServicesController_HasNoAnonymousEndpoints()
    {
        typeof(ServicesController)
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .SelectMany(m => m.GetCustomAttributes<AllowAnonymousAttribute>())
            .Should().BeEmpty();
    }
}
