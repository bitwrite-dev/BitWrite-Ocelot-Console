using BitWrite.OcelotConsole.Application.Interfaces;
using BitWrite.OcelotConsole.Domain.Exceptions;
using EnvironmentName = BitWrite.OcelotConsole.Domain.ValueObjects.Configuration.EnvironmentName;

namespace BitWrite.OcelotConsole.Api.Middleware;

/// <summary>
/// Picks where a scope's environment comes from: the request, or the configuration.
/// </summary>
/// <remarks>
/// Repositories resolve the environment through <see cref="IEnvironmentContext"/>,
/// and they are resolved from two kinds of scope. A request scope reads the
/// environment the caller selected; a background scope — the runtime adapter that
/// applies a published snapshot, for instance — has no request to read a selection
/// from, so it uses the one this installation is configured with.
///
/// The distinction is the presence of an <see cref="HttpContext"/>, not a second
/// registration: one service, resolved per scope, so a repository cannot be handed
/// an environment from the wrong source.
/// </remarks>
public static class EnvironmentContextRegistration
{
    /// <summary>Configuration key naming the environment background work operates on.</summary>
    public const string ConfigurationKey = "Environment";

    /// <summary>Builds the context for the scope being resolved.</summary>
    public static IEnvironmentContext From(IServiceProvider services)
    {
        var http = services.GetRequiredService<IHttpContextAccessor>().HttpContext;

        if (http is not null)
        {
            var path = http.Request.Path.Value ?? string.Empty;

            // Authentication endpoints are environment-independent: they validate
            // credentials and issue tokens without addressing any environment's data.
            // A request that names an environment still uses that name; a request that
            // names none falls back to the configured environment, or "development"
            // when none is configured — auth paths do not leak one environment's
            // data under another's name because they address none.
            if (IsAuthPath(path))
            {
                var requested = http.Request.Headers[RequestEnvironmentContext.HeaderName].FirstOrDefault();

                if (string.IsNullOrWhiteSpace(requested))
                    return new FixedEnvironmentContext(ConfiguredOrDefault(services.GetRequiredService<IConfiguration>()));

                return new RequestEnvironmentContext(http);
            }

            return new RequestEnvironmentContext(http);
        }

        return new FixedEnvironmentContext(Configured(services.GetRequiredService<IConfiguration>()));
    }

    /// <summary>
    /// Authentication routes: login, logout. These are the only unauthenticated entry
    /// points and do not operate on any environment's data, so they are exempt from the
    /// X-Environment header requirement.
    /// </summary>
    private static bool IsAuthPath(string path) =>
        path.Equals("/api/v1/auth", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWith("/api/v1/auth/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The configured environment, or "development" when none is configured. Auth paths
    /// do not address any environment's data, so a default here cannot leak one
    /// environment's rows under another's name — unlike non-auth requests.
    /// </summary>
    private static EnvironmentName ConfiguredOrDefault(IConfiguration configuration)
    {
        var configured = configuration[ConfigurationKey];

        if (string.IsNullOrWhiteSpace(configured))
            return EnvironmentName.From("development");

        return EnvironmentName.From(configured);
    }

    /// <summary>
    /// The environment this installation is configured to operate on.
    /// </summary>
    /// <remarks>
    /// Deliberately not defaulted from <c>ASPNETCORE_ENVIRONMENT</c>. That names
    /// how the process is deployed, not which environment's configuration it is
    /// responsible for, and on a host that sets it to "Production" by omission the
    /// background worker would then read production keys on a development machine.
    /// </remarks>
    public static EnvironmentName Configured(IConfiguration configuration)
    {
        var configured = configuration[ConfigurationKey];

        if (string.IsNullOrWhiteSpace(configured))
            throw new DomainException(
                $"There is no request to read an environment from and no '{ConfigurationKey}' configured, " +
                "so background work has no environment to use. Set it to the environment this installation serves.",
                "ENVIRONMENT_NOT_SELECTED");

        return EnvironmentName.From(configured);
    }
}
