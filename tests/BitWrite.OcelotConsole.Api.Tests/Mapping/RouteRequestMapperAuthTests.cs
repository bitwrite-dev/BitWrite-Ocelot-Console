using BitWrite.OcelotConsole.Api.DTOs;
using BitWrite.OcelotConsole.Api.Mapping;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Api.Tests.Mapping;

/// <summary>
/// The request contract for authorization and transformations.
/// </summary>
/// <remarks>
/// The domain supported all of this from the start; it simply had no way in
/// through the API, so anything a user entered was discarded on save. See #466.
/// </remarks>
public class RouteRequestMapperAuthTests
{
    /// <summary>A minimal valid create request, optionally adjusted per test.</summary>
    private static CreateRouteRequest Request(
        AuthorizationOptionsRequest? authorization = null,
        AuthenticationOptionsRequest? authentication = null,
        TransformationsRequest? headers = null,
        TransformationsRequest? claims = null,
        TransformationsRequest? query = null,
        IReadOnlyList<PluginBindingRequest>? pluginBindings = null) =>
        new(
            "users-list",
            "GET",
            "/api/users",
            null,
            Guid.NewGuid().ToString(),
            new List<DownstreamTargetRequest> { new("localhost", 5001, "http", "/") },
            authentication,
            authorization,
            null,
            null,
            null,
            null,
            headers,
            claims,
            query,
            PluginBindings: pluginBindings);

    [Fact]
    public void ToCreateCommand_ShouldCarryAuthorization()
    {
        var request = Request(authorization: new AuthorizationOptionsRequest(
            new List<string> { "RequireAdmin" },
            new List<string> { "admin" },
            new Dictionary<string, string> { ["role"] = "admin" }));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeTrue();
        mapping.Value!.AuthorizationOptions.Should().NotBeNull();
        mapping.Value.AuthorizationOptions!.Policies.Should().ContainSingle("RequireAdmin");
        mapping.Value.AuthorizationOptions.Scopes.Should().ContainSingle("admin");
        mapping.Value.AuthorizationOptions.Requirements["role"].Should().Be("admin");
    }

    [Fact]
    public void ToCreateCommand_ShouldRejectAuthorizationPoliciesNotSupportedByOcelot20()
    {
        var request = Request(authorization: new AuthorizationOptionsRequest(
            new List<string> { "RequireAdmin" },
            null,
            null));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeFalse();
        mapping.Errors.Should().Contain(error =>
            error.Field == "authorizationOptions.policies" &&
            error.Code == "UNSUPPORTED_OCELOT_FEATURE");
    }

    [Fact]
    public void ToCreateCommand_ShouldRejectSeparateAuthorizationScopesNotSupportedByOcelot20()
    {
        var request = Request(authorization: new AuthorizationOptionsRequest(
            null,
            new List<string> { "admin" },
            null));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeFalse();
        mapping.Errors.Should().Contain(error =>
            error.Field == "authorizationOptions.scopes" &&
            error.Code == "UNSUPPORTED_OCELOT_FEATURE");
    }

    [Fact]
    public void ToCreateCommand_ShouldUseSelectedAuthenticationProviderKey()
    {
        var request = Request(authentication: new AuthenticationOptionsRequest(
            "CustomJwt",
            new List<string> { "orders.read" }));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeTrue();
        mapping.Value!.AuthenticationOptions!.Scheme.Should().Be("CustomJwt");
        mapping.Value.AuthenticationOptions.Properties["scopes"].Should().Be("orders.read");
    }

    [Fact]
    public void ToCreateCommand_ShouldLeaveAuthorizationNullWhenAbsent()
    {
        var mapping = RouteRequestMapper.ToCreateCommand(Request(), "tester");

        mapping.Success.Should().BeTrue();
        mapping.Value!.AuthorizationOptions.Should().BeNull();
    }

    [Fact]
    public void ToCreateCommand_ShouldCarryHeaderTransformations()
    {
        var request = Request(headers: new TransformationsRequest(
            new List<TransformEntryRequest> { new("X-Api-Key", "secret") },
            new List<string> { "X-Debug" },
            new List<TransformEntryRequest> { new("X-Trace", "$1") }));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Value!.HeaderOptions.Should().NotBeNull();
        mapping.Value.HeaderOptions!.Add.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { Key = "X-Api-Key", Value = "secret" });
        mapping.Value.HeaderOptions.Remove.Should().ContainSingle("X-Debug");
        mapping.Value.HeaderOptions.Transform.Should().ContainSingle()
            .Which.Should().BeEquivalentTo(new { Key = "X-Trace", Value = "$1" });
    }

    [Fact]
    public void ToCreateCommand_ShouldCarryClaimAndQueryTransformations()
    {
        var request = Request(
            claims: new TransformationsRequest(
                new List<TransformEntryRequest> { new("sub", "user-1") }, null, null),
            query: new TransformationsRequest(
                null,
                new List<string> { "debug" },
                new List<TransformEntryRequest> { new("apiKey", "$1") }));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Value!.ClaimOptions.Should().NotBeNull();
        mapping.Value.ClaimOptions!.Add.Should().ContainSingle();
        mapping.Value.QueryOptions.Should().NotBeNull();
        mapping.Value.QueryOptions!.Remove.Should().ContainSingle("debug");
    }

    [Fact]
    public void ToCreateCommand_ShouldReportABlankTransformKeyAgainstItsField()
    {
        var request = Request(headers: new TransformationsRequest(
            // The domain rejects a blank key, so the failure has to name the
            // block that caused it.
            new List<TransformEntryRequest> { new("  ", "value") }, null, null));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeFalse();
        mapping.Errors.Should().Contain(e => e.Field == "headerTransformations");
    }

    [Fact]
    public void ToReplaceCommand_ShouldCarryEveryNewBlock()
    {
        var id = RouteId.New();
        var request = new UpdateRouteRequest(
            Key: "users-list",
            Method: "GET",
            UpstreamPath: "/api/users",
            Host: null,
            ServiceId: Guid.NewGuid().ToString(),
            DownstreamTargets: new List<DownstreamTargetRequest> { new("localhost", 5001, "http", "/") },
            AuthenticationOptions: null,
            AuthorizationOptions: new AuthorizationOptionsRequest(null, null, new Dictionary<string, string> { ["role"] = "admin" }),
            RateLimitOptions: null,
            QoSOptions: null,
            CacheOptions: null,
            LoadBalancerOptions: null,
            HeaderTransformations: new TransformationsRequest(null, new List<string> { "X-Debug" }, null),
            ClaimTransformations: new TransformationsRequest(null, new List<string> { "stale" }, null),
            QueryTransformations: new TransformationsRequest(null, null, null));

        var mapping = RouteRequestMapper.ToReplaceCommand(request, id, "tester");

        mapping.Success.Should().BeTrue();
        mapping.Value!.AuthorizationOptions.Should().NotBeNull();
        mapping.Value.HeaderOptions.Should().NotBeNull();
        mapping.Value.ClaimOptions.Should().NotBeNull();
        // An all-null transformation block is still a configured block, so it is
        // kept rather than treated as absent.
        mapping.Value.QueryOptions.Should().NotBeNull();
    }

    [Fact]
    public void ToValidationInput_ShouldReportTheNewOcelotFeaturesInUse()
    {
        // The validator checks the capabilities a route actually uses, so a
        // draft with authorization has to declare it or the check is skipped.
        var request = Request(
            authorization: new AuthorizationOptionsRequest(null, null, new Dictionary<string, string> { ["role"] = "admin" }),
            headers: new TransformationsRequest(null, new List<string> { "X-Debug" }, null));

        var mapping = RouteRequestMapper.ToValidationInput(request);

        mapping.Success.Should().BeTrue();
        mapping.Value!.Features.Should().Contain("authorization");
        mapping.Value.Features.Should().Contain("header-transformation");
    }

    [Fact]
    public void ToValidationInput_ShouldNotDeclareOcelotFeaturesThatAreOff()
    {
        var mapping = RouteRequestMapper.ToValidationInput(Request());

        mapping.Value!.Features.Should().NotContain("authorization");
        mapping.Value.Features.Should().NotContain("header-transformation");
    }

    [Fact]
    public void Authorization_ShouldNotBeConflatedWithAuthentication()
    {
        // The wizard's Authentication step writes allowedScopes; a separate
        // Authorization step writes policies and requirements. One must not
        // populate the other.
        var request = Request(
            authentication: new AuthenticationOptionsRequest("runtime-scheme", new List<string> { "users.read" }),
            authorization: new AuthorizationOptionsRequest(new List<string> { "RequireAdmin" }, null, null));

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Value!.AuthenticationOptions!.Scheme.Should().Be("runtime-scheme");
        mapping.Value.AuthenticationOptions.Properties["scopes"]
            .Should().Be("users.read");
        mapping.Value.AuthenticationOptions.Properties.Should().NotContainKey("policies");
        mapping.Value.AuthorizationOptions!.Requirements.Should().BeEmpty();
    }

    [Fact]
    public void ToCreateCommand_ShouldCarryPluginBindings()
    {
        var request = Request(pluginBindings: new[]
        {
            new PluginBindingRequest("plugin-rate-limiting", Required: true, """{"limit":5}"""),
            new PluginBindingRequest("plugin-audit", Required: false)
        });

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeTrue();
        var bindings = mapping.Value!.PluginBindings;
        bindings.Should().HaveCount(2);
        bindings[0].PluginId.Value.Should().Be("plugin-rate-limiting");
        bindings[0].Required.Should().BeTrue();
        bindings[0].Configuration.Should().Be("""{"limit":5}""");
        bindings[1].Required.Should().BeFalse();
    }

    [Fact]
    public void ToCreateCommand_ShouldReportAnInvalidPluginId()
    {
        var request = Request(pluginBindings: new[]
        {
            new PluginBindingRequest("not a plugin id!")
        });

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeFalse();
        mapping.Errors.Should().ContainSingle(error =>
            error.Field == "pluginBindings[0].pluginId" &&
            error.Code == "INVALID_PLUGIN_ID");
    }

    [Fact]
    public void ToCreateCommand_ShouldReportADuplicatePlugin()
    {
        var request = Request(pluginBindings: new[]
        {
            new PluginBindingRequest("plugin-rate-limiting"),
            new PluginBindingRequest("plugin-rate-limiting")
        });

        var mapping = RouteRequestMapper.ToCreateCommand(request, "tester");

        mapping.Success.Should().BeFalse();
        mapping.Errors.Should().ContainSingle(error =>
            error.Field == "pluginBindings[1].pluginId" &&
            error.Code == "DUPLICATE_PLUGIN_BINDING");
    }

    [Fact]
    public void ToValidationInput_ShouldCarryPluginBindings()
    {
        var request = Request(pluginBindings: new[]
        {
            new PluginBindingRequest("plugin-rate-limiting", Required: false)
        });

        var mapping = RouteRequestMapper.ToValidationInput(request);

        mapping.Success.Should().BeTrue();
        mapping.Value!.Configuration.PluginBindings.Should().ContainSingle()
            .Which.Required.Should().BeFalse();
    }
}
