using System.Text.Json;
using BitWrite.OcelotConsole.Domain.ValueObjects.Configuration;
using BitWrite.OcelotConsole.Domain.ValueObjects.Identity;
using StackExchange.Redis;

namespace BitWrite.OcelotConsole.Infrastructure.Redis;

public static class RedisKeyHelper
{
    public static string GlobalConfig(EnvironmentName environment) =>
        $"ocelot:global:{environment.Value}";
    /// <summary>The one system settings row, holding the Ocelot version.</summary>
    public const string SystemSettings = "ocelot:settings";

    /// <summary>
    /// The singleton Plugin activation profile (Global/Gateway activation and
    /// the administrator order lists), scoped to the environment.
    /// </summary>
    public static string PluginActivationProfile(EnvironmentName environment) =>
        $"ocelot:plugin-activation:{environment.Value}";

    /// <summary>
    /// The committed revision of all Snapshot-affecting configuration, shared
    /// per environment. Written atomically with every configuration mutation.
    /// </summary>
    public static string ConfigurationRevision(EnvironmentName environment) =>
        $"ocelot:config-revision:{environment.Value}";

    /// <summary>
    /// The revision the last successful Snapshot captured. Pending changes are
    /// exactly the revisions after this one.
    /// </summary>
    public static string LastCapturedRevision(EnvironmentName environment) =>
        $"ocelot:config-revision:captured:{environment.Value}";
    public static string RuntimeCurrent(EnvironmentName environment) => $"ocelot:runtime:current:{environment.Value.ToLowerInvariant()}";
    /// <summary>
    /// One entry per configuration a gateway tried to apply, appended by the runtime.
    /// </summary>
    /// <remarks>
    /// Unbounded, and nothing trimmed it until something read it. It is the only
    /// record of what gateways actually experienced when applying a configuration.
    /// Scoped by Environment so one Environment's processor can never consume or
    /// dead-letter another's result.
    /// </remarks>
    public static string GatewayActivationResults(EnvironmentName environment) =>
        $"ocelot:gateway:activation:results:{environment.Value}";
    public static string GatewayActivationProcessing(EnvironmentName environment) =>
        $"ocelot:gateway:activation:processing:{environment.Value}";
    public static string GatewayActivationDeadLetter(EnvironmentName environment) =>
        $"ocelot:gateway:activation:dead-letter:{environment.Value}";
    public const string LockConfiguration = "ocelot:lock:configuration";

    public static string DistributedLock(string resource) => $"lock:{resource}";

    public static string Gateway(GatewayId id) => $"ocelot:gateway:{id.Value}";
    public static string IndexGateways(EnvironmentName environment) =>
        $"ocelot:index:gateways:{environment.Value}";
    public static string GatewayName(EnvironmentName environment, string name) =>
        $"ocelot:index:gateway-name:{environment.Value}:{name.Trim().ToLowerInvariant()}";
    public static string Service(ServiceId id, EnvironmentName environment) => $"ocelot:service:{environment.Value}:{id.Value}";
    public static string Route(RouteId id, EnvironmentName environment) => $"ocelot:route:{environment.Value}:{id.Value}";
    public static string Snapshot(SnapshotVersion version, EnvironmentName environment) => $"ocelot:snapshot:{environment.Value}:{version.Value}";
    public static string Publication(PublicationId id) => $"ocelot:publication:{id.Value}";
    public static string IndexPublications(EnvironmentName environment) => $"ocelot:index:publications:{environment.Value}";
    public static string PublicationSnapshotUniqueness(EnvironmentName environment, SnapshotId snapshotId) =>
        $"ocelot:index:publication-snapshot:{environment.Value}:{snapshotId.Value}";
    public static string Plugin(PluginId id) => $"ocelot:plugin:{id.Value}";
    /// <summary>Registration-owned default configuration for one Plugin identity.</summary>
    public static string PluginDefaultConfiguration(PluginId id) => $"ocelot:plugin-default-configuration:{id.Value}";
    public static string RuntimeInstance(GatewayId id) => $"ocelot:runtime:gateway:{id.Value}";
    /// <summary>
    /// What the runtime last reported, on its own key.
    /// </summary>
    /// <remarks>
    /// Separate from the instance record because the two are written by different
    /// parties and answer different questions. The runtime cannot report a status —
    /// only the control plane knows what it asked for — so when both wrote one key,
    /// every heartbeat replaced the status with nothing and the gateway went back to
    /// looking disconnected.
    /// </remarks>
    public static string RuntimeGatewayHeartbeat(GatewayId id) => $"{RuntimeInstance(id)}:heartbeat";
    public static string License(LicenseId id) => $"ocelot:license:{id.Value}";
    public static string AuditLog(string id) => $"ocelot:audit:{id}";

    public const string IndexLicenses = "ocelot:index:licenses";
    public const string IndexAuditLogs = "ocelot:index:audit-logs";

    // The indexes of the environment-scoped collections carry the environment too.
    //
    // Leaving them shared would leave the isolation half-applied and would break in
    // the way a missing row does not: every environment's id lands in one set, so
    // deleting a route in development would remove a production route from the index
    // and leave its row unreachable rather than deleted — and a list would read the
    // shared set, drop every id absent from its own environment, and answer with a
    // short list that looks like the whole truth.
    public static string IndexServices(EnvironmentName environment) => $"ocelot:index:services:{environment.Value}";
    public static string IndexRoutes(EnvironmentName environment) => $"ocelot:index:routes:{environment.Value}";
    public static string IndexSnapshots(EnvironmentName environment) => $"ocelot:index:snapshots:{environment.Value}";
    public static string IndexServiceRoutes(ServiceId serviceId, EnvironmentName environment) =>
        $"ocelot:index:service:{environment.Value}:{serviceId.Value}:routes";
    public static string IndexRouteSignature(string signature, EnvironmentName environment) =>
        $"ocelot:index:route-signature:{environment.Value}:{signature}";

    /// <summary>
    /// The ownership claim for one Route.Key, scoped to the environment.
    /// </summary>
    /// <remarks>
    /// A Route.Key must be unique across the whole Gateway deployment. The claim
    /// is written with SET NX so two concurrent writers cannot both win; the
    /// stored value is the owning RouteId.
    /// </remarks>
    public static string IndexRouteFriendlyKey(string routeKey, EnvironmentName environment) =>
        $"ocelot:index:route-key:{environment.Value}:{routeKey}";
    public static string IndexLicenseProductCodes = "ocelot:index:license-product-codes";

    /// <summary>Authentication throttling keys.</summary>
    public const string AuthAttempts = "ocelot:auth:attempts:{id}";
    public static string AuthAttemptsKey(string id) => $"ocelot:auth:attempts:{id}";
    public static string AuthLockoutKey(string id) => $"ocelot:auth:lockout:{id}";

    /// <summary>Identity & Access Management (IAM) namespace prefix (§10.1).</summary>
    public const string IamNamespace = "ocelot:iam:v1";

    /// <summary>IAM User key: <c>ocelot:iam:v1:user:{userId}</c>.</summary>
    /// <remarks>Legacy/simple user key helper kept for compatibility with existing code paths.</remarks>
    public static string IamUser(UserId id) => $"{IamNamespace}:user:{id.Value}";

    /// <summary>IAM User data key: <c>ocelot:iam:v1:user-data:{userId}</c>.</summary>
    public static string IamUserData(UserId id) => $"{IamNamespace}:user-data:{id.Value}";

    /// <summary>Username lookup key: <c>ocelot:iam:v1:user:by-username:{username}</c>.</summary>
    public static string IamUserByUsername(string username) => $"{IamNamespace}:user:by-username:{username.ToLowerInvariant()}";

    /// <summary>All users set key: <c>ocelot:iam:v1:users</c>.</summary>
    public static string IamUsers => $"{IamNamespace}:users";

    /// <summary>ExternalIdentity lookup key: <c>ocelot:iam:v1:external:{issuer}:{subject}</c> (§7.4).</summary>
    public static string IamExternalIdentity(string issuer, string subject) => $"{IamNamespace}:external:{issuer}:{subject}";

    /// <summary>ExternalIdentity data key: <c>ocelot:iam:v1:external-identity:{id}</c>.</summary>
    public static string IamExternalIdentityData(Guid id) => $"{IamNamespace}:external-identity:{id:D}";

    /// <summary>Per-user external identity index: <c>ocelot:iam:v1:user:{userId}:external-identities</c>.</summary>
    public static string IamUserExternalIdentities(UserId id) => $"{IamNamespace}:user:{id.Value}:external-identities";

    /// <summary>Session key: <c>ocelot:iam:v1:session:{sessionId}</c> (§8).</summary>
    public static string IamSession(SessionId id) => $"{IamNamespace}:session:{id.Value}";

    /// <summary>Per-user session index: <c>ocelot:iam:v1:user:{userId}:sessions</c> (§8).</summary>
    public static string IamUserSessions(UserId id) => $"{IamNamespace}:user:{id.Value}:sessions";

    /// <summary>RefreshToken key: <c>ocelot:iam:v1:refreshtoken:{tokenId}</c> (§8).</summary>
    public static string IamRefreshToken(RefreshTokenId id) => $"{IamNamespace}:refreshtoken:{id.Value}";

    /// <summary>Refresh token hash lookup: <c>ocelot:iam:v1:refreshtoken:hash:{tokenHash}</c> (§8).</summary>
    public static string IamRefreshTokenByHash(string tokenHash) => $"{IamNamespace}:refreshtoken:hash:{tokenHash}";

    /// <summary>Per-user refresh token index: <c>ocelot:iam:v1:user:{userId}:refreshtokens</c> (§8).</summary>
    public static string IamUserRefreshTokens(UserId id) => $"{IamNamespace}:user:{id.Value}:refreshtokens";

    /// <summary>Role key: <c>ocelot:iam:v1:role:{roleId}</c> (§6.2).</summary>
    public static string IamRole(RoleId id) => $"{IamNamespace}:role:{id.Value}";

    /// <summary>Normalized unique RoleName index key: <c>ocelot:iam:v1:role:by-name:{normalizedName}</c>.</summary>
    public static string IamRoleByName(string normalizedName) =>
        $"{IamNamespace}:role:by-name:{NormalizeRoleName(normalizedName)}";

    /// <summary>Roles index key: <c>ocelot:iam:v1:roles</c>.</summary>
    public static string IndexRoles => $"{IamNamespace}:roles";

    public static string NormalizeRoleName(string name) => name.Trim().ToLowerInvariant();

    /// <summary>Token blacklist key: <c>ocelot:iam:v1:blacklist:{tokenHash}</c> (§8).</summary>
    public static string IamTokenBlacklist(string tokenHash) => $"{IamNamespace}:blacklist:{tokenHash}";

    /// <summary>IAM bootstrap completion marker: <c>ocelot:iam:v1:bootstrap:completed</c>.</summary>
    public static string IamBootstrapCompleted => $"{IamNamespace}:bootstrap:completed";

    /// <summary>IAM bootstrap distributed lock resource name.</summary>
    public static string IamBootstrapLock => $"{IamNamespace}:bootstrap";

    /// <summary>IAM local credential key: <c>ocelot:iam:v1:credential:{userId}</c>.</summary>
    public static string IamLocalCredential(UserId id) => $"{IamNamespace}:credential:{id.Value}";
}
