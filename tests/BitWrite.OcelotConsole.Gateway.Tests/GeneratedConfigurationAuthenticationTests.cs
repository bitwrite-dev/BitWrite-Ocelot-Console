using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BitWrite.OcelotConsole.Domain.Services;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.FeatureConfig;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using ocelot.gateway.node1.Configuration;
using Xunit;
using ConfigBuilder = Microsoft.Extensions.Configuration.ConfigurationBuilder;
using DomainAuthenticationOptions = BitWrite.OcelotConsole.Domain.ValueObjects.FeatureConfig.AuthenticationOptions;
using DomainConfigBuilder = BitWrite.OcelotConsole.Domain.Services.ConfigurationBuilder;
using DomainGlobalConfiguration = BitWrite.OcelotConsole.Domain.Services.GlobalConfiguration;
using DomainHttpMethod = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.HttpMethod;

namespace BitWrite.OcelotConsole.Gateway.Tests;

/// <summary>
/// Proves authentication and authorization through the generated configuration
/// path: Domain route configuration → ConfigurationBuilder → canonicalization →
/// the Gateway's Ocelot configuration loading → real Ocelot authentication and
/// authorization middleware → downstream request.
/// </summary>
public sealed class GeneratedConfigurationAuthenticationTests
{
    private const string Scheme = "generated-test-scheme";
    private const string NativeSigningKey = "gateway-native-jwt-test-key-material-at-least-32-bytes";
    private const string NativeIssuer = "BitWrite.Gateway.Tests";
    private const string NativeAudience = "BitWrite.Gateway.Tests";

    [Fact]
    public async Task GeneratedConfiguration_EnforcesAuthenticationAndClaims()
    {
        var downstreamPort = GetFreePort();
        var gatewayPort = GetFreePort();

        using var downstream = await StartDownstreamAsync(downstreamPort);
        var configuration = BuildGatewayConfiguration(downstreamPort);

        var ordersKey = configuration.AsEnumerable()
            .First(entry => entry.Key.EndsWith(":Key", StringComparison.OrdinalIgnoreCase)
                && entry.Value == "orders")
            .Key;
        var ordersRoute = ordersKey[..^":Key".Length];

        configuration[$"{ordersRoute}:AuthenticationOptions:AuthenticationProviderKey"]
            .Should().Be(Scheme);
        configuration[$"{ordersRoute}:RouteClaimsRequirement:role"].Should().Be("admin");

        using var gateway = await StartGatewayAsync(gatewayPort, configuration);
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{gatewayPort}") };

        (await client.GetAsync("/api/orders")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        (await SendAsync(client, "/api/orders", user: "alice", role: "admin")).StatusCode
            .Should().Be(HttpStatusCode.OK);

        (await SendAsync(client, "/api/orders", user: "alice", role: "user")).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        (await SendAsync(client, "/api/orders", user: "alice", role: null)).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        (await SendAsync(client, "/api/orders", user: "invalid", role: "admin")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        (await client.GetAsync("/api/open")).StatusCode
            .Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task GeneratedConfiguration_UsesNativeJwtBearerWithoutAPlugin()
    {
        var downstreamPort = GetFreePort();
        var gatewayPort = GetFreePort();

        using var downstream = await StartDownstreamAsync(downstreamPort);
        var configuration = BuildGatewayConfiguration(
            downstreamPort,
            JwtBearerDefaults.AuthenticationScheme,
            "orders.read");
        configuration["Security:SigningKey"] = NativeSigningKey;
        configuration["Security:Issuer"] = NativeIssuer;
        configuration["Security:Audience"] = NativeAudience;

        var ordersKey = configuration.AsEnumerable()
            .First(entry => entry.Key.EndsWith(":Key", StringComparison.OrdinalIgnoreCase)
                && entry.Value == "orders")
            .Key;
        var ordersRoute = ordersKey[..^":Key".Length];
        configuration[$"{ordersRoute}:AuthenticationOptions:AuthenticationProviderKey"]
            .Should().Be(JwtBearerDefaults.AuthenticationScheme);
        configuration[$"{ordersRoute}:AuthenticationOptions:AllowedScopes:0"]
            .Should().Be("orders.read");

        using var gateway = await StartGatewayAsync(gatewayPort, configuration);
        using var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{gatewayPort}") };

        (await client.GetAsync("/api/orders")).StatusCode
            .Should().Be(HttpStatusCode.Unauthorized);

        (await SendBearerAsync(client, "/api/orders", CreateJwtToken("admin"))).StatusCode
            .Should().Be(HttpStatusCode.OK);

        (await SendBearerAsync(client, "/api/orders", CreateJwtToken("user"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        (await SendBearerAsync(client, "/api/orders", CreateJwtToken("admin", scope: null))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        (await SendBearerAsync(client, "/api/orders", CreateJwtToken("admin", scope: "orders.write"))).StatusCode
            .Should().Be(HttpStatusCode.Forbidden);

        (await SendBearerAsync(
            client,
            "/api/orders",
            CreateJwtToken("admin", "a-different-signing-key-with-more-than-32-bytes")))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await client.GetAsync("/api/open")).StatusCode
            .Should().Be(HttpStatusCode.OK);
    }

    private static string CreateJwtToken(
        string role,
        string? signingKey = null,
        string? scope = "orders.read")
    {
        var now = DateTime.UtcNow;
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey ?? NativeSigningKey)),
            SecurityAlgorithms.HmacSha256);
        var claims = new List<Claim>
        {
            new("sub", "gateway-test-user"),
            new("role", role),
        };
        if (scope is not null)
        {
            claims.Add(new Claim("scope", scope));
        }

        var token = new JwtSecurityToken(
            issuer: NativeIssuer,
            audience: NativeAudience,
            claims: claims,
            notBefore: now.AddSeconds(-1),
            expires: now.AddMinutes(5),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static Task<HttpResponseMessage> SendBearerAsync(
        HttpClient client,
        string path,
        string token)
    {
        var request = new HttpRequestMessage(System.Net.Http.HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendAsync(
        HttpClient client,
        string path,
        string user,
        string? role)
    {
        var request = new HttpRequestMessage(System.Net.Http.HttpMethod.Get, path);
        request.Headers.Add("X-Test-User", user);
        if (role is not null)
        {
            request.Headers.Add("X-Test-Role", role);
        }

        return await client.SendAsync(request);
    }

    /// <summary>
    /// Builds the same published configuration the Control Plane produces, then
    /// maps it to Ocelot's casing through the real Gateway writer.
    /// </summary>
    private static IConfigurationRoot BuildGatewayConfiguration(
        int downstreamPort,
        string authenticationScheme = Scheme,
        string? allowedScopes = null)
    {
        var routes = new[]
        {
            NewRoute("orders", "/api/orders", downstreamPort,
                authentication: DomainAuthenticationOptions.Create(
                    authenticationScheme,
                    properties: allowedScopes is null
                        ? null
                        : new Dictionary<string, string> { ["scopes"] = allowedScopes }),
                authorization: AuthorizationOptions.Create(
                    requirements: new Dictionary<string, string> { ["role"] = "admin" })),
            NewRoute("open", "/api/open", downstreamPort,
                authentication: null,
                authorization: null),
        };

        var canonicalizer = new ConfigurationCanonicalizer();
        var ocelotConfiguration = new DomainConfigBuilder(canonicalizer).BuildConfiguration(
            routes,
            new DomainGlobalConfiguration
            {
                BaseUrl = "http://localhost:5000",
                RequestIdKey = "X-Request-Id",
            },
            OcelotVersion.V20_0);

        var snapshotContent = canonicalizer.CanonicalizeJson(ocelotConfiguration);
        var ocelotJson = OcelotConfigurationWriter.ToOcelotConfiguration(snapshotContent);
        ocelotJson.Should().NotBeNull();

        using var document = JsonDocument.Parse(ocelotJson!);
        var values = new Dictionary<string, string?>();
        Flatten(document.RootElement, values, prefix: string.Empty);

        return new ConfigBuilder().AddInMemoryCollection(values).Build();
    }

    private static RouteConfiguration NewRoute(
        string key,
        string path,
        int downstreamPort,
        DomainAuthenticationOptions? authentication,
        AuthorizationOptions? authorization) =>
        new()
        {
            Id = RouteId.New(),
            FriendlyKey = key,
            Method = DomainHttpMethod.Get,
            UpstreamPath = UpstreamPath.From(path),
            DownstreamTemplate = DownstreamPathTemplate.From("/"),
            DownstreamTargets = new[]
            {
                DownstreamTarget.Create("http", "127.0.0.1", downstreamPort, "/"),
            },
            AuthenticationOptions = authentication,
            AuthorizationOptions = authorization,
        };

    private static void Flatten(JsonElement element, Dictionary<string, string?> result, string prefix)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}:{property.Name}";
                    Flatten(property.Value, result, key);
                }

                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    var key = string.IsNullOrEmpty(prefix) ? index.ToString() : $"{prefix}:{index}";
                    Flatten(item, result, key);
                    index++;
                }

                break;

            case JsonValueKind.String:
                result[prefix] = element.GetString();
                break;

            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                result[prefix] = element.GetRawText();
                break;

            default:
                result[prefix] = null;
                break;
        }
    }

    private static async Task<IHost> StartGatewayAsync(int port, IConfiguration configuration)
    {
        var gateway = Host.CreateDefaultBuilder().UseEnvironment("Development")
            .ConfigureWebHostDefaults(web =>
            {
                web.UseUrls($"http://127.0.0.1:{port}");

                web.ConfigureAppConfiguration((_, config) => config.AddConfiguration(configuration));

                web.ConfigureServices((context, services) =>
                {
                    services.AddBitWriteGateway(context.Configuration);
                    if (!string.IsNullOrWhiteSpace(context.Configuration["Security:SigningKey"]))
                    {
                        services.AddNativeJwtBearerAuthentication(context.Configuration);
                    }
                    else
                    {
                        services.AddAuthentication()
                            .AddScheme<TestAuthenticationOptions, TestAuthenticationHandler>(
                                Scheme,
                                _ => { });
                    }
                });

                web.Configure(app => app.UseBitWriteRuntimePipeline());
            })
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .Build();

        await gateway.StartAsync();
        return gateway;
    }

    private static async Task<IHost> StartDownstreamAsync(int port)
    {
        var downstream = Host.CreateDefaultBuilder().UseEnvironment("Development")
            .ConfigureWebHostDefaults(web =>
            {
                web.UseUrls($"http://127.0.0.1:{port}");
                web.Configure(app => app.Run(context => context.Response.WriteAsync("downstream-ok")));
            })
            .ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Warning))
            .Build();

        await downstream.StartAsync();
        return downstream;
    }

    private static int GetFreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private sealed class TestAuthenticationOptions : AuthenticationSchemeOptions
    {
    }

    private sealed class TestAuthenticationHandler : AuthenticationHandler<TestAuthenticationOptions>
    {
        public TestAuthenticationHandler(
            IOptionsMonitor<TestAuthenticationOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder)
            : base(options, logger, encoder)
        {
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-User", out var user))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            if (user == "invalid")
            {
                return Task.FromResult(AuthenticateResult.Fail("invalid credentials"));
            }

            var claims = new List<Claim> { new(ClaimTypes.Name, user.ToString()) };
            if (Request.Headers.TryGetValue("X-Test-Role", out var role) && !string.IsNullOrEmpty(role))
            {
                claims.Add(new Claim("role", role.ToString()));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, Scheme.Name));

            return Task.FromResult(
                AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
