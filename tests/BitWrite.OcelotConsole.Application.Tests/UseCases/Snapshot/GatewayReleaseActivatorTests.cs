using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Application.Tests.UseCases.Snapshot;

/// <summary>
/// PE-05.05: the Ocelot application runs first, then configuration and plan are
/// published together; failures preserve the previous release.
/// </summary>
public class GatewayReleaseActivatorTests
{
    private static readonly ActiveGatewayRelease ReleaseOne =
        ActiveGatewayRelease.Create("1", """{"Routes":[]}""", Plan());

    private static readonly ActiveGatewayRelease ReleaseTwo =
        ActiveGatewayRelease.Create("2", """{"Routes":[]}""", Plan());

    [Fact]
    public async Task DoesNotPublishWhenOcelotApplicationFails()
    {
        var holder = new TestReleasePublisher();
        var activator = new GatewayReleaseActivator(holder);

        var act = () => activator.ActivateAsync(
            ReleaseOne,
            (_, _) => throw new InvalidOperationException("apply failed"));

        await act.Should().ThrowAsync<InvalidOperationException>();
        holder.Current.Should().BeNull();
    }

    [Fact]
    public async Task PublishesConfigurationAndPlanTogether()
    {
        var holder = new TestReleasePublisher();
        var activator = new GatewayReleaseActivator(holder);
        string? applied = null;

        await activator.ActivateAsync(
            ReleaseOne,
            (configuration, _) =>
            {
                applied = configuration;
                return Task.CompletedTask;
            });

        applied.Should().Be(ReleaseOne.OcelotConfiguration);
        holder.Current.Should().Be(ReleaseOne);
        holder.Current!.PluginExecutionPlan.Should().BeSameAs(ReleaseOne.PluginExecutionPlan);
    }

    [Fact]
    public async Task FailureDuringTransitionPreservesThePreviousRelease()
    {
        var holder = new TestReleasePublisher();
        var activator = new GatewayReleaseActivator(holder);
        await activator.ActivateAsync(ReleaseOne, (_, _) => Task.CompletedTask);

        var act = () => activator.ActivateAsync(
            ReleaseTwo,
            (_, _) => throw new InvalidOperationException("apply failed"));

        await act.Should().ThrowAsync<InvalidOperationException>();
        holder.Current.Should().Be(ReleaseOne);
    }

    private static PluginExecutionPlan Plan() =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            []);

    private sealed class TestReleasePublisher : IActiveGatewayReleasePublisher
    {
        private ActiveGatewayRelease? _current;

        public ActiveGatewayRelease? Current => Volatile.Read(ref _current);

        public ActiveGatewayRelease? Publish(ActiveGatewayRelease release) =>
            Interlocked.Exchange(ref _current, release);
    }
}
