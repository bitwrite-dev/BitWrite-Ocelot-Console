using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

public sealed class AuthenticationSchemeCompositionTests
{
    private const string RuntimeScheme = "runtime-scheme";

    [Fact]
    public async Task ProtectedRoute_WithoutCredentials_Returns401()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(downstream.Port);

        var response = await server.CreateClient().GetAsync("/protected");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ProtectedRoute_WithValidCredentialsAndClaim_Returns200()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(downstream.Port);

        var request = new HttpRequestMessage(HttpMethod.Get, "/protected");
        request.Headers.Add("X-Test-User", "alice");
        request.Headers.Add("X-Test-Role", "admin");

        var response = await server.CreateClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("downstream-ok");
    }

    [Fact]
    public async Task ProtectedRoute_WithInvalidCredentials_Returns401()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(downstream.Port);

        var request = new HttpRequestMessage(HttpMethod.Get, "/protected");
        request.Headers.Add("X-Test-User", "invalid");

        var response = await server.CreateClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task ProtectedRoute_AuthenticatedWithoutRequiredClaim_Returns403()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(downstream.Port);

        var request = new HttpRequestMessage(HttpMethod.Get, "/protected");
        request.Headers.Add("X-Test-User", "alice");

        var response = await server.CreateClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ProtectedRoute_AuthenticatedWithWrongClaimValue_Returns403()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(downstream.Port);

        var request = new HttpRequestMessage(HttpMethod.Get, "/protected");
        request.Headers.Add("X-Test-User", "alice");
        request.Headers.Add("X-Test-Role", "user");

        var response = await server.CreateClient().SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task UnprotectedRoute_WithoutCredentials_IsServed()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(downstream.Port, includeOpenRoute: true);

        var response = await server.CreateClient().GetAsync("/open");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task NativeAndRuntimeSchemes_Coexist()
    {
        using var downstream = await DownstreamServer.StartAsync();
        using var server = CreateServer(
            downstream.Port,
            configureServices: services => services
                .AddAuthentication()
                .AddScheme<TestAuthenticationOptions, TestAuthenticationHandler>(
                    "native-scheme",
                    _ => { }));

        var provider = server.Services.GetRequiredService<IAuthenticationSchemeProvider>();

        (await provider.GetSchemeAsync("native-scheme")).Should().NotBeNull();
        (await provider.GetSchemeAsync(RuntimeScheme)).Should().NotBeNull();
    }

    [Fact]
    public void DuplicateRuntimeScheme_FailsStartup()
    {
        using var downstream = DownstreamServer.StartAsync().GetAwaiter().GetResult();

        Action act = () => CreateServer(
            downstream.Port,
            configureRegistry: registry =>
            {
                registry.AddAuthenticationScheme(new RuntimeAuthenticationSchemeRegistration(
                    RuntimeScheme,
                    typeof(TestAuthenticationHandler),
                    typeof(TestAuthenticationOptions)));
            });

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.DuplicateAuthenticationScheme);
    }

    [Fact]
    public void RuntimeSchemeCollidingWithNativeScheme_FailsStartup()
    {
        using var downstream = DownstreamServer.StartAsync().GetAwaiter().GetResult();

        Action act = () => CreateServer(
            downstream.Port,
            configureServices: services => services
                .AddAuthentication()
                .AddScheme<TestAuthenticationOptions, TestAuthenticationHandler>(
                    RuntimeScheme,
                    _ => { }));

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.DuplicateAuthenticationScheme);
    }

    [Fact]
    public void InvalidHandlerType_FailsStartup()
    {
        using var downstream = DownstreamServer.StartAsync().GetAwaiter().GetResult();

        Action act = () => CreateServer(
            downstream.Port,
            configureRegistry: registry =>
                registry.AddAuthenticationScheme(new RuntimeAuthenticationSchemeRegistration(
                    "invalid-handler",
                    typeof(string))));

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.InvalidAuthenticationHandler);
    }

    [Fact]
    public void InvalidOptionsType_FailsStartup()
    {
        using var downstream = DownstreamServer.StartAsync().GetAwaiter().GetResult();

        Action act = () => CreateServer(
            downstream.Port,
            configureRegistry: registry =>
                registry.AddAuthenticationScheme(new RuntimeAuthenticationSchemeRegistration(
                    "invalid-options",
                    typeof(TestAuthenticationHandler),
                    typeof(object))));

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should().Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.InvalidAuthenticationOptions);
    }

    private static TestServer CreateServer(
        int downstreamPort,
        bool includeOpenRoute = false,
        Action<RuntimeExtensionRegistry>? configureRegistry = null,
        Action<IServiceCollection>? configureServices = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["Routes:0:UpstreamPathTemplate"] = "/protected",
            ["Routes:0:DownstreamPathTemplate"] = "/",
            ["Routes:0:DownstreamScheme"] = "http",
            ["Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
            ["Routes:0:DownstreamHostAndPorts:0:Port"] = downstreamPort.ToString(),
            ["Routes:0:Key"] = "protected-route",
            ["Routes:0:AuthenticationOptions:AuthenticationProviderKey"] = RuntimeScheme,
            ["Routes:0:RouteClaimsRequirement:role"] = "admin",
        };

        if (includeOpenRoute)
        {
            values["Routes:1:UpstreamPathTemplate"] = "/open";
            values["Routes:1:DownstreamPathTemplate"] = "/";
            values["Routes:1:DownstreamScheme"] = "http";
            values["Routes:1:DownstreamHostAndPorts:0:Host"] = "127.0.0.1";
            values["Routes:1:DownstreamHostAndPorts:0:Port"] = downstreamPort.ToString();
            values["Routes:1:Key"] = "open-route";
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();

        var hostBuilder = new WebHostBuilder().UseEnvironment("Development")
            .ConfigureServices(services =>
            {
                services.AddSingleton<IConfiguration>(configuration);
                services.AddBitWriteGateway(configuration);
                services.AddLogging();
                configureServices?.Invoke(services);
            })
            .Configure(app =>
            {
                var registry = app.ApplicationServices.GetRequiredService<RuntimeExtensionRegistry>();
                registry.AddAuthenticationScheme(new RuntimeAuthenticationSchemeRegistration(
                    RuntimeScheme,
                    typeof(TestAuthenticationHandler),
                    typeof(TestAuthenticationOptions)));
                configureRegistry?.Invoke(registry);
                app.UseBitWriteRuntimePipeline().GetAwaiter().GetResult();
            });

        return new TestServer(hostBuilder);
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

            var identity = new ClaimsIdentity(claims, Scheme.Name);
            var principal = new ClaimsPrincipal(identity);

            return Task.FromResult(
                AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }

    private sealed class DownstreamServer : IDisposable
    {
        private DownstreamServer(IWebHost host, int port)
        {
            Host = host;
            Port = port;
        }

        public IWebHost Host { get; }

        public int Port { get; }

        public static async Task<DownstreamServer> StartAsync()
        {
            var host = new WebHostBuilder().UseEnvironment("Development")
                .UseKestrel(options => options.Listen(IPAddress.Loopback, 0))
                .Configure(app => app.Run(context => context.Response.WriteAsync("downstream-ok")))
                .Build();

            await host.StartAsync();

            var port = new Uri(host.Services
                .GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
                .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!
                .Addresses.First()).Port;

            return new DownstreamServer(host, port);
        }

        public void Dispose()
        {
            Host.StopAsync().GetAwaiter().GetResult();
            Host.Dispose();
        }
    }
}
