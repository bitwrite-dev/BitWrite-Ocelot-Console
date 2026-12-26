using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Reflection.Emit;
using BitWrite.OcelotConsole.Gateway.Abstractions;
using BitWrite.OcelotConsole.Gateway.Ocelot;
using BitWrite.OcelotConsole.Plugin.Abstractions.Diagnostics;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ocelot.Configuration.Builder;
using Ocelot.Middleware;
using Xunit;

namespace BitWrite.OcelotConsole.Gateway.Ocelot.Tests;

public sealed class RuntimePipelineCompositionTests
{
    [Fact]
    public void ComposeRuntimePipeline_EmptyRegistry_InstallsAllHooksForFutureRuntimePlugins()
    {
        var host = CreateUnitHost();

        var configuration = Compose(host);

        configuration.PreErrorResponderMiddleware.Should().NotBeNull();
        configuration.PreAuthenticationMiddleware.Should().NotBeNull();
        configuration.PreAuthorizationMiddleware.Should().NotBeNull();
        configuration.PreQueryStringBuilderMiddleware.Should().NotBeNull();
    }

    [Fact]
    public void ComposeRuntimePipeline_AssignsEveryOcelotHookWhenOneStageHasMiddleware()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication,
            typeof(OneMiddleware)));

        var configuration = Compose(host);

        configuration.PreAuthenticationMiddleware.Should().NotBeNull();
        configuration.PreErrorResponderMiddleware.Should().NotBeNull();
        configuration.PreAuthorizationMiddleware.Should().NotBeNull();
        configuration.PreQueryStringBuilderMiddleware.Should().NotBeNull();
    }

    [Fact]
    public async Task ComposeRuntimePipeline_OrdersMiddlewaresWithinStageByOrder()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(OneMiddleware), 5));
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(ThreeMiddleware), 2));
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(TwoMiddleware), 0));

        var configuration = Compose(host);
        await InvokeAsync(configuration.PreAuthenticationMiddleware!, host);

        host.Log.Entries.Should().Equal("two", "three", "one");
    }

    [Fact]
    public async Task ComposeRuntimePipeline_OrdersTiedMiddlewaresByTypeNameOrdinal()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(OneMiddleware), 0));
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(FourMiddleware), 0));

        var configuration = Compose(host);
        await InvokeAsync(configuration.PreAuthenticationMiddleware!, host);

        host.Log.Entries.Should().Equal("four", "one");
    }

    [Fact]
    public async Task ComposeRuntimePipeline_SameFullNameTypes_OrderedByAssemblyQualifiedName()
    {
        CompositionCollideLog.Clear();
        var typeA = EmitCollidingMiddleware("CollideAssemblyA", "collide-a");
        var typeB = EmitCollidingMiddleware("CollideAssemblyB", "collide-b");

        typeA.FullName.Should().Be(typeB.FullName);
        typeA.AssemblyQualifiedName.Should().NotBe(typeB.AssemblyQualifiedName);

        var host = CreateUnitHost();

        // Registration order is intentionally reversed relative to the
        // assembly-qualified order, so only the tie-breaker can decide.
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeB, 0));
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeA, 0));

        var configuration = Compose(host);
        await InvokeAsync(configuration.PreAuthenticationMiddleware!, host);

        CompositionCollideLog.Snapshot().Should().Equal("collide-a", "collide-b");
    }

    [Fact]
    public async Task ComposeRuntimePipeline_ComposesIndependentStageChains()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreErrorResponder, typeof(OneMiddleware)));
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreQueryStringBuilder, typeof(FourMiddleware)));

        var configuration = Compose(host);
        await InvokeAsync(configuration.PreErrorResponderMiddleware!, host);
        await InvokeAsync(configuration.PreQueryStringBuilderMiddleware!, host);

        host.Log.Entries.Should().Equal("one", "four");
    }

    [Fact]
    public async Task StageHook_InvokesContinuationExactlyOnce()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(CountingMiddleware)));

        var configuration = Compose(host);
        var calls = 0;
        await InvokeAsync(
            configuration.PreAuthenticationMiddleware!,
            host,
            () =>
            {
                calls++;
                return Task.CompletedTask;
            });

        calls.Should().Be(1);
    }

    [Fact]
    public async Task StageHook_ShortCircuitingMiddleware_SkipsContinuation()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(ShortCircuitMiddleware)));

        var configuration = Compose(host);
        var calls = 0;
        await InvokeAsync(
            configuration.PreAuthenticationMiddleware!,
            host,
            () =>
            {
                calls++;
                return Task.CompletedTask;
            });

        calls.Should().Be(0);
        host.Log.Entries.Should().Equal("short-circuit");
    }

    [Fact]
    public void ComposeRuntimePipeline_InvalidMiddlewareType_ReportsAndThrows()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(NotMiddleware)));

        var configuration = new OcelotPipelineConfiguration();
        Action act = () => host.App.ComposeRuntimePipeline(
            host.Registry.Middleware, configuration, host.Services);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should()
            .Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPipelineMiddleware);
        host.Diagnostics.Diagnostics.Should()
            .Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPipelineMiddleware);
    }

    [Fact]
    public void ComposeRuntimePipeline_AmbiguousInvokeMethods_ReportsAndThrows()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(AmbiguousMiddleware)));

        var configuration = new OcelotPipelineConfiguration();
        Action act = () => host.App.ComposeRuntimePipeline(
            host.Registry.Middleware, configuration, host.Services);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should()
            .Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.InvalidPipelineMiddleware &&
                diagnostic.Message.Contains(nameof(AmbiguousMiddleware)));
        host.Diagnostics.Diagnostics.Should()
            .Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPipelineMiddleware);
    }

    [Fact]
    public void ComposeRuntimePipeline_DuplicateTypeAtSameStage_ReportsAndThrows()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(OneMiddleware), 0));
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(OneMiddleware), 9));

        var configuration = new OcelotPipelineConfiguration();
        Action act = () => host.App.ComposeRuntimePipeline(
            host.Registry.Middleware, configuration, host.Services);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should()
            .Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicatePipelineMiddleware);
        host.Diagnostics.Diagnostics.Should()
            .Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.DuplicatePipelineMiddleware);
    }

    [Fact]
    public void ComposeRuntimePipeline_MiddlewareWithoutPipelineConstructor_ReportsAndThrows()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(BadConstructorMiddleware)));

        var configuration = new OcelotPipelineConfiguration();
        Action act = () => host.App.ComposeRuntimePipeline(
            host.Registry.Middleware, configuration, host.Services);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should()
            .Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPipelineMiddleware);
        host.Diagnostics.Diagnostics.Should()
            .Contain(diagnostic =>
                diagnostic.Code == PluginDiagnosticCodes.InvalidPipelineMiddleware &&
                diagnostic.Message.Contains(nameof(BadConstructorMiddleware)));
    }

    [Fact]
    public void ComposeRuntimePipeline_SameTypeAtDifferentStages_IsAllowed()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(OneMiddleware)));
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthorization, typeof(OneMiddleware)));

        var configuration = Compose(host);

        configuration.PreAuthenticationMiddleware.Should().NotBeNull();
        configuration.PreAuthorizationMiddleware.Should().NotBeNull();
    }

    [Theory]
    [InlineData(GatewayPipelineStage.PreErrorResponder, true)]
    [InlineData(GatewayPipelineStage.PreAuthentication, true)]
    [InlineData(GatewayPipelineStage.PreAuthorization, true)]
    [InlineData(GatewayPipelineStage.PreQueryStringBuilder, true)]
    [InlineData(GatewayPipelineStage.Unspecified, false)]
    public void IsSupportedStage_MapsOnlyVerifiedStages(GatewayPipelineStage stage, bool expected)
    {
        RuntimePipelineCompositionExtensions.IsSupportedStage(stage)
            .Should().Be(expected);
    }

    [Fact]
    public void IsSupportedStage_RejectsUnknownStageValues()
    {
        RuntimePipelineCompositionExtensions.IsSupportedStage((GatewayPipelineStage)99)
            .Should().BeFalse();
    }

    [Fact]
    public void UseBitWriteRuntimePipeline_InvalidRegistration_ThrowsBeforeInstallingPipeline()
    {
        var host = CreateUnitHost();
        host.Registry.AddMiddleware(new RuntimeMiddlewareRegistration(
            GatewayPipelineStage.PreAuthentication, typeof(NotMiddleware)));

        Action act = () => host.App.UseBitWriteRuntimePipeline(host.Registry);

        act.Should().Throw<RuntimePluginRegistrationException>()
            .Which.Diagnostics.Should()
            .Contain(diagnostic => diagnostic.Code == PluginDiagnosticCodes.InvalidPipelineMiddleware);
    }

    [Fact]
    public void UseBitWriteRuntimePipeline_WithoutRegistry_FailsWithInvalidOperation()
    {
        var services = new ServiceCollection();
        using var provider = services.BuildServiceProvider();
        var app = new ApplicationBuilder(provider);

        Action act = () => app.UseBitWriteRuntimePipeline();

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task UseBitWriteRuntimePipeline_RoutesRequestThroughComposedStages()
    {
        using var downstreamHost = new WebHostBuilder().UseEnvironment("Development")
            .UseKestrel(options => options.Listen(IPAddress.Loopback, 0))
            .Configure(app => app.Run(context =>
                context.Response.WriteAsync("downstream-ok")))
            .Build();
        await downstreamHost.StartAsync();

        var port = new Uri(downstreamHost.Services
            .GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()!
            .Addresses.First()).Port;

        var gatewayConfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Routes:0:UpstreamPathTemplate"] = "/api/{everything}",
                ["Routes:0:DownstreamPathTemplate"] = "/values",
                ["Routes:0:DownstreamScheme"] = "http",
                ["Routes:0:DownstreamHostAndPorts:0:Host"] = "127.0.0.1",
                ["Routes:0:DownstreamHostAndPorts:0:Port"] = port.ToString(),
                ["Routes:0:Key"] = "route-a",
            })
            .Build();

        var hostBuilder = new WebHostBuilder().UseEnvironment("Development")
            .ConfigureServices(services =>
            {
                services.AddSingleton<IConfiguration>(gatewayConfiguration);
                services.AddBitWriteGateway(gatewayConfiguration);
                services.AddLogging();
                services.AddSingleton<ExecutionLog>();
            })
            .Configure(app =>
            {
                var registry = app.ApplicationServices
                    .GetRequiredService<RuntimeExtensionRegistry>();
                registry.AddMiddleware(new RuntimeMiddlewareRegistration(
                    GatewayPipelineStage.PreErrorResponder, typeof(OneMiddleware)));
                registry.AddMiddleware(new RuntimeMiddlewareRegistration(
                    GatewayPipelineStage.PreAuthentication, typeof(TwoMiddleware), 0));
                registry.AddMiddleware(new RuntimeMiddlewareRegistration(
                    GatewayPipelineStage.PreAuthentication, typeof(ThreeMiddleware), 5));
                registry.AddMiddleware(new RuntimeMiddlewareRegistration(
                    GatewayPipelineStage.PreQueryStringBuilder, typeof(FourMiddleware)));

                // One release is captured for each request at admission; the
                // stages dispatch from it.
                var plan = PluginExecutionPlan.Create(
                    PluginExecutionPlan.CurrentContractVersion,
                    "gateway-deployment-1",
                    [],
                    [new ServiceRoutePluginPlan("route-a", [])]);
                var release = ActiveGatewayRelease.Create("1", "{}", plan);
                var execution = new ActiveReleaseExecution(
                    release,
                    new PluginDispatchChainFactory(app.ApplicationServices, registry.Middleware).Create(release));

                app.Use((context, next) =>
                {
                    context.RequestServices.GetRequiredService<RequestReleaseScope>().Assign(execution);
                    return next(context);
                });

                app.UseBitWriteRuntimePipeline().GetAwaiter().GetResult();
            });

        using var server = new TestServer(hostBuilder);
        var response = await server.CreateClient().GetAsync("/api/values");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("downstream-ok");
        server.Services.GetRequiredService<ExecutionLog>().Entries.Should()
            .Equal("one", "two", "three", "four");
    }

    private static UnitHost CreateUnitHost()
    {
        var services = new ServiceCollection();
        services.AddSingleton<ExecutionLog>();
        services.AddSingleton<RuntimeDiagnostics>();
        services.AddSingleton<IRuntimeDiagnostics>(
            provider => provider.GetRequiredService<RuntimeDiagnostics>());
        services.AddSingleton<RuntimeExtensionRegistry>();
        services.AddScoped<RequestReleaseScope>();
        var provider = services.BuildServiceProvider();

        return new UnitHost(
            new ApplicationBuilder(provider),
            provider.GetRequiredService<RuntimeExtensionRegistry>(),
            provider.GetRequiredService<IRuntimeDiagnostics>(),
            provider.GetRequiredService<ExecutionLog>(),
            provider);
    }

    private static OcelotPipelineConfiguration Compose(UnitHost host)
    {
        var configuration = new OcelotPipelineConfiguration();
        host.App.ComposeRuntimePipeline(
            host.Registry.Middleware, configuration, host.Services);
        return configuration;
    }

    private static Task InvokeAsync(
        Func<HttpContext, Func<Task>, Task> hook,
        UnitHost host) =>
        InvokeAsync(hook, host, () => Task.CompletedTask);

    private static async Task InvokeAsync(
        Func<HttpContext, Func<Task>, Task> hook,
        UnitHost host,
        Func<Task> next)
    {
        using var scope = host.Services.CreateScope();

        // Every request runs under one captured release; the hook dispatches
        // from it rather than from any startup-time plan.
        var execution = PrepareExecution(host, "route-a");
        scope.ServiceProvider.GetRequiredService<RequestReleaseScope>().Assign(execution);

        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

        // Ocelot's Multiplexing middleware sets the singular DownstreamRoute
        // before the route-aware hooks run.
        context.Items.UpsertDownstreamRoute(
            new DownstreamRouteBuilder().WithKey("route-a").Build());

        await hook(context, next);
    }

    private static ActiveReleaseExecution PrepareExecution(UnitHost host, params string[] routeKeys)
    {
        var plan = PluginExecutionPlan.Create(
            PluginExecutionPlan.CurrentContractVersion,
            "gateway-deployment-1",
            [],
            routeKeys.Select(routeKey => new ServiceRoutePluginPlan(routeKey, [])));

        var release = ActiveGatewayRelease.Create("1", "{}", plan);
        var factory = new PluginDispatchChainFactory(host.Services, host.Registry.Middleware);

        return new ActiveReleaseExecution(release, factory.Create(release));
    }

    private sealed record UnitHost(
        ApplicationBuilder App,
        RuntimeExtensionRegistry Registry,
        IRuntimeDiagnostics Diagnostics,
        ExecutionLog Log,
        IServiceProvider Services);

    private sealed class ExecutionLog
    {
        public ConcurrentQueue<string> Entries { get; } = new();
    }

    private sealed class OneMiddleware(RequestDelegate next, ExecutionLog log)
    {
        public Task InvokeAsync(HttpContext context)
        {
            log.Entries.Enqueue("one");
            return next(context);
        }
    }

    private sealed class TwoMiddleware(RequestDelegate next, ExecutionLog log)
    {
        public Task InvokeAsync(HttpContext context)
        {
            log.Entries.Enqueue("two");
            return next(context);
        }
    }

    private sealed class ThreeMiddleware(RequestDelegate next, ExecutionLog log)
    {
        public Task InvokeAsync(HttpContext context)
        {
            log.Entries.Enqueue("three");
            return next(context);
        }
    }

    private sealed class FourMiddleware(RequestDelegate next, ExecutionLog log)
    {
        public Task InvokeAsync(HttpContext context)
        {
            log.Entries.Enqueue("four");
            return next(context);
        }
    }

    private sealed class NotMiddleware;

    private sealed class BadConstructorMiddleware(string notPartOfThePipeline)
    {
        public Task InvokeAsync(HttpContext context)
        {
            _ = notPartOfThePipeline;
            return Task.CompletedTask;
        }
    }

    private sealed class AmbiguousMiddleware(RequestDelegate next)
    {
        public Task Invoke(HttpContext context) => next(context);

        public Task InvokeAsync(HttpContext context) => next(context);
    }

    private sealed class CountingMiddleware(RequestDelegate next)
    {
        public Task InvokeAsync(HttpContext context) => next(context);
    }

    private sealed class ShortCircuitMiddleware(RequestDelegate next, ExecutionLog log)
    {
        public Task InvokeAsync(HttpContext context)
        {
            _ = next;
            log.Entries.Enqueue("short-circuit");
            return Task.CompletedTask;
        }
    }

    private static Type EmitCollidingMiddleware(string assemblyName, string tag)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName(assemblyName),
            AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule(assemblyName);
        var type = module.DefineType(
            "BitWrite.CollidingMiddleware",
            TypeAttributes.Public | TypeAttributes.Class);

        var nextField = type.DefineField(
            "_next", typeof(RequestDelegate), FieldAttributes.Private);

        var constructor = type.DefineConstructor(
            MethodAttributes.Public,
            CallingConventions.Standard,
            [typeof(RequestDelegate)]);
        var constructorIl = constructor.GetILGenerator();
        constructorIl.Emit(OpCodes.Ldarg_0);
        constructorIl.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        constructorIl.Emit(OpCodes.Ldarg_0);
        constructorIl.Emit(OpCodes.Ldarg_1);
        constructorIl.Emit(OpCodes.Stfld, nextField);
        constructorIl.Emit(OpCodes.Ret);

        var invoke = type.DefineMethod(
            "InvokeAsync",
            MethodAttributes.Public | MethodAttributes.HideBySig,
            typeof(Task),
            [typeof(HttpContext)]);
        var invokeIl = invoke.GetILGenerator();
        invokeIl.Emit(OpCodes.Ldstr, tag);
        invokeIl.Emit(OpCodes.Call, typeof(CompositionCollideLog)
            .GetMethod(nameof(CompositionCollideLog.Add))!);
        invokeIl.Emit(OpCodes.Ldarg_0);
        invokeIl.Emit(OpCodes.Ldfld, nextField);
        invokeIl.Emit(OpCodes.Ldarg_1);
        invokeIl.Emit(OpCodes.Callvirt, typeof(RequestDelegate).GetMethod("Invoke")!);
        invokeIl.Emit(OpCodes.Ret);

        return type.CreateType()!;
    }
}

public static class CompositionCollideLog
{
    private static readonly ConcurrentQueue<string> Tags = new();

    public static void Add(string tag) => Tags.Enqueue(tag);

    public static string[] Snapshot() => Tags.ToArray();

    public static void Clear()
    {
        while (Tags.TryDequeue(out _))
        {
        }
    }
}
