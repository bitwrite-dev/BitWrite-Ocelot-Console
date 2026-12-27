using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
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
using NuGet.Common;
using NuGet.Packaging.Signing;
using Xunit;
using CryptoHashAlgorithmName = System.Security.Cryptography.HashAlgorithmName;
using RoleEntity = BitWrite.OcelotConsole.Domain.Aggregates.Role.Role;
using UserEntity = BitWrite.OcelotConsole.Domain.Aggregates.User.User;

namespace BitWrite.OcelotConsole.IntegrationTests;

/// <summary>
/// Exercises the real Control Plane HTTP and Redis path from signed package import
/// through registration, activation, Snapshot Plugin Lock, Publication, and exact
/// package retrieval. Runtime loading and execution are covered by the Gateway
/// ConfigurationSubscriber lifecycle tests.
/// </summary>
public sealed class PluginReleaseLifecycleHttpTests :
    IClassFixture<WebApplicationFactory<BitWrite.OcelotConsole.Api.Program>>
{
    private readonly WebApplicationFactory<BitWrite.OcelotConsole.Api.Program> _factory;

    public PluginReleaseLifecycleHttpTests(
        WebApplicationFactory<BitWrite.OcelotConsole.Api.Program> factory) =>
        _factory = factory;

    [Fact]
    public async Task SignedPackageFlowsThroughControlPlaneHttpAndPublicationToExactDownload()
    {
        var suffix = Guid.NewGuid().ToString("N");
        var environment = $"pe08-http-{suffix}";
        var pluginId = $"com.bitwrite.integration.{suffix}";
        var packageId = $"BitWrite.Integration.ReleaseLifecycle.{suffix}";
        const string packageVersion = "1.0.0";
        var roleName = $"pe08-http-{suffix}";
        var userId = await SeedAuthorizationState(roleName,
            "perm.plugins.read",
            "perm.plugins.manage",
            "perm.snapshots.read",
            "perm.snapshots.manage");

        using var client = CreateAuthenticatedClient(userId, roleName, environment);
        using var publisher = CreatePublisherCertificate();
        var publisherCertificateBytes = publisher.Export(X509ContentType.Cert);
        var fingerprint = Fingerprint(publisherCertificateBytes);
        var packageBytes = await CreateSignedPackageAsync(publisher, pluginId, packageId, packageVersion);

        using (var certificateForm = new MultipartFormDataContent())
        {
            var certificateContent = new ByteArrayContent(publisherCertificateBytes);
            certificateContent.Headers.ContentType = new MediaTypeHeaderValue("application/x-x509-ca-cert");
            certificateForm.Add(certificateContent, "certificate", "test-publisher.cer");

            using var importedPublisher = await client.PostAsync(
                "/api/v1/plugin-publishers",
                certificateForm);
            importedPublisher.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var approved = await client.PostAsJsonAsync(
            $"/api/v1/plugin-publishers/{fingerprint}/approve",
            new { confirmedFingerprint = fingerprint }))
        {
            approved.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using (var packageForm = new MultipartFormDataContent())
        {
            var packageContent = new ByteArrayContent(packageBytes);
            packageContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            packageForm.Add(packageContent, "package", $"{packageId}.{packageVersion}.nupkg");

            using var importedPackage = await client.PostAsync("/api/v1/plugin-packages", packageForm);
            importedPackage.StatusCode.Should().Be(HttpStatusCode.Created);
            using var packageDocument = JsonDocument.Parse(await importedPackage.Content.ReadAsStringAsync());
            packageDocument.RootElement.GetProperty("pluginId").GetString().Should().Be(pluginId);
            packageDocument.RootElement.GetProperty("contentDigest").GetString()
                .Should().Be(Digest(packageBytes));
        }

        using (var registration = await client.PostAsJsonAsync(
            "/api/v1/plugin-registrations",
            new { pluginId }))
        {
            var registrationBody = await registration.Content.ReadAsStringAsync();
            registration.StatusCode.Should().Be(
                HttpStatusCode.Created,
                $"Registration response: {registrationBody}");
            using var registrationDocument = JsonDocument.Parse(await registration.Content.ReadAsStringAsync());
            registrationDocument.RootElement.GetProperty("pluginId").GetString().Should().Be(pluginId);
            registrationDocument.RootElement.GetProperty("catalogAvailability").GetString().Should().Be("Available");
        }

        var settings = await client.GetAsync("/api/v1/plugin-settings");
        settings.StatusCode.Should().Be(HttpStatusCode.OK);
        var etag = settings.Headers.ETag!.Tag;

        using (var activation = await SendIfMatchAsync(
            client,
            HttpMethod.Put,
            $"/api/v1/plugin-settings/activation/gateway/{Uri.EscapeDataString(pluginId)}",
            etag,
            new { activation = "Enabled" }))
        {
            activation.StatusCode.Should().Be(HttpStatusCode.OK);
            etag = activation.Headers.ETag!.Tag;
        }

        using (var order = await SendIfMatchAsync(
            client,
            HttpMethod.Put,
            "/api/v1/plugin-settings/order/gateway",
            etag,
            new { pluginIds = new[] { pluginId } }))
        {
            order.StatusCode.Should().Be(HttpStatusCode.OK);
        }
        using var createdSnapshot = await client.PostAsJsonAsync(
            "/api/v1/snapshots",
            new { initiatedBy = "pe-08-04-integration-test" });
        var snapshotResponseBody = await createdSnapshot.Content.ReadAsStringAsync();
        createdSnapshot.StatusCode.Should().Be(
            HttpStatusCode.OK,
            $"Snapshot creation response: {snapshotResponseBody}");
        using var snapshotDocument = JsonDocument.Parse(await createdSnapshot.Content.ReadAsStringAsync());
        var snapshotVersion = snapshotDocument.RootElement.GetProperty("version").GetInt32();

        using var exportedSnapshot = await client.GetAsync($"/api/v1/snapshots/{snapshotVersion}/export");
        exportedSnapshot.StatusCode.Should().Be(HttpStatusCode.OK);
        using var exportDocument = JsonDocument.Parse(await exportedSnapshot.Content.ReadAsStringAsync());
        var manifestJson = exportDocument.RootElement
            .GetProperty("artifacts")
            .GetProperty("manifestJson")
            .GetProperty("content")
            .GetString();
        manifestJson.Should().NotBeNullOrWhiteSpace();
        using var manifestDocument = JsonDocument.Parse(manifestJson!);
        var lockedPlugin = manifestDocument.RootElement.GetProperty("plugins")
            .EnumerateArray()
            .Single(item => item.GetProperty("pluginId").GetString() == pluginId);
        lockedPlugin.GetProperty("packageVersion").GetString().Should().Be(packageVersion);
        lockedPlugin.GetProperty("contentDigest").GetString().Should().Be(Digest(packageBytes));

        using (var published = await client.PostAsJsonAsync(
            $"/api/v1/snapshots/{snapshotVersion}/publish",
            new { initiatedBy = "pe-08-04-integration-test", environment }))
        {
            published.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        using var downloaded = await client.GetAsync(
            $"/api/v1/plugin-packages/{Uri.EscapeDataString(packageId)}/{Uri.EscapeDataString(packageVersion)}/content");
        downloaded.StatusCode.Should().Be(HttpStatusCode.OK);
        var downloadedBytes = await downloaded.Content.ReadAsByteArrayAsync();
        downloadedBytes.Should().Equal(packageBytes);
        downloaded.Headers.ETag!.Tag.Should().Be($"\"sha256-{Digest(packageBytes)}\"");
    }

    private HttpClient CreateAuthenticatedClient(string userId, string roleName, string environment)
    {
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Fencing:Epoch"] = "pe-08-04-integration-test",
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

        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add("X-Environment", environment);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(TestAuthHandler.SchemeName);
        return client;
    }

    private async Task<string> SeedAuthorizationState(string roleName, params string[] permissions)
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IUserRepository>();
        var roles = scope.ServiceProvider.GetRequiredService<IRoleRepository>();

        var role = RoleEntity.Create(RoleId.New(), roleName, null, "integration-test");
        foreach (var permission in permissions)
            role.AddPermission(permission, "integration-test");
        await roles.AddAsync(role);

        var userId = UserId.New();
        var user = UserEntity.CreateLocal(userId, $"pe08-{Guid.NewGuid():N}", null, null, "integration-test");
        await users.AddAsync(user);
        user.AssignRole(role.Id, "integration-test");
        await users.UpdateAsync(user);
        return userId.Value.ToString();
    }

    private static async Task<HttpResponseMessage> SendIfMatchAsync<T>(
        HttpClient client,
        HttpMethod method,
        string uri,
        string etag,
        T body)
    {
        using var request = new HttpRequestMessage(method, uri);
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private static X509Certificate2 CreatePublisherCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=PE-08.04 Integration Publisher, O=BitWrite Tests",
            rsa,
            CryptoHashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        var usages = new OidCollection { new("1.3.6.1.5.5.7.3.3") };
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(usages, critical: true));
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddDays(1));
    }

    private static async Task<byte[]> CreateSignedPackageAsync(
        X509Certificate2 certificate,
        string pluginId,
        string packageId,
        string packageVersion)
    {
        using var package = new MemoryStream();
        using (var archive = new ZipArchive(package, ZipArchiveMode.Create, leaveOpen: true))
        {
            Add(archive, $"{packageId}.nuspec",
                $"<?xml version=\"1.0\"?><package><metadata><id>{packageId}</id><version>{packageVersion}</version><authors>BitWrite Tests</authors><description>PE-08.04 HTTP integration package</description></metadata></package>");
            Add(archive, "bitwrite/manifest.json",
                $$"""
                {
                  "manifestVersion": "1.0",
                  "id": "{{pluginId}}",
                  "name": "PE-08.04 HTTP Integration Plugin",
                  "description": "A test-only package for the Control Plane release lifecycle.",
                  "version": "{{packageVersion}}",
                  "publisher": "BitWrite Tests",
                  "packageId": "{{packageId}}",
                  "group": "Gateway",
                  "provides": ["bitwrite.integration.release-lifecycle"],
                  "compatibility": {
                    "minimumBitWriteVersion": "1.0.0",
                    "supportedTargetFrameworks": ["net10.0"],
                    "supportedOcelotVersions": ["20.0.0"]
                  }
                }
                """);
            Add(archive, "bitwrite/runtime.json",
                """
                {
                  "schemaVersion": "1.0",
                  "runtimeContractVersion": "1.0",
                  "targetFramework": "net10.0",
                  "entryAssembly": "lib/net10.0/ReleaseLifecycle.Sample.dll",
                  "entryType": "Sample.ReleaseLifecyclePlugin"
                }
                """);
            Add(archive, "lib/net10.0/ReleaseLifecycle.Sample.dll", "test package payload");
            Add(archive, "lib/net10.0/ReleaseLifecycle.Sample.deps.json", "{}");
        }

        package.Position = 0;
        using var signed = new MemoryStream();
        using var signingCertificate = X509CertificateLoader.LoadPkcs12(
            certificate.Export(X509ContentType.Pfx),
            password: null,
            X509KeyStorageFlags.EphemeralKeySet);
        using var request = new AuthorSignPackageRequest(signingCertificate, NuGet.Common.HashAlgorithmName.SHA256)
        {
            AllowUntrustedRoot = true,
        };
        using (var options = new SigningOptions(
            new Lazy<Stream>(() => package),
            new Lazy<Stream>(() => signed),
            overwrite: false,
            new X509SignatureProvider(timestampProvider: null),
            NullLogger.Instance))
        {
            await SigningUtility.SignAsync(options, request, CancellationToken.None);
        }

        return signed.ToArray();
    }

    private static void Add(ZipArchive archive, string path, string content)
    {
        using var writer = new StreamWriter(archive.CreateEntry(path).Open(), Encoding.UTF8);
        writer.Write(content);
    }

    private static string Fingerprint(byte[] certificateBytes) =>
        Convert.ToHexString(SHA256.HashData(certificateBytes));

    private static string Digest(byte[] bytes) =>
        Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class TestAuthOptions : AuthenticationSchemeOptions
    {
        public string? UserId { get; set; }
        public string? RoleName { get; set; }
    }

    private sealed class TestAuthHandler : AuthenticationHandler<TestAuthOptions>
    {
        public const string SchemeName = "PE08IntegrationTest";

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
                new("sub", Options.UserId ?? "integration-test-user"),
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
