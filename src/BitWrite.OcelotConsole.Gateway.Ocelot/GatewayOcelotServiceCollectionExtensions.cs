using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Ocelot.DependencyInjection;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Extension methods for integrating BitWrite Gateway Runtime with Ocelot 20.0.0.
/// </summary>
public static class GatewayOcelotServiceCollectionExtensions
{
    /// <summary>
    /// Registers the base Ocelot 20.0.0 integration and validates configuration prerequisites.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The explicit Ocelot configuration.</param>
    /// <returns>The original service collection for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configuration"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Ocelot version is not 20.0.0 or unsupported configuration properties are detected.</exception>
    public static IServiceCollection AddBitWriteGateway(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        ValidateOcelotVersion();
        ValidateUnsupportedConfigurationProperties(configuration);

        services.AddOcelot(configuration);
        RuntimePluginServiceCollectionExtensions.TryAddRuntimePluginCatalog(services);

        return services;
    }

    /// <summary>
    /// Validates that the loaded Ocelot assembly is exactly version 20.0.0.
    /// </summary>
    /// <remarks>
    /// Version detection uses the assembly's <see cref="AssemblyName.Version"/>,
    /// which reflects the actual loaded assembly version (20.0.0.0) rather than
    /// informational version strings that may contain prerelease suffixes.
    /// </remarks>
    private static void ValidateOcelotVersion()
    {
        var ocelotAssembly = Assembly.Load(new AssemblyName("Ocelot"));
        var version = ocelotAssembly.GetName().Version;

        ValidateOcelotVersion(version);
    }

    /// <summary>
    /// Validates a specific Ocelot version against the supported 20.0.0 target.
    /// </summary>
    /// <param name="version">The Ocelot assembly version to validate.</param>
    /// <exception cref="InvalidOperationException">The version is not 20.0.0.</exception>
    internal static void ValidateOcelotVersion(Version? version)
    {
        if (version is null || version.Major != 20 || version.Minor != 0 || version.Build != 0)
        {
            throw new InvalidOperationException(
                $"Ocelot version {version} is not supported. BitWrite requires exactly Ocelot 20.0.0.");
        }
    }

    /// <summary>
    /// Validates that the supplied configuration does not contain Ocelot 20.0.0-unsupported properties.
    /// </summary>
    /// <param name="configuration">The explicit Ocelot configuration to validate.</param>
    /// <exception cref="InvalidOperationException">An unsupported property is detected.</exception>
    private static void ValidateUnsupportedConfigurationProperties(IConfiguration configuration)
    {
        var ocelotSection = configuration.GetSection("Ocelot");
        if (!ocelotSection.Exists())
        {
            return;
        }

        // Check routes for DownstreamHttpVersionPolicy.
        // Only properties under Ocelot:Routes are considered; unrelated sections
        // with similarly named names are ignored to avoid false positives.
        var routesSection = ocelotSection.GetSection("Routes");
        var routeIndex = 0;
        foreach (var routeSection in routesSection.GetChildren())
        {
            var policy = routeSection["DownstreamHttpVersionPolicy"];
            if (!string.IsNullOrWhiteSpace(policy))
            {
                throw new InvalidOperationException(
                    $"Ocelot 20.0.0 does not support DownstreamHttpVersionPolicy on route at 'Ocelot:Routes[{routeIndex}]:DownstreamHttpVersionPolicy'. Found value: '{policy}'.");
            }
            routeIndex++;
        }

        // Check global configuration for HttpHandlerOptions.PooledConnectionLifetime.
        var globalSection = ocelotSection.GetSection("GlobalConfiguration");
        var handlerOptionsSection = globalSection.GetSection("HttpHandlerOptions");
        var pooledConnectionLifetime = handlerOptionsSection["PooledConnectionLifetime"];
        if (!string.IsNullOrWhiteSpace(pooledConnectionLifetime))
        {
            throw new InvalidOperationException(
                $"Ocelot 20.0.0 does not support HttpHandlerOptions.PooledConnectionLifetime at 'Ocelot:GlobalConfiguration:HttpHandlerOptions:PooledConnectionLifetime'. Found value: '{pooledConnectionLifetime}'.");
        }
    }
}
