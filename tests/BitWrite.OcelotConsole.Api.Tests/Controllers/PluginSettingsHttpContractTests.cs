using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using BitWrite.OcelotConsole.Application.Authorization;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Application.Permissions;
using BitWrite.OcelotConsole.Domain.Aggregates.Role;
using BitWrite.OcelotConsole.Domain.Aggregates.User;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Xunit;
using EnvironmentName = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName;
using RoleEntity = BitWrite.OcelotConsole.Domain.Aggregates.Role.Role;
using UserEntity = BitWrite.OcelotConsole.Domain.Aggregates.User.User;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

public class PluginSettingsHttpContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;
    private string? _testUserId;
    private string? _testRoleName;

    public PluginSettingsHttpContractTests(WebApplicationFactory<Program> factory) =>
        _factory = factory;

    [Fact]
    public async Task PluginSettingsEnforcesEtagAndIfMatchContract()
    {
        var environment = $"plugin-http-{Guid.NewGuid():N}";
        using var client = await CreateClient(environment);

        var get = await client.GetAsync("/api/v1/plugin-settings");
        get.StatusCode.Should().Be(HttpStatusCode.OK);
        var etag = get.Headers.ETag!.Tag;
        var revision = long.Parse(etag.Trim('"')["rev-".Length..]);

        using (var settings = JsonDocument.Parse(await get.Content.ReadAsStringAsync()))
        {
            settings.RootElement.TryGetProperty("globalActivation", out _).Should().BeFalse();
        }

        var retiredGlobalEndpoint = await client.PutAsJsonAsync(
            "/api/v1/plugin-settings/activation/global/plugin-a",
            new { activation = "Enabled" });
        retiredGlobalEndpoint.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var missing = await client.PutAsJsonAsync(
            "/api/v1/plugin-settings/order/gateway",
            new { pluginIds = Array.Empty<string>() });
        missing.StatusCode.Should().Be(HttpStatusCode.PreconditionRequired);
        (await ErrorCode(missing)).Should().Be("PLUGIN_PRECONDITION_REQUIRED");

        using (var invalidRequest = new HttpRequestMessage(
            HttpMethod.Put,
            "/api/v1/plugin-settings/order/gateway"))
        {
            invalidRequest.Headers.TryAddWithoutValidation("If-Match", "not-an-etag");
            invalidRequest.Content = JsonContent.Create(new { pluginIds = Array.Empty<string>() });
            using var invalid = await client.SendAsync(invalidRequest);
            invalid.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await ErrorCode(invalid)).Should().Be("PLUGIN_INVALID_PRECONDITION");
        }

        using (var noOpRequest = new HttpRequestMessage(
            HttpMethod.Put,
            "/api/v1/plugin-settings/order/gateway"))
        {
            noOpRequest.Headers.TryAddWithoutValidation("If-Match", etag);
            noOpRequest.Content = JsonContent.Create(new { pluginIds = Array.Empty<string>() });
            using var noOp = await client.SendAsync(noOpRequest);
            noOp.StatusCode.Should().Be(HttpStatusCode.OK);
            noOp.Headers.ETag!.Tag.Should().Be(etag);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            var redis = scope.ServiceProvider.GetRequiredService<IConnectionMultiplexer>();
            var profiles = new RedisPluginActivationProfileRepository(
                redis,
                new FixedEnvironmentContext(EnvironmentName.From(environment)));
            var profile = await profiles.GetAsync();
            profile.SetGatewayPluginOrder([PluginId.From("plugin-a")]);
            (await profiles.TryUpdateAsync(profile, revision)).Should().BeTrue();
        }

        using (var staleRequest = new HttpRequestMessage(
            HttpMethod.Put,
            "/api/v1/plugin-settings/order/gateway"))
        {
            staleRequest.Headers.TryAddWithoutValidation("If-Match", etag);
            staleRequest.Content = JsonContent.Create(new { pluginIds = Array.Empty<string>() });
            using var stale = await client.SendAsync(staleRequest);
            stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
            (await ErrorCode(stale)).Should().Be("PLUGIN_REVISION_CONFLICT");
        }

        var after = await client.GetAsync("/api/v1/plugin-settings");
        after.StatusCode.Should().Be(HttpStatusCode.OK);
        after.Headers.ETag!.Tag.Should().NotBe(etag);
        using var document = JsonDocument.Parse(await after.Content.ReadAsStringAsync());
        document.RootElement.GetProperty("gatewayPluginOrder")
            .EnumerateArray().Select(value => value.GetString())
            .Should().Equal("plugin-a");
    }

    private async Task<HttpClient> CreateClient(string environment)
    {
        var roleName = $"plugin-http-{Guid.NewGuid():N}";
        await SeedAuthorizationState(roleName, "perm.plugins.read", "perm.plugins.manage");
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                }).AddScheme<TestAuthOptions, TestAuthHandler>(
                    TestAuthHandler.SchemeName,
                    options =>
                    {
                        options.UserId = _testUserId;
                        options.RoleName = _testRoleName;
                    });
            });
        }).CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        client.DefaultRequestHeaders.Add("X-Environment", environment);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        return client;
    }

    private async Task SeedAuthorizationState(string roleName, params string[] permissions)
    {
        using var scope = _factory.Services.CreateScope();
        var userRepo = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var roleRepo = scope.ServiceProvider.GetRequiredService<IRoleRepository>();

        var roleId = RoleId.New();
        var role = RoleEntity.Create(roleId, roleName, null, "admin");
        foreach (var permission in permissions)
            role.AddPermission(permission, "admin");
        await roleRepo.AddAsync(role);

        var userId = UserId.New();
        _testUserId = userId.Value.ToString();
        _testRoleName = roleName;
        var user = UserEntity.CreateLocal(userId, $"plugin-http-{Guid.NewGuid():N}", null, null, "sys");
        await userRepo.AddAsync(user);
        user.AssignRole(role.Id, "c1");
        await userRepo.UpdateAsync(user);
    }

    private static async Task<string?> ErrorCode(HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.TryGetProperty("errorCode", out var code)
            ? code.GetString()
            : null;
    }

    private sealed class TestAuthOptions : AuthenticationSchemeOptions
    {
        public string? UserId { get; set; }
        public string? RoleName { get; set; }
    }

    private sealed class TestAuthHandler : AuthenticationHandler<TestAuthOptions>
    {
        public const string SchemeName = "Test";

        public TestAuthHandler(
            IOptionsMonitor<TestAuthOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new List<Claim>
            {
                new("sub", Options.UserId ?? "test-user"),
                new(AuthzVersioning.AccessTokenVersionClaimType, "0"),
            };
            if (!string.IsNullOrEmpty(Options.RoleName))
                claims.Add(new Claim("role", Options.RoleName));
            var identity = new ClaimsIdentity(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
