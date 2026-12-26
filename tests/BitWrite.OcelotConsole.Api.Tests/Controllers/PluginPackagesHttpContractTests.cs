using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using BitWrite.OcelotConsole.Application.Authorization;
using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Aggregates.Role;
using BitWrite.OcelotConsole.Domain.Aggregates.User;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using FluentAssertions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Xunit;
using BitWrite.OcelotConsole.Plugin.RateLimiting;
using RoleEntity = BitWrite.OcelotConsole.Domain.Aggregates.Role.Role;
using UserEntity = BitWrite.OcelotConsole.Domain.Aggregates.User.User;

namespace BitWrite.OcelotConsole.Api.Tests.Controllers;

public sealed class PluginPackagesHttpContractTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public PluginPackagesHttpContractTests(WebApplicationFactory<Program> factory) => _factory = factory;

    [Fact]
    public async Task ImportAndDownload_UseIndependentManageAndReadPermissions_AndPreserveExactBytes()
    {
        var storageRoot = Path.Combine(Path.GetTempPath(), "bitwrite-plugin-package-http", Guid.NewGuid().ToString("N"));
        var packageId = $"BitWrite.Plugin.HttpTests.{Guid.NewGuid():N}";
        var pluginId = $"plugin-http-{Guid.NewGuid():N}";
        var packageBytes = CreatePackage(packageId, pluginId);
        var digest = Convert.ToHexString(SHA256.HashData(packageBytes)).ToLowerInvariant();

        try
        {
            var (manageApp, manageClient) = await CreateClientAsync(storageRoot, "perm.plugins.manage");
            using (manageApp)
            using (manageClient)
            {
                using var form = new MultipartFormDataContent();
                using var packageContent = new ByteArrayContent(packageBytes);
                packageContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                form.Add(packageContent, "package", $"{packageId}.1.2.3.nupkg");

                using var import = await manageClient.PostAsync("/api/v1/plugin-packages", form);
                import.StatusCode.Should().Be(HttpStatusCode.Created);

                using var deniedList = await manageClient.GetAsync("/api/v1/plugin-packages");
                deniedList.StatusCode.Should().Be(HttpStatusCode.Forbidden);

                var (readApp, readClient) = await CreateClientAsync(storageRoot, "perm.plugins.read");
                using (readApp)
                using (readClient)
                {
                    using var list = await readClient.GetAsync($"/api/v1/plugin-packages?pluginId={Uri.EscapeDataString(pluginId)}");
                    list.StatusCode.Should().Be(HttpStatusCode.OK);
                    (await list.Content.ReadAsStringAsync()).Should().Contain(pluginId);

                    using var deniedImportForm = new MultipartFormDataContent();
                    using var deniedPackageContent = new ByteArrayContent(packageBytes);
                    deniedImportForm.Add(deniedPackageContent, "package", $"{packageId}.1.2.3.nupkg");
                    using var deniedImport = await readClient.PostAsync("/api/v1/plugin-packages", deniedImportForm);
                    deniedImport.StatusCode.Should().Be(HttpStatusCode.Forbidden);

                    using var download = await readClient.GetAsync($"/api/v1/plugin-packages/{packageId}/1.2.3/content");
                    download.StatusCode.Should().Be(HttpStatusCode.OK);
                    (await download.Content.ReadAsByteArrayAsync()).Should().Equal(packageBytes);
                    download.Headers.ETag!.Tag.Should().Be("\"sha256-" + digest + "\"");
                }
            }
        }
        finally
        {
            await CleanupAsync(storageRoot, packageId, "1.2.3", digest);
        }
    }

    [Fact]
    public async Task PackageEndpoints_RequireAuthentication()
    {
        var app = _factory.WithWebHostBuilder(_ => { });
        using (app)
        using (var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }))
        {
            client.DefaultRequestHeaders.Add("X-Environment", "development");
            using var list = await client.GetAsync("/api/v1/plugin-packages");
            list.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public void PackageController_HasNoDeleteEndpoint_WhilePackageDeletionIsUnsupported()
    {
        var methods = typeof(BitWrite.OcelotConsole.Api.Controllers.PluginPackagesController)
            .GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly);

        methods.SelectMany(method => method.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute), inherit: true)
                .Cast<Microsoft.AspNetCore.Mvc.Routing.HttpMethodAttribute>())
            .SelectMany(attribute => attribute.HttpMethods)
            .Should().NotContain("DELETE");
    }

    private async Task<(WebApplicationFactory<Program> App, HttpClient Client)> CreateClientAsync(
        string storageRoot,
        string permission)
    {
        var roleName = $"plugin-package-http-{Guid.NewGuid():N}";
        string userId;
        using (var scope = _factory.Services.CreateScope())
        {
            var userRepository = scope.ServiceProvider.GetRequiredService<IUserRepository>();
            var roleRepository = scope.ServiceProvider.GetRequiredService<IRoleRepository>();
            var role = RoleEntity.Create(RoleId.New(), roleName, null, "plugin-package-http-test");
            role.AddPermission(permission, "plugin-package-http-test");
            await roleRepository.AddAsync(role);

            var userKey = UserId.New();
            userId = userKey.Value.ToString();
            var user = UserEntity.CreateLocal(userKey, $"plugin-package-{Guid.NewGuid():N}", null, null, "plugin-package-http-test");
            await userRepository.AddAsync(user);
            user.AssignRole(role.Id, "plugin-package-http-test");
            await userRepository.UpdateAsync(user);
        }

        var app = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PluginPackages:StoragePath"] = storageRoot,
                }));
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
                        options.UserId = userId;
                        options.RoleName = roleName;
                    });
            });
        });

        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Environment", "development");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        return (app, client);
    }

    private async Task CleanupAsync(string storageRoot, string packageId, string version, string digest)
    {
        using var scope = _factory.Services.CreateScope();
        var redis = scope.ServiceProvider.GetRequiredService<IConnectionMultiplexer>();
        var database = redis.GetDatabase();
        var identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{packageId.ToLowerInvariant()}\n{version}"))).ToLowerInvariant();
        await database.KeyDeleteAsync($"ocelot:plugin-package:{identity}");
        await database.SetRemoveAsync("ocelot:index:plugin-packages", identity);
        if (digest.Length == 64)
        {
            var contentPath = Path.Combine(storageRoot, digest[..2], $"{digest}.nupkg");
            if (File.Exists(contentPath))
                File.Delete(contentPath);
        }
        if (Directory.Exists(storageRoot))
            Directory.Delete(storageRoot, recursive: true);
    }

    private static byte[] CreatePackage(string packageId, string pluginId)
    {
        var assemblyPath = typeof(RateLimitingPlugin).Assembly.Location;
        var assemblyName = Path.GetFileName(assemblyPath);
        var assemblyDirectory = Path.GetDirectoryName(assemblyPath)!;
        var packageAssets = Directory.GetFiles(assemblyDirectory)
            .Where(file => file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                           file.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, $"{packageId}.nuspec",
                $"<?xml version=\"1.0\"?><package><metadata><id>{packageId}</id><version>1.2.3</version></metadata></package>");
            Add(archive, "bitwrite/manifest.json",
                $$"""
                {
                  "manifestVersion": "1.0",
                  "id": "{{pluginId}}",
                  "name": "HTTP Package Test",
                  "version": "1.2.3",
                  "publisher": "BitWrite",
                  "packageId": "{{packageId}}",
                  "group": "ServiceRoute",
                  "compatibility": {
                    "minimumBitWriteVersion": "1.0.0",
                    "supportedTargetFrameworks": ["net10.0"],
                    "supportedOcelotVersions": ["20.0.0"]
                  }
                }
                """);
            Add(archive, "bitwrite/runtime.json",
                $$"""
                {
                  "schemaVersion": "1.0",
                  "runtimeContractVersion": "1.0",
                  "targetFramework": "net10.0",
                  "entryAssembly": "lib/net10.0/{{assemblyName}}",
                  "entryType": "BitWrite.OcelotConsole.Plugin.RateLimiting.RateLimitingPlugin"
                }
                """);
            foreach (var asset in packageAssets)
            {
                Add(archive, $"lib/net10.0/{Path.GetFileName(asset)}", File.ReadAllBytes(asset));
            }
        }

        return stream.ToArray();
    }

    private static void Add(ZipArchive archive, string path, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open(), Encoding.UTF8);
        writer.Write(content);
    }

    private static void Add(ZipArchive archive, string path, byte[] content)
    {
        using var entry = archive.CreateEntry(path).Open();
        entry.Write(content);
    }

    private sealed class TestAuthOptions : AuthenticationSchemeOptions
    {
        public string? UserId { get; set; }
        public string? RoleName { get; set; }
    }

    private sealed class TestAuthHandler : AuthenticationHandler<TestAuthOptions>
    {
        public const string SchemeName = "PluginPackageTest";

        public TestAuthHandler(IOptionsMonitor<TestAuthOptions> options, ILoggerFactory logger, UrlEncoder encoder)
            : base(options, logger, encoder) { }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var claims = new List<Claim>
            {
                new("sub", Options.UserId ?? "test-user"),
                new(AuthzVersioning.AccessTokenVersionClaimType, "0"),
            };
            if (!string.IsNullOrWhiteSpace(Options.RoleName))
                claims.Add(new Claim("role", Options.RoleName));
            var identity = new ClaimsIdentity(claims, SchemeName);
            return Task.FromResult(AuthenticateResult.Success(
                new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
