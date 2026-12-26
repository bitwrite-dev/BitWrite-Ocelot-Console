using System.Collections.Concurrent;
using System.Net;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ocelot.gateway.node1.Activation;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Tests.Activation;
#pragma warning disable ASPDEPR008, ASPDEPR004 // Obsolete IWebHost/WebHostBuilder APIs needed for TestServer infrastructure; .NET 10 migration tracked separately

/// <summary>
/// PE-05.05: admission, bounded waiting, drain, and the request-processing
/// boundary of the Request Gate.
/// </summary>
public class RequestGateTests
{
    [Fact]
    public async Task OpenGate_AdmitsImmediately()
    {
        var gate = new RequestGate();

        using var lease = await gate.EnterAsync();

        gate.ActiveCount.Should().Be(1);
        gate.IsOpen.Should().BeTrue();
    }

    [Fact]
    public async Task ClosedGate_MakesNewRequestsWaitUntilReopened()
    {
        var gate = new RequestGate();
        var admitted = await gate.EnterAsync();
        var drain = gate.DrainAsync(TimeSpan.FromSeconds(5));
        await drain;

        var waiting = gate.EnterAsync();
        waiting.IsCompleted.Should().BeFalse();
        gate.WaitingCount.Should().Be(1);

        gate.Open();

        using var lease = await waiting;
        lease.Should().NotBeNull();
        admitted.Dispose();
    }

    [Fact]
    public async Task QueueCapacity_IsEnforced()
    {
        var gate = new RequestGate(capacity: 1);
        var admitted = await gate.EnterAsync();
        await gate.DrainAsync(TimeSpan.FromSeconds(5));

        var waiting = gate.EnterAsync();
        waiting.IsCompleted.Should().BeFalse();

        var act = () => gate.EnterAsync();
        (await act.Should().ThrowAsync<RequestGateRejectedException>())
            .Which.Rejection.Should().Be(RequestGateRejection.Capacity);

        gate.Open();
        (await waiting).Dispose();
        admitted.Dispose();
    }

    [Fact]
    public async Task WaitTimeout_IsEnforced()
    {
        var gate = new RequestGate(waitTimeout: TimeSpan.FromMilliseconds(50));
        var admitted = await gate.EnterAsync();
        await gate.DrainAsync(TimeSpan.FromSeconds(5));

        var act = () => gate.EnterAsync();

        (await act.Should().ThrowAsync<RequestGateRejectedException>())
            .Which.Rejection.Should().Be(RequestGateRejection.Timeout);
        gate.WaitingCount.Should().Be(0);

        gate.Open();
        admitted.Dispose();
    }

    [Fact]
    public async Task Cancellation_IsHandled()
    {
        var gate = new RequestGate();
        var admitted = await gate.EnterAsync();
        await gate.DrainAsync(TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource();

        var waiting = gate.EnterAsync(cancellation.Token);
        cancellation.Cancel();

        await FluentActions.Awaiting(() => waiting).Should().ThrowAsync<OperationCanceledException>();
        gate.WaitingCount.Should().Be(0);

        gate.Open();
        admitted.Dispose();
    }

    [Fact]
    public async Task Drain_WaitsForAdmittedRequests()
    {
        var gate = new RequestGate();
        var lease = await gate.EnterAsync();

        var drain = gate.DrainAsync(TimeSpan.FromSeconds(5));
        drain.IsCompleted.Should().BeFalse();

        lease.Dispose();

        (await drain).Should().BeTrue();
        gate.IsOpen.Should().BeFalse();
        gate.Open();
    }

    [Fact]
    public async Task Drain_TimesOutWhenRequestsDoNotFinish()
    {
        var gate = new RequestGate();
        var lease = await gate.EnterAsync();

        var drained = await gate.DrainAsync(TimeSpan.FromMilliseconds(50));

        drained.Should().BeFalse();
        gate.IsOpen.Should().BeFalse();

        gate.Open();
        lease.Dispose();
    }

    [Fact]
    public async Task Drain_WithoutAdmittedRequests_CompletesImmediately()
    {
        var gate = new RequestGate();

        (await gate.DrainAsync(TimeSpan.FromSeconds(5))).Should().BeTrue();
    }

    [Fact]
    public async Task Middleware_AdmitsWhenOpen_AndWaitsWhileClosed()
    {
        var gate = new RequestGate();
        using var server = CreateServer(gate);
        var client = server.CreateClient();

        (await client.GetAsync("/ping")).StatusCode.Should().Be(HttpStatusCode.OK);

        var admitted = await gate.EnterAsync();
        _ = gate.DrainAsync(TimeSpan.FromSeconds(5));
        await WaitUntil(() => !gate.IsOpen);

        var waiting = client.GetAsync("/ping");
        waiting.IsCompleted.Should().BeFalse();

        gate.Open();
        admitted.Dispose();

        (await waiting).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Middleware_ReportsServiceUnavailableWhenCapacityIsExhausted()
    {
        var gate = new RequestGate(capacity: 1, waitTimeout: TimeSpan.FromSeconds(5));
        using var server = CreateServer(gate);
        var client = server.CreateClient();

        var admitted = await gate.EnterAsync();
        _ = gate.DrainAsync(TimeSpan.FromSeconds(5));
        await WaitUntil(() => !gate.IsOpen);

        var waiting = client.GetAsync("/ping");
        await WaitUntil(() => gate.WaitingCount == 1);

        var rejected = await client.GetAsync("/ping");

        rejected.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

        gate.Open();
        admitted.Dispose();
        (await waiting).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Admission_CapturesTheCurrentExecutionForTheRequest()
    {
        var gate = new RequestGate();
        var releases = ActiveReleases();
        ActiveReleaseExecution? observed = null;
        using var server = CreateServer(
            gate,
            releases,
            afterGate: (context, next) =>
            {
                observed = context.RequestServices.GetRequiredService<RequestReleaseScope>().Execution;
                return next(context);
            });

        (await server.CreateClient().GetAsync("/ping")).StatusCode.Should().Be(HttpStatusCode.OK);

        observed.Should().BeSameAs(releases.Current);
    }

    [Fact]
    public async Task MissingActiveExecution_FailsClosed()
    {
        var gate = new RequestGate();
        var reached = false;
        using var server = CreateServer(
            gate,
            new ReleaseDispatchCache(),
            afterGate: (context, next) =>
            {
                reached = true;
                return next(context);
            });

        var response = await server.CreateClient().GetAsync("/ping");

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        reached.Should().BeFalse();
        gate.ActiveCount.Should().Be(0);
    }

    [Fact]
    public async Task FailedCapture_DoesNotLeakTheLease()
    {
        var gate = new RequestGate();
        var releases = ActiveReleases();
        using var server = CreateServer(
            gate,
            releases,
            beforeGate: context =>
                context.RequestServices.GetRequiredService<RequestReleaseScope>()
                    .Assign(releases.Current!));

        var act = () => server.CreateClient().GetAsync("/ping");

        await act.Should().ThrowAsync<InvalidOperationException>();
        gate.ActiveCount.Should().Be(0);
    }

    [Fact]
    public async Task GateClosureAndAdmission_CannotBypassTheDrainBoundary()
    {
        var gate = new RequestGate();
        var releases = ActiveReleases("A");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var observed = new ConcurrentDictionary<string, string>();

        using var server = CreateServer(
            gate,
            releases,
            afterGate: async (context, next) =>
            {
                var scope = context.RequestServices.GetRequiredService<RequestReleaseScope>();
                observed[context.Request.Query["id"]!] = scope.Execution!.Release.SnapshotVersion;
                if (context.Request.Query["id"] == "first")
                {
                    entered.TrySetResult();
                    await finish.Task;
                }

                await next(context);
            });
        var client = server.CreateClient();

        var first = client.GetAsync("/ping?id=first");
        await entered.Task;

        // Activation closes the gate and waits for the admitted request.
        var drain = gate.DrainAsync(TimeSpan.FromSeconds(5));
        drain.IsCompleted.Should().BeFalse();

        // Even if a new execution were published now, the admitted request
        // already captured A and the next request cannot enter.
        Publish(releases, "B");
        var second = client.GetAsync("/ping?id=second");
        second.IsCompleted.Should().BeFalse();

        finish.TrySetResult();
        (await first).StatusCode.Should().Be(HttpStatusCode.OK);
        (await drain).Should().BeTrue();

        gate.Open();
        (await second).StatusCode.Should().Be(HttpStatusCode.OK);

        observed["first"].Should().Be("A");
        observed["second"].Should().Be("B");
    }

    private static TestServer CreateServer(
        RequestGate gate,
        ReleaseDispatchCache? releases = null,
        Action<HttpContext>? beforeGate = null,
        Func<HttpContext, RequestDelegate, Task>? afterGate = null) =>
        new(new WebHostBuilder()
            .ConfigureServices(services =>
            {
                services.AddSingleton(gate);
                services.AddSingleton(releases ?? ActiveReleases());
                services.AddScoped<RequestReleaseScope>();
                services.AddRouting();
            })
            .Configure(app =>
            {
                if (beforeGate is not null)
                {
                    app.Use((context, next) =>
                    {
                        beforeGate(context);
                        return next(context);
                    });
                }

                app.UseRequestGate();

                if (afterGate is not null)
                {
                    app.Use(afterGate);
                }

                app.UseRouting();
                app.UseEndpoints(endpoints => endpoints.MapGet("/ping", () => "pong"));
            }));

    /// <summary>An active release A, with no stage chains.</summary>
    private static ReleaseDispatchCache ActiveReleases(string version = "A")
    {
        var cache = new ReleaseDispatchCache();
        Publish(cache, version);
        return cache;
    }

    private static ActiveReleaseExecution Publish(ReleaseDispatchCache cache, string version)
    {
        var plan = BitWrite.OcelotConsole.Gateway.Abstractions.PluginExecutionPlan.Create(
            BitWrite.OcelotConsole.Gateway.Abstractions.PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            []);
        var release = ActiveGatewayRelease.Create(version, "{}", plan);
        var execution = new ActiveReleaseExecution(
            release,
            new ReleaseDispatchChains(
                release,
                new Dictionary<GatewayPipelineStage, ReleaseStageChains>()));
        cache.Activate(execution);
        return execution;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 100 && !condition(); attempt++)
        {
            await Task.Delay(10);
        }
    }
}
