using System.Collections.Concurrent;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

/// <summary>
/// PE-05.05: Ocelot configuration and the Plugin Execution Plan switch as one
/// release, and a failed activation preserves the previous one.
/// </summary>
public sealed class ActiveGatewayReleaseHolderTests
{
    private static readonly ActiveGatewayRelease ReleaseOne =
        ActiveGatewayRelease.Create("1", """{"Routes":[]}""", Plan());

    private static readonly ActiveGatewayRelease ReleaseTwo =
        ActiveGatewayRelease.Create("2", """{"Routes":[]}""", Plan());

    [Fact]
    public void Publish_ReturnsThePreviousRelease()
    {
        var holder = new ActiveGatewayReleaseHolder();

        holder.Publish(ReleaseOne).Should().BeNull();
        holder.Publish(ReleaseTwo).Should().Be(ReleaseOne);
        holder.Current.Should().Be(ReleaseTwo);
    }

    [Fact]
    public void PlanProviderReadsThePlanOfTheActiveRelease()
    {
        var holder = new ActiveGatewayReleaseHolder();
        holder.Publish(ReleaseOne);

        IPluginExecutionPlanProvider provider = holder;

        provider.Current.Should().BeSameAs(ReleaseOne.PluginExecutionPlan);
    }

    [Fact]
    public void ReadersNeverObserveAMixedRelease()
    {
        var holder = new ActiveGatewayReleaseHolder();
        holder.Publish(ReleaseOne);

        var observed = new ConcurrentBag<ActiveGatewayRelease>();
        using var readersReady = new CountdownEvent(4);
        using var start = new ManualResetEventSlim();
        var stop = 0;

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            readersReady.Signal();
            start.Wait();

            // Always take at least one sample after the coordinated start.
            do
            {
                var current = holder.Current;
                if (current is not null)
                {
                    observed.Add(current);
                }
            }
            while (Volatile.Read(ref stop) == 0);
        })).ToArray();

        var writer = Task.Run(() =>
        {
            readersReady.Wait();
            start.Set();

            for (var index = 0; index < 2000; index++)
            {
                holder.Publish(index % 2 == 0 ? ReleaseTwo : ReleaseOne);
            }

            Volatile.Write(ref stop, 1);
        });

        Task.WaitAll([writer, .. readers]);

        // Every observed release is complete: its identity, configuration and
        // plan belong to the same release, never a mixture.
        observed.Should().OnlyContain(release =>
            release.Equals(ReleaseOne) || release.Equals(ReleaseTwo));
        observed.Should().OnlyContain(release =>
            (release.SnapshotVersion == "1" && release.PluginExecutionPlan.Equals(ReleaseOne.PluginExecutionPlan)) ||
            (release.SnapshotVersion == "2" && release.PluginExecutionPlan.Equals(ReleaseTwo.PluginExecutionPlan)));
    }

    [Fact]
    public void Restart_RepublishesTheSameConsistentRelease()
    {
        // A restart reconstructs the release from the same persisted Snapshot;
        // the identity is deterministic.
        var beforeRestart = new ActiveGatewayReleaseHolder();
        beforeRestart.Publish(ReleaseOne);

        var afterRestart = new ActiveGatewayReleaseHolder();
        afterRestart.Publish(ActiveGatewayRelease.Create("1", """{"Routes":[]}""", Plan()));

        afterRestart.Current!.Should().Be(beforeRestart.Current);
        afterRestart.Current!.OcelotConfiguration
            .Should().Be(beforeRestart.Current!.OcelotConfiguration);
    }

    private static PluginExecutionPlan Plan() =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            []);
}
