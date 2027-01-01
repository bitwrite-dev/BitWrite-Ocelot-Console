using System.Globalization;
using System.Text;
using Ocelot.Configuration;
using Ocelot.Configuration.Creator;
using Ocelot.Configuration.File;
using Ocelot.Configuration.Repository;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Confirms that Ocelot's active internal configuration is the candidate one.
/// </summary>
/// <remarks>
/// Writing the file and activating the change token do not prove activation:
/// Ocelot's <c>FileConfigurationPoller</c> replaces the internal configuration
/// asynchronously on its own timer. The only reliable evidence is Ocelot's own
/// active repository, which is what request processing reads.
/// </remarks>
public interface IOcelotConfigurationActivation
{
    /// <summary>
    /// Validates a candidate with Ocelot's own configuration creator without
    /// waiting for it to become active or changing the active repository.
    /// Call this before closing the Gateway Request Gate.
    /// </summary>
    Task<IReadOnlyList<string>> ValidateConfigurationAsync(
        FileConfiguration candidate,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Waits until the active internal configuration matches
    /// <paramref name="expected"/> or the timeout expires.
    /// </summary>
    /// <returns><see langword="true"/> when the candidate is confirmed active.</returns>
    Task<bool> WaitForActiveConfigurationAsync(
        FileConfiguration expected,
        TimeSpan timeout,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Ocelot 20.0.0 activation acknowledgement backed by
/// <see cref="IInternalConfigurationRepository"/>.
/// </summary>
/// <remarks>
/// The expected internal configuration is produced by Ocelot's own
/// <see cref="IInternalConfigurationCreator"/> from the candidate file
/// configuration, so both sides are compared in Ocelot's terms. The comparison
/// signature covers every routing-relevant field Ocelot exposes, not just route
/// counts or keys. The repository carries no Snapshot identity; the association
/// between Snapshot, artifact, and active configuration is established by the
/// caller that wrote the candidate artifact.
/// </remarks>
public sealed class OcelotConfigurationActivation : IOcelotConfigurationActivation
{
    /// <summary>Default acknowledgement timeout, comfortably above Ocelot's poll interval.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    private readonly IInternalConfigurationRepository _repository;
    private readonly IInternalConfigurationCreator _creator;

    /// <summary>
    /// Initializes the activation acknowledgement.
    /// </summary>
    /// <param name="repository">Ocelot's active internal configuration repository.</param>
    /// <param name="creator">Ocelot's internal configuration creator.</param>
    /// <exception cref="ArgumentNullException">A required argument is <see langword="null"/>.</exception>
    public OcelotConfigurationActivation(
        IInternalConfigurationRepository repository,
        IInternalConfigurationCreator creator)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(creator);

        _repository = repository;
        _creator = creator;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> ValidateConfigurationAsync(
        FileConfiguration candidate,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        cancellationToken.ThrowIfCancellationRequested();

        var result = await _creator.Create(candidate).ConfigureAwait(false);
        if (!result.IsError && result.Data is not null)
        {
            return [];
        }

        var diagnostics = result.Errors
            .Select(error => error.Message)
            .Where(message => !string.IsNullOrWhiteSpace(message))
            .ToArray();

        return diagnostics.Length > 0
            ? diagnostics
            : ["Ocelot could not create an internal configuration from the candidate."];
    }

    /// <inheritdoc />
    public async Task<bool> WaitForActiveConfigurationAsync(
        FileConfiguration expected,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expected);

        var expectedConfiguration = await _creator.Create(expected).ConfigureAwait(false);
        if (expectedConfiguration.IsError || expectedConfiguration.Data is null)
        {
            var diagnostics = expectedConfiguration.Errors
                .Select(error => error.Message)
                .Where(message => !string.IsNullOrWhiteSpace(message))
                .ToArray();
            var reason = diagnostics.Length > 0
                ? string.Join("; ", diagnostics)
                : "Ocelot did not produce an internal configuration.";

            throw new InvalidOperationException(
                $"Ocelot rejected the candidate configuration during activation acknowledgement: {reason}");
        }

        var expectedSignature = Signature(expectedConfiguration.Data);
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Matches(expectedSignature))
            {
                return true;
            }

            if (stopwatch.Elapsed >= timeout)
            {
                return false;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    private bool Matches(string expectedSignature)
    {
        var active = _repository.Get();
        return !active.IsError &&
               active.Data is not null &&
               Signature(active.Data) == expectedSignature;
    }

    /// <summary>
    /// Canonical representation of every routing-relevant field of an internal
    /// configuration.
    /// </summary>
    internal static string Signature(IInternalConfiguration configuration)
    {
        var builder = new StringBuilder();

        builder.Append("global|");
        Append(builder, configuration.DownstreamScheme);
        Append(builder, configuration.RequestId);
        Append(builder, configuration.DownstreamHttpVersion?.ToString());
        Append(builder, configuration.AdministrationPath);

        var provider = configuration.ServiceProviderConfiguration;
        Append(builder, provider?.Scheme);
        Append(builder, provider?.Host);
        Append(builder, provider?.Port.ToString(CultureInfo.InvariantCulture));
        Append(builder, provider?.Type);
        Append(builder, provider?.Namespace);

        var loadBalancer = configuration.LoadBalancerOptions;
        Append(builder, loadBalancer?.Type);
        Append(builder, loadBalancer?.Key);
        Append(builder, loadBalancer?.ExpiryInMs.ToString(CultureInfo.InvariantCulture));

        var qos = configuration.QoSOptions;
        Append(builder, qos?.TimeoutValue.ToString(CultureInfo.InvariantCulture));
        Append(builder, qos?.DurationOfBreak.ToString(CultureInfo.InvariantCulture));
        Append(builder, qos?.ExceptionsAllowedBeforeBreaking.ToString(CultureInfo.InvariantCulture));

        var handler = configuration.HttpHandlerOptions;
        Append(builder, handler?.AllowAutoRedirect.ToString());
        Append(builder, handler?.UseCookieContainer.ToString());
        Append(builder, handler?.UseTracing.ToString());
        Append(builder, handler?.UseProxy.ToString());
        Append(builder, handler?.MaxConnectionsPerServer.ToString(CultureInfo.InvariantCulture));

        foreach (var route in configuration.Routes
                     .OrderBy(route => route.UpstreamTemplatePattern?.ToString(), StringComparer.Ordinal)
                     .ThenBy(route => string.Join(",", route.UpstreamHttpMethod.OrderBy(m => m.Method, StringComparer.Ordinal)), StringComparer.Ordinal))
        {
            builder.Append("\nroute|");
            Append(builder, route.UpstreamTemplatePattern?.ToString());
            Append(builder, string.Join(",", route.UpstreamHttpMethod.Select(m => m.Method).OrderBy(m => m, StringComparer.Ordinal)));
            Append(builder, route.UpstreamHost);
            Append(builder, route.Aggregator);

            foreach (var downstream in route.DownstreamRoute
                         .OrderBy(downstream => downstream.Key, StringComparer.Ordinal))
            {
                builder.Append("\n  downstream|");
                Append(builder, downstream.Key);
                Append(builder, downstream.UpstreamPathTemplate?.ToString());
                Append(builder, downstream.DownstreamPathTemplate?.ToString());
                Append(builder, downstream.DownstreamScheme);
                Append(builder, downstream.DownstreamHttpMethod);
                Append(builder, downstream.DownstreamHttpVersion?.ToString());
                Append(builder, downstream.ServiceName);
                Append(builder, downstream.ServiceNamespace);
                Append(builder, downstream.UseServiceDiscovery.ToString());
                Append(builder, downstream.RequestIdKey);
                Append(builder, downstream.IsAuthenticated.ToString());
                Append(builder, downstream.IsAuthorized.ToString());
                Append(builder, downstream.DangerousAcceptAnyServerCertificateValidator.ToString());

                Append(builder, string.Join(
                    ",",
                    downstream.DownstreamAddresses
                        .Select(address => address.ToString())
                        .OrderBy(address => address, StringComparer.Ordinal)));

                Append(builder, downstream.AuthenticationOptions?.AuthenticationProviderKey);
                Append(builder, string.Join(
                    ",",
                    (downstream.AuthenticationOptions?.AllowedScopes ?? []).OrderBy(scope => scope, StringComparer.Ordinal)));

                Append(builder, string.Join(
                    ",",
                    (downstream.RouteClaimsRequirement ?? [])
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => $"{pair.Key}={pair.Value}")));

                Append(builder, string.Join(
                    ",",
                    (downstream.DelegatingHandlers ?? []).OrderBy(handler => handler, StringComparer.Ordinal)));

                var rateLimit = downstream.RateLimitOptions;
                Append(builder, rateLimit?.EnableRateLimiting.ToString());
                Append(builder, rateLimit?.RateLimitRule?.Period);
                Append(builder, rateLimit?.RateLimitRule?.PeriodTimespan.ToString(CultureInfo.InvariantCulture));
                Append(builder, rateLimit?.RateLimitRule?.Limit.ToString(CultureInfo.InvariantCulture));
                Append(builder, rateLimit?.ClientIdHeader);
                Append(builder, rateLimit?.HttpStatusCode.ToString(CultureInfo.InvariantCulture));

                var routeQos = downstream.QosOptions;
                Append(builder, routeQos?.TimeoutValue.ToString(CultureInfo.InvariantCulture));
                Append(builder, routeQos?.DurationOfBreak.ToString(CultureInfo.InvariantCulture));
                Append(builder, routeQos?.ExceptionsAllowedBeforeBreaking.ToString(CultureInfo.InvariantCulture));

                Append(builder, downstream.CacheOptions?.TtlSeconds.ToString(CultureInfo.InvariantCulture));
                Append(builder, downstream.CacheOptions?.Region);

                var routeLoadBalancer = downstream.LoadBalancerOptions;
                Append(builder, routeLoadBalancer?.Type);
                Append(builder, routeLoadBalancer?.Key);

                var routeHandler = downstream.HttpHandlerOptions;
                Append(builder, routeHandler?.AllowAutoRedirect.ToString());
                Append(builder, routeHandler?.UseCookieContainer.ToString());
                Append(builder, routeHandler?.UseTracing.ToString());
                Append(builder, routeHandler?.UseProxy.ToString());
                Append(builder, routeHandler?.MaxConnectionsPerServer.ToString(CultureInfo.InvariantCulture));

                Append(builder, string.Join(
                    ",",
                    (downstream.SecurityOptions?.IPAllowedList ?? []).OrderBy(ip => ip, StringComparer.Ordinal)));
                Append(builder, string.Join(
                    ",",
                    (downstream.SecurityOptions?.IPBlockedList ?? []).OrderBy(ip => ip, StringComparer.Ordinal)));
            }
        }

        return builder.ToString();
    }

    private static void Append(StringBuilder builder, string? value)
    {
        builder.Append(value ?? "<null>").Append('|');
    }
}
