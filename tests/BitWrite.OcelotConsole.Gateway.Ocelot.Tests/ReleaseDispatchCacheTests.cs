using System.Collections.Concurrent;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;
#pragma warning disable ASPDEPR008, ASPDEPR004

/// <summary>
/// PE-05.05 G1: a release and its dispatch chains are published as one
/// immutable execution, with bounded retention and recovery.
/// </summary>
public sealed class ReleaseDispatchCacheTests
{
    [Fact]
    public void Activate_PublishesReleaseAndChainsTogether()
    {
        var cache = new ReleaseDispatchCache();
        var execution = Execution("1");

        cache.Activate(execution);

        cache.Current.Should().BeSameAs(execution);
        cache.Current!.Chains.Release.Should().BeSameAs(cache.Current.Release);
    }

    [Fact]
    public void Activate_KeepsThePreviousExecutionAsLastKnownGood()
    {
        var cache = new ReleaseDispatchCache();
        var first = Execution("1");
        var second = Execution("2");

        cache.Activate(first);
        cache.Activate(second);

        cache.Current.Should().BeSameAs(second);
        cache.LastKnownGood.Should().BeSameAs(first);
    }

    [Fact]
    public void Restore_ReturnsToTheLastKnownGood()
    {
        var cache = new ReleaseDispatchCache();
        var first = Execution("1");
        cache.Activate(first);
        cache.Activate(Execution("2"));

        cache.Restore().Should().BeTrue();

        cache.Current.Should().BeSameAs(first);
    }

    [Fact]
    public void Restore_WithoutLastKnownGood_ReportsFailure()
    {
        var cache = new ReleaseDispatchCache();

        cache.Restore().Should().BeFalse();
        cache.Current.Should().BeNull();
    }

    [Fact]
    public void ReadersNeverObserveAReleaseWithAnotherReleasesChains()
    {
        var cache = new ReleaseDispatchCache();
        var first = Execution("1");
        var second = Execution("2");
        cache.Activate(first);

        var observed = new ConcurrentBag<ActiveReleaseExecution>();
        var stop = 0;

        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (Volatile.Read(ref stop) == 0)
            {
                var current = cache.Current;
                if (current is not null)
                {
                    observed.Add(current);
                }
            }
        })).ToArray();

        var writer = Task.Run(() =>
        {
            for (var index = 0; index < 2000; index++)
            {
                cache.Activate(index % 2 == 0 ? second : first);
            }

            Volatile.Write(ref stop, 1);
        });

        Task.WaitAll([writer, .. readers]);

        observed.Should().OnlyContain(execution =>
            ReferenceEquals(execution.Release, execution.Chains.Release));
        observed.Should().OnlyContain(execution =>
            (execution.Release.SnapshotVersion == "1" && execution.Chains.Release.SnapshotVersion == "1") ||
            (execution.Release.SnapshotVersion == "2" && execution.Chains.Release.SnapshotVersion == "2"));
    }

    [Fact]
    public void RequestReleaseScope_AssignsTheReleaseOnce()
    {
        var scope = new RequestReleaseScope();
        var execution = Execution("1");

        scope.Assign(execution);

        scope.Execution.Should().BeSameAs(execution);
        var act = () => scope.Assign(Execution("2"));
        act.Should().Throw<InvalidOperationException>();
        scope.Execution.Should().BeSameAs(execution);
    }

    private static ActiveReleaseExecution Execution(string version)
    {
        var release = ActiveGatewayRelease.Create(version, "{}", Plan());
        return new ActiveReleaseExecution(
            release,
            new ReleaseDispatchChains(
                release,
                new Dictionary<GatewayPipelineStage, ReleaseStageChains>()));
    }

    private static PluginExecutionPlan Plan() =>
        PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            []);
}
