using Microsoft.Extensions.Configuration;

namespace ocelot.gateway.node2.Configuration;

/// <summary>
/// The environment this node serves, and the names that follow from it.
/// </summary>
/// <remarks>
/// The configured environment selects the Redis publication and snapshot keys.
/// Ocelot itself always reads the independent, fixed <c>ocelot.json</c> file.
/// </remarks>
public sealed class PublishedEnvironment
{
    /// <summary>Configuration section the node's own settings live under.</summary>
    public const string SectionName = "Gateway";

    /// <summary>Environment variable name, for a container started with one liner.</summary>
    public const string EnvironmentVariable = "GATEWAY_ENVIRONMENT";

    /// <summary>The setting that names the environment this node serves.</summary>
    public const string EnvironmentSetting = "Environment";

    public const string OcelotConfigurationFileName = "ocelot.json";

    private PublishedEnvironment(string configured, string gatewayId)
    {
        Configured = configured;
        GatewayId = gatewayId;

        // The control plane's value object normalises to lower-case, and its
        // dictionaries are keyed on that. Spelled differently here, a snapshot
        // would be looked up under a key that never holds one.
        KeySegment = configured.Trim().ToLowerInvariant();
        FileBaseName = configured.Trim();
    }

    /// <summary>The environment exactly as it was configured.</summary>
    public string Configured { get; }

    /// <summary>The stable provisioned Gateway identity of this Node.</summary>
    public string GatewayId { get; }

    /// <summary>The environment as it appears in a Redis key.</summary>
    public string KeySegment { get; }

    /// <summary>The configured environment spelling used when matching publication notifications.</summary>
    public string FileBaseName { get; }

    /// <summary>The file Ocelot reads and the subscriber writes.</summary>
    public string ConfigurationFile => OcelotConfigurationFileName;

    /// <summary>Where the published snapshot for this environment is stored.</summary>
    public string SnapshotKey(string version) => $"ocelot:snapshot:{KeySegment}:{version}";

    /// <summary>Where the current desired Publication for this environment is stored.</summary>
    public string RuntimeCurrentKey() => $"ocelot:runtime:current:{KeySegment}";

    /// <summary>Where one immutable Publication record is stored.</summary>
    public string PublicationKey(string publicationId) => $"ocelot:publication:{publicationId}";

    /// <summary>The Environment's Publication history index.</summary>
    public string PublicationIndexKey() => $"ocelot:index:publications:{KeySegment}";

    /// <summary>Where this Environment's activation results are reported.</summary>
    public string ActivationResultsKey() => $"ocelot:gateway:activation:results:{KeySegment}";

    /// <summary>
    /// Whether a notification names this node's environment.
    /// </summary>
    /// <remarks>
    /// Compared rather than trusted: the control plane publishing production's snapshot
    /// to a development node is the cross-environment leak environment isolation exists
    /// to prevent. Case-insensitive, so either spelling is this environment and neither
    /// is another one.
    ///
    /// A notification that names no environment is accepted. The control plane does not
    /// always include one, and refusing it would leave every node unable to take a
    /// publication at all.
    /// </remarks>
    public bool Matches(string? named) =>
        string.IsNullOrWhiteSpace(named) ||
        string.Equals(named.Trim(), KeySegment, StringComparison.OrdinalIgnoreCase) ||
        string.Equals(named.Trim(), FileBaseName, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The environment a node serves, stated outright.
    /// </summary>
    /// <remarks>
    /// For a caller that already knows the name — a test hosting the pipeline, or a
    /// node whose environment comes from somewhere configuration cannot see. The
    /// same normalisation applies, so a name given here and a name read from
    /// configuration produce the same keys.
    /// </remarks>
    public static PublishedEnvironment For(
        string configured,
        string gatewayId = "11111111-1111-1111-1111-111111111111") =>
        new(configured, gatewayId);

    /// <summary>
    /// Reads the node's environment from configuration, and falls back to the default.
    /// </summary>
    /// <remarks>
    /// Two spellings of the setting on purpose: <c>Gateway:Environment</c> for the
    /// appsettings an operator edits, and the environment variable for a container
    /// started with one line. A whitespace-only or empty value is treated as unset
    /// rather than as an environment name, because a node serving "" would look up
    /// keys nobody writes.
    /// </remarks>
    public static PublishedEnvironment FromConfiguration(IConfiguration configuration)
    {
        var configured = configuration[$"{SectionName}:{EnvironmentSetting}"]
            ?? configuration[EnvironmentVariable];

        var gatewayId = configuration["Gateway:GatewayId"];
        if (!Guid.TryParse(gatewayId, out var parsedGatewayId) || parsedGatewayId == Guid.Empty)
        {
            throw new InvalidOperationException(
                "Gateway:GatewayId must be a non-empty provisioned Gateway identity.");
        }

        if (string.IsNullOrWhiteSpace(configured))
        {
            throw new InvalidOperationException(
                $"Gateway:{EnvironmentSetting} (or {EnvironmentVariable}) is required.");
        }

        return new PublishedEnvironment(
            configured,
            parsedGatewayId.ToString());
    }

    /// <summary>
    /// Ensures the single Ocelot configuration file exists before Ocelot loads it.
    /// </summary>
    public static void EnsureConfigurationFile(string contentRoot, PublishedEnvironment environment)
    {
        var target = Path.Combine(contentRoot, OcelotConfigurationFileName);
        if (File.Exists(target))
            return;

        Directory.CreateDirectory(contentRoot);
        File.WriteAllText(target,
            """{"Routes":[],"DynamicRoutes":[],"Aggregates":[],"GlobalConfiguration":{}}""");
    }

    /// <summary>
    /// Registers only ocelot.json. The ASP.NET hosting environment is deliberately
    /// absent from this API so it cannot select an environment-specific Ocelot file.
    /// </summary>
    public static IConfigurationBuilder AddOcelotConfiguration(
        IConfigurationBuilder builder,
        string contentRoot) =>
        builder.SetBasePath(contentRoot)
            .AddJsonFile(
                OcelotConfigurationFileName,
                optional: false,
                reloadOnChange: true);
}
