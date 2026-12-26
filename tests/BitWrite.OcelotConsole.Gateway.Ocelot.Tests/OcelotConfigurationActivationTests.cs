using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ocelot.Configuration;
using Ocelot.Configuration.Creator;
using Ocelot.Configuration.File;
using Ocelot.Configuration.Repository;
using Ocelot.Responses;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

/// <summary>
/// PE-05.05 G2: the Gate may reopen only once Ocelot's active internal
/// configuration is the candidate.
/// </summary>
public sealed class OcelotConfigurationActivationTests : IDisposable
{
    private readonly ServiceProvider _provider;
    private readonly IInternalConfigurationCreator _creator;

    public OcelotConfigurationActivationTests()
    {
        var configuration = new ConfigurationBuilder().Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddBitWriteGateway(configuration);
        services.AddLogging();

        _provider = services.BuildServiceProvider();
        _creator = _provider.GetRequiredService<IInternalConfigurationCreator>();
    }

    public void Dispose() => _provider.Dispose();

    [Fact]
    public async Task ConfirmsWhenTheActiveConfigurationMatches()
    {
        var file = Candidate();
        var expected = await CreateAsync(file);
        var activation = new OcelotConfigurationActivation(new FakeRepository(expected), _creator);

        var confirmed = await activation.WaitForActiveConfigurationAsync(
            file, TimeSpan.FromSeconds(2));

        confirmed.Should().BeTrue();
    }

    [Fact]
    public async Task DoesNotConfirmADifferentActiveConfiguration()
    {
        var file = Candidate();
        var different = await CreateAsync(Candidate(routeKey: "route-other"));
        var activation = new OcelotConfigurationActivation(new FakeRepository(different), _creator);

        var confirmed = await activation.WaitForActiveConfigurationAsync(
            file, TimeSpan.FromMilliseconds(150));

        confirmed.Should().BeFalse();
    }

    [Fact]
    public async Task ConfirmsAfterTheActiveConfigurationChanges()
    {
        var file = Candidate();
        var different = await CreateAsync(Candidate(routeKey: "route-other"));
        var expected = await CreateAsync(file);
        var activation = new OcelotConfigurationActivation(
            new FakeRepository(different, expected),
            _creator);

        var confirmed = await activation.WaitForActiveConfigurationAsync(
            file, TimeSpan.FromSeconds(2));

        confirmed.Should().BeTrue();
    }

    [Fact]
    public async Task SignatureCoversRoutingFields()
    {
        var first = await CreateAsync(Candidate(routeKey: "route-a"));
        var second = await CreateAsync(Candidate(routeKey: "route-b"));

        var firstSignature = OcelotConfigurationActivation.Signature(first);
        firstSignature.Should().NotBe(OcelotConfigurationActivation.Signature(second));
        firstSignature.Should().Be(OcelotConfigurationActivation.Signature(first));
        firstSignature.Should().Contain("route-a");
    }

    private async Task<IInternalConfiguration> CreateAsync(FileConfiguration file)
    {
        var response = await _creator.Create(file);
        response.IsError.Should().BeFalse();
        return response.Data;
    }

    private static FileConfiguration Candidate(string routeKey = "route-a") => new()
    {
        GlobalConfiguration = new FileGlobalConfiguration
        {
            BaseUrl = "http://localhost",
            RequestIdKey = "X-Request-Id",
        },
        Routes =
        [
            new FileRoute
            {
                UpstreamPathTemplate = "/orders",
                DownstreamPathTemplate = "/orders",
                DownstreamScheme = "http",
                DownstreamHostAndPorts = [new FileHostAndPort { Host = "localhost", Port = 5000 }],
                UpstreamHttpMethod = ["Get"],
                Key = routeKey,
            },
        ],
    };

    private sealed class FakeRepository : IInternalConfigurationRepository
    {
        private readonly Queue<Response<IInternalConfiguration>> _responses;

        public FakeRepository(params IInternalConfiguration[] configurations) =>
            _responses = new Queue<Response<IInternalConfiguration>>(
                configurations.Select(configuration =>
                    (Response<IInternalConfiguration>)new OkResponse<IInternalConfiguration>(configuration)));

        public Response<IInternalConfiguration> Get() =>
            _responses.Count > 1 ? _responses.Dequeue() : _responses.Peek();

        public Response AddOrReplace(IInternalConfiguration configuration) =>
            throw new NotSupportedException();
    }
}
