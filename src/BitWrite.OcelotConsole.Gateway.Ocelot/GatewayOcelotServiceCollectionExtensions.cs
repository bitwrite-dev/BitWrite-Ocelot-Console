using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Ocelot.Configuration.Repository;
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
        AddBitWriteGatewayCore(services, configuration);

        return services;
    }

    /// <summary>
    /// Registers the base Ocelot 20.0.0 integration exactly once and returns the
    /// Ocelot builder created by that single registration.
    /// </summary>
    /// <remarks>
    /// Repeated calls reuse the first builder instead of adding Ocelot's
    /// services a second time. The builder is not resolvable from DI; it is
    /// retained as an internal descriptor so that later pre-Build extension
    /// registrations can reuse it without constructing another
    /// <c>OcelotBuilder</c>.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The explicit Ocelot configuration.</param>
    /// <returns>The single Ocelot builder for this service collection.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> or <paramref name="configuration"/> is null.</exception>
    /// <exception cref="InvalidOperationException">
    /// Ocelot version is not 20.0.0, unsupported configuration properties are
    /// detected, or the Gateway was already registered with a different
    /// configuration instance.
    /// </exception>
    internal static IOcelotBuilder AddBitWriteGatewayCore(
        IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        ValidateOcelotVersion();
        ValidateUnsupportedConfigurationProperties(configuration);

        if (TryGetBuilderReference(services, out var existing))
        {
            if (!ReferenceEquals(existing.Builder.Configuration, configuration))
            {
                throw new InvalidOperationException(
                    "AddBitWriteGateway was already called with a different configuration instance. " +
                    "Register the Gateway once with the configuration the host will use.");
            }

            return existing.Builder;
        }

        var builder = services.AddOcelot(configuration);
        // Ocelot 20's default disk repository reads ocelot.{Environment}.json.
        // BitWrite publishes one environment-scoped configuration file per Node:
        // ocelot.json. Replace the default repository so startup reads and runtime
        // updates use the same file written by OcelotConfigurationWriter.
        services.Replace(ServiceDescriptor.Singleton<IFileConfigurationRepository, SingleFileConfigurationRepository>());
        services.AddSingleton(new OcelotBuilderReference(builder));
        RuntimePluginServiceCollectionExtensions.TryAddRuntimePluginCatalog(services);

        return builder;
    }

    /// <summary>
    /// Finds the Ocelot builder retained for this service collection.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="reference">The retained reference when present.</param>
    /// <returns><see langword="true"/> when the builder was already registered.</returns>
    internal static bool TryGetBuilderReference(
        IServiceCollection services,
        [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out OcelotBuilderReference? reference)
    {
        reference = services
            .LastOrDefault(descriptor => descriptor.ServiceType == typeof(OcelotBuilderReference))
            ?.ImplementationInstance as OcelotBuilderReference;

        return reference is not null;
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

/// <summary>
/// Retains the single Ocelot builder created for a service collection so that
/// later pre-Build registrations can reuse it without constructing another
/// <c>OcelotBuilder</c> or resolving services from a temporary provider.
/// </summary>
internal sealed class OcelotBuilderReference
{
    /// <summary>
    /// Initializes the reference.
    /// </summary>
    /// <param name="builder">The Ocelot builder created by the single <c>AddOcelot</c> call.</param>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is <see langword="null"/>.</exception>
    public OcelotBuilderReference(IOcelotBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        Builder = builder;
    }

    /// <summary>
    /// The retained Ocelot builder.
    /// </summary>
    public IOcelotBuilder Builder { get; }
}
