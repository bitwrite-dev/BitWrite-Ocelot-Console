using FluentAssertions;
using Microsoft.Extensions.Configuration;
using ocelot.gateway.node1.Configuration;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Tests.Configuration;

/// <summary>
/// The environment a node serves and the independent Ocelot configuration source.
/// </summary>
/// <remarks>
/// The environment selects Redis publication data; Ocelot always loads the same
/// ocelot.json regardless of the ASP.NET hosting environment.
/// </remarks>
public class PublishedEnvironmentTests
{
    private static IConfiguration Configuration(
        params (string Key, string Value)[] settings) =>
        Configuration(includeGatewayId: true, settings);

    private static IConfiguration Configuration(
        bool includeGatewayId,
        params (string Key, string Value)[] settings)
    {
        var values = settings.ToDictionary(pair => pair.Key, pair => pair.Value);
        if (includeGatewayId)
        {
            values.TryAdd(
                "Gateway:GatewayId",
                "11111111-1111-1111-1111-111111111111");
        }

        return new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair =>
                new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();
    }

    [Fact]
    public void MissingEnvironmentIsRejected()
    {
        var act = () => PublishedEnvironment.FromConfiguration(Configuration());

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Gateway:Environment*");
    }

    [Fact]
    public void ReadsTheProvisionedGatewayIdentity()
    {
        var environment = PublishedEnvironment.FromConfiguration(
            Configuration(("Gateway:Environment", "Production")));

        environment.GatewayId.Should().Be("11111111-1111-1111-1111-111111111111");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-guid")]
    public void MissingOrInvalidGatewayIdentityIsRejected(string? value)
    {
        var configuration = value is null
            ? Configuration(includeGatewayId: false)
            : Configuration(("Gateway:GatewayId", value));

        var act = () => PublishedEnvironment.FromConfiguration(configuration);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Gateway:GatewayId*");
    }

    [Fact]
    public void ReadsTheEnvironmentFromConfiguration()
    {
        var environment = PublishedEnvironment.FromConfiguration(
            Configuration(("Gateway:Environment", "staging")));

        environment.FileBaseName.Should().Be("staging");
        environment.ConfigurationFile.Should().Be("ocelot.json");
        environment.SnapshotKey("7").Should().Be("ocelot:snapshot:staging:7");
        environment.RuntimeCurrentKey().Should().Be("ocelot:runtime:current:staging");
    }

    [Fact]
    public void AlsoReadsTheEnvironmentVariableSpelling()
    {
        // A container is started with one line, and asking an operator to build a
        // configuration tree for that is a way to be ignored.
        var environment = PublishedEnvironment.FromConfiguration(
            Configuration(("GATEWAY_ENVIRONMENT", "development")));

        environment.KeySegment.Should().Be("development");
    }

    [Fact]
    public void TheKeyIsTheNormalisedNameTheControlPlaneUses()
    {
        // The control plane lower-cases environment names and keys its data on that,
        // so a node configured "Production" that looked up "Production" would find
        // nothing published and say so as if it were true.
        var environment = PublishedEnvironment.For("Production");

        environment.KeySegment.Should().Be("production");
        environment.FileBaseName.Should().Be("Production");
        environment.SnapshotKey("9").Should().Be("ocelot:snapshot:production:9");
    }

    [Fact]
    public void BlankEnvironmentIsRejected()
    {
        var act = () => PublishedEnvironment.FromConfiguration(
            Configuration(("Gateway:Environment", "   ")));

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*Gateway:Environment*");
    }

    [Fact]
    public void AcceptsEitherSpellingOfItsOwnEnvironmentAndRefusesAnother()
    {
        var environment = PublishedEnvironment.For("Production");

        // The control plane serialises the name in different casings, and a node
        // that refused one spelling would ignore a publication of its own.
        environment.Matches("Production").Should().BeTrue();
        environment.Matches("production").Should().BeTrue();
        environment.Matches(null).Should().BeTrue();

        // Another environment's publication is refused — that refusal is the
        // cross-environment leak isolation exists to prevent.
        environment.Matches("staging").Should().BeFalse();
        environment.Matches("Staging").Should().BeFalse();
    }

    [Fact]
    public void CreatesTheSingleSafeOcelotFileWhenMissing()
    {
        // Ocelot reads the file as required at startup, so a node configured for an
        // environment whose file was never shipped would fail to start over a name.
        var directory = Directory.CreateTempSubdirectory("published-env-").FullName;
        try
        {
            var environment = PublishedEnvironment.For("Development");

            PublishedEnvironment.EnsureConfigurationFile(directory, environment);

            File.Exists(Path.Combine(directory, "ocelot.json")).Should().BeTrue();
            File.ReadAllText(Path.Combine(directory, "ocelot.json")).Should().Contain("\"Routes\":[]");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void LeavesThePublishedOcelotFileAlreadyThereAlone()
    {
        // A startup seed must never overwrite the current published configuration.
        var directory = Directory.CreateTempSubdirectory("published-env-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "ocelot.json"), "{\"Routes\":[{\"Key\":\"live\"}]}");
            var environment = PublishedEnvironment.For("Production");

            PublishedEnvironment.EnsureConfigurationFile(directory, environment);

            File.ReadAllText(Path.Combine(directory, "ocelot.json"))
                .Should().Be("{\"Routes\":[{\"Key\":\"live\"}]}");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void SeedsAnEmptySafeFileWhenNoOcelotFileExists()
    {
        var directory = Directory.CreateTempSubdirectory("published-env-").FullName;
        try
        {
            var environment = PublishedEnvironment.For("Staging");

            // The node can start with a safe empty configuration until its first publication.
            PublishedEnvironment.EnsureConfigurationFile(directory, environment);

            File.Exists(Path.Combine(directory, "ocelot.json")).Should().BeTrue();
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void OcelotConfigurationSourceIsAlwaysTheSinglePublishedFile(string hostingEnvironment)
    {
        var directory = Directory.CreateTempSubdirectory("ocelot-source-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "ocelot.json"),
                """{"Routes":[{"Key":"published"}],"GlobalConfiguration":{}}""");
            File.WriteAllText(Path.Combine(directory, $"ocelot.{hostingEnvironment}.json"),
                """{"Routes":[{"Key":"environment-specific"}],"GlobalConfiguration":{}}""");

            var configuration = new ConfigurationBuilder();
            PublishedEnvironment.AddOcelotConfiguration(configuration, directory);

            configuration.Build()["Routes:0:Key"].Should().Be("published");
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
