using System.Threading.Tasks;
using BitWrite.OcelotConsole.Api.HostedServices;
using BitWrite.OcelotConsole.Api.Middleware;
using BitWrite.OcelotConsole.Api.Validators;
using BitWrite.OcelotConsole.Application.Events;
using BitWrite.OcelotConsole.Application.UseCases.Audit;
using BitWrite.OcelotConsole.Application.UseCases.Gateway;
using BitWrite.OcelotConsole.Application.UseCases.GlobalConfiguration;
using BitWrite.OcelotConsole.Application.UseCases.Identity;
using BitWrite.OcelotConsole.Application.UseCases.Identity.Bootstrap;
using BitWrite.OcelotConsole.Application.UseCases.License;
using BitWrite.OcelotConsole.Application.UseCases.Plugin;
using BitWrite.OcelotConsole.Application.UseCases.Publication;
using BitWrite.OcelotConsole.Application.UseCases.Route;
using BitWrite.OcelotConsole.Application.UseCases.Runtime;
using BitWrite.OcelotConsole.Application.UseCases.Service;
using BitWrite.OcelotConsole.Application.UseCases.Snapshot;
using BitWrite.OcelotConsole.Application.UseCases.SystemSettings;
using BitWrite.OcelotConsole.Domain.Aggregates.Role;
using BitWrite.OcelotConsole.Domain.Events;
using BitWrite.OcelotConsole.Domain.Exceptions;
using BitWrite.OcelotConsole.Infrastructure.Adapters;
using BitWrite.OcelotConsole.Infrastructure.EventHandlers;
using BitWrite.OcelotConsole.Infrastructure.Outbox;
using BitWrite.OcelotConsole.Infrastructure.Plugins;
using BitWrite.OcelotConsole.Infrastructure.Redis;
using BitWrite.OcelotConsole.Infrastructure.Repositories;
using BitWrite.OcelotConsole.Infrastructure.Services;
using FluentValidation;
using FluentValidation.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;
using AppInterfaces = BitWrite.OcelotConsole.Application.Interfaces;
using AppRole = BitWrite.OcelotConsole.Domain.Aggregates.Role.Role;
using AppRuntime = BitWrite.OcelotConsole.Application.UseCases.Runtime;
using DomainServices = BitWrite.OcelotConsole.Domain.Services;
using Infra = BitWrite.OcelotConsole.Infrastructure;
using InfraAdapters = BitWrite.OcelotConsole.Infrastructure.Adapters;
using RuntimeAdapters = BitWrite.OcelotConsole.Runtime.Adapters;

namespace BitWrite.OcelotConsole.Api
{
    public class Program
    {
        public static void Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);

            // CORS for the dashboard. The dev server proxies /api (see
            // dashboard/vite.config.ts) so same-origin requests need nothing, but a
            // production deployment serving the built assets from another origin
            // does. Origins are configured, never a wildcard, so credentialed
            // requests remain possible once authentication lands.
            const string DashboardCorsPolicy = "DashboardCors";
            var dashboardOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
                ?? new[] { "http://localhost:5173" };

            builder.Services.AddCors(options =>
            {
                options.AddPolicy(DashboardCorsPolicy, policy => policy
                    .WithOrigins(dashboardOrigins)
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .WithExposedHeaders(
                        "X-Correlation-Id",
                        "ETag",
                        "Deprecation",
                        "Link",
                        "Sunset"));
            });

            // Add services to the container.
            builder.Services.AddControllers();
            builder.Services.AddSingleton(TimeProvider.System);
            builder.Services.AddFluentValidationAutoValidation();
            builder.Services.AddFluentValidationClientsideAdapters();

            // Register validators
            builder.Services.AddValidatorsFromAssemblyContaining<Program>();

            // Redis Connection
            builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
                ConnectionMultiplexer.Connect(builder.Configuration.GetConnectionString("Redis") ?? "localhost:6379"));

            // PE-08.01: package bytes are stored locally by content digest;
            // Redis stores immutable metadata and the package-version index.
            builder.Services.AddSingleton<PluginPackageInspector>();
            var packageStorageSetting = builder.Configuration["PluginPackages:StoragePath"];
            var packageStorageRoot = string.IsNullOrWhiteSpace(packageStorageSetting)
                ? Path.Combine(builder.Environment.ContentRootPath, "App_Data", "plugin-packages")
                : Path.IsPathRooted(packageStorageSetting)
                    ? packageStorageSetting
                    : Path.Combine(builder.Environment.ContentRootPath, packageStorageSetting);
            builder.Services.AddSingleton(sp => new PluginPackageStore(
                sp.GetRequiredService<IConnectionMultiplexer>(),
                packageStorageRoot,
                sp.GetRequiredService<PluginPackageInspector>()));
            builder.Services.AddSingleton<AppInterfaces.IPluginConfigurationSchemaProvider>(sp =>
                sp.GetRequiredService<PluginPackageStore>());

            // PE-08.02: third-party publisher certificates require explicit approval.
            builder.Services.AddScoped<Infra.Plugins.Trust.PluginPublisherTrustStore>();

            builder.Services.AddSingleton<Infra.Plugins.PluginManifestCatalog>();
            builder.Services.AddSingleton<AppInterfaces.IPluginManifestCatalog>(sp =>
                sp.GetRequiredService<Infra.Plugins.PluginManifestCatalog>());

            // Configuration contribution contracts remain in use by route and
            // snapshot validation. The legacy Rate Limiting plugin itself is
            // removed; package-backed implementation loading is a separate migration.
            var pluginOptions = builder.Configuration
                .GetSection(ConfigurationPluginOptions.SectionName)
                .Get<ConfigurationPluginOptions>() ?? new ConfigurationPluginOptions();
            builder.Services.AddSingleton(sp =>
                ConfigurationPluginCatalog.FromDirectory(
                    pluginOptions.Directory,
                    builder.Environment.ContentRootPath,
                    sp.GetService<ILogger<ConfigurationPluginCatalog>>()));
            builder.Services.AddSingleton<AppInterfaces.IConfigurationPluginCatalog>(sp =>
                sp.GetRequiredService<ConfigurationPluginCatalog>());

            // Domain Services (registered as concrete for internal use)
            builder.Services.AddScoped<DomainServices.ConfigurationBuilder>();
            builder.Services.AddScoped<DomainServices.ConfigurationCanonicalizer>();
            builder.Services.AddScoped<DomainServices.RouteConflictDetector>();
            builder.Services.AddScoped<DomainServices.ConfigurationConsistencyValidator>();
            builder.Services.AddScoped<DomainServices.OcelotFeatureResolver>();
            builder.Services.AddScoped<DomainServices.SnapshotIntegrityVerifier>();
            builder.Services.AddScoped<DomainServices.SnapshotVersionAllocator>();

            // Infrastructure Adapters (implement Application.Interfaces for DI)
            builder.Services.AddScoped<AppInterfaces.IConfigurationBuilder, ConfigurationBuilderAdapter>();
            builder.Services.AddScoped<AppInterfaces.IConfigurationCanonicalizer, ConfigurationCanonicalizerAdapter>();
            builder.Services.AddScoped<AppInterfaces.IRouteConflictDetector, RouteConflictDetectorAdapter>();
            builder.Services.AddScoped<AppInterfaces.IConfigurationConsistencyValidator, ConfigurationConsistencyValidatorAdapter>();
            builder.Services.AddScoped<AppInterfaces.IOcelotFeatureResolver, OcelotFeatureResolverAdapter>();
            builder.Services.AddScoped<AppInterfaces.ISnapshotIntegrityVerifier, SnapshotIntegrityVerifierAdapter>();
            builder.Services.AddScoped<AppInterfaces.ISnapshotVersionAllocator, SnapshotVersionAllocatorAdapter>();

            // Which environment a scope operates on. Registered before the
            // repositories, which take it as a constructor dependency, and resolved
            // per scope: a request reads its selection, background work reads the
            // configured one.
            builder.Services.AddHttpContextAccessor();
            builder.Services.AddScoped<AppInterfaces.IEnvironmentContext>(EnvironmentContextRegistration.From);

            // Repository Implementations
            builder.Services.AddScoped<AppInterfaces.IGatewayRepository, RedisGatewayRepository>();
            builder.Services.AddScoped<AppInterfaces.IRouteRepository, RedisRouteRepository>();
            builder.Services.AddScoped<AppInterfaces.IServiceRepository, RedisServiceRepository>();
            builder.Services.AddScoped<AppInterfaces.ISnapshotRepository, RedisSnapshotRepository>();
            builder.Services.AddScoped<AppInterfaces.IPublicationRepository, RedisPublicationRepository>();
            builder.Services.AddScoped<AppInterfaces.IGlobalConfigurationRepository, RedisGlobalConfigurationRepository>();
            builder.Services.AddScoped<AppInterfaces.ISystemSettingsRepository, RedisSystemSettingsRepository>();
            builder.Services.AddScoped<AppInterfaces.IPluginActivationProfileRepository, RedisPluginActivationProfileRepository>();
            builder.Services.AddScoped<AppInterfaces.IConfigurationRevisionStore, RedisConfigurationRevisionStore>();
            builder.Services.AddScoped<AppInterfaces.IPluginExecutionConfigurationCaptureProvider, PluginExecutionConfigurationCaptureProvider>();
            builder.Services.AddScoped<AppInterfaces.ISnapshotValidator, SnapshotValidator>();
            builder.Services.AddScoped<AppInterfaces.IRuntimeInstanceRepository, RuntimeInstanceRepositoryAdapter>();
            builder.Services.AddScoped<AppInterfaces.IPluginRepository, PluginRepositoryAdapter>();
            builder.Services.AddScoped<AppInterfaces.ILicenseRepository, RedisLicenseRepository>();
            builder.Services.AddScoped<AppInterfaces.IAuditLogRepository, RedisAuditLogRepository>();

            // The audit trail is written by handling the event, not by each command
            // remembering to. Nothing was registered here before, so every
            // `AuditRecorded` the commands dispatch had no subscriber and the log
            // stayed empty — see #514.
            builder.Services.AddScoped<
                AppInterfaces.IDomainEventHandler<AuditRecorded>,
                AuditRecordedEventHandler>();

            // Infrastructure Services
            builder.Services.AddSingleton<AppInterfaces.IDistributedLock, RedisDistributedLock>();
            builder.Services.AddSingleton<AppInterfaces.IFencedDistributedLock>(serviceProvider =>
                (AppInterfaces.IFencedDistributedLock)serviceProvider
                    .GetRequiredService<AppInterfaces.IDistributedLock>());
            builder.Services.AddSingleton<AppInterfaces.IRedisPublisher, RedisPublisher>();
            builder.Services.AddSingleton<IOutboxRepository, RedisOutboxRepository>();
            builder.Services.AddScoped<AppInterfaces.IOutboxRepository, OutboxRepositoryAdapter>();

            // Authentication throttling service - rate limits auth attempts per client IP
            builder.Services.AddSingleton<IAuthenticationThrottleService, AuthenticationThrottleService>();

            // Atomic operations service - Redis Lua script-based atomic operations
            builder.Services.AddSingleton<AppInterfaces.IAtomicOperationService, Infrastructure.Redis.RedisAtomicOperationService>();

            // Password hashing service
            builder.Services.AddSingleton<AppInterfaces.IPasswordHasher, Infrastructure.Security.SimplePasswordHasher>();

            // Infrastructure repository interfaces consumed by the Application-layer
            // adapters registered above. Without these the adapters cannot be activated
            // and the host fails to start with "Unable to resolve service for type".
            builder.Services.AddScoped<IRuntimeInstanceRepository, RedisRuntimeInstanceRepository>();
            builder.Services.AddScoped<IPluginRepository, RedisPluginRepository>();
            builder.Services.AddScoped<AppInterfaces.IPluginDefaultConfigurationRepository, RedisPluginDefaultConfigurationRepository>();
            builder.Services.AddScoped<AppInterfaces.IDeliveryAttemptRepository, RedisDeliveryAttemptRepository>();
            builder.Services.AddScoped<AppInterfaces.IPluginReferenceInspector, RedisPluginReferenceInspector>();
            builder.Services.AddScoped<AppInterfaces.IPublicationProgressRepository, RedisPublicationProgressRepository>();
            builder.Services.AddScoped<AppInterfaces.IRuntimeConfigurationRepository, RedisRuntimeConfigurationRepository>();
            builder.Services.AddScoped<AppInterfaces.ISessionRepository, BitWrite.OcelotConsole.Infrastructure.Repositories.RedisSessionRepository>();
            builder.Services.AddScoped<AppInterfaces.ILocalCredentialRepository, RedisLocalCredentialRepository>();
            builder.Services.AddScoped<AppInterfaces.IRefreshTokenRepository, RedisRefreshTokenRepository>();
            builder.Services.AddScoped<AppInterfaces.IUserRepository, RedisUserRepository>();
            builder.Services.AddScoped<AppInterfaces.IRoleRepository, RedisRoleRepository>();
            builder.Services.AddScoped<AppInterfaces.IExternalIdentityRepository, BitWrite.OcelotConsole.Infrastructure.Redis.RedisExternalIdentityRepository>();
            builder.Services.AddSingleton<BitWrite.OcelotConsole.Application.Permissions.IPermissionCatalog>(
                new BitWrite.OcelotConsole.Application.Permissions.SourceCodePermissionCatalog(
                    BitWrite.OcelotConsole.Application.Permissions.BitWritePermissionCatalogDefinitions.All));
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.Permissions.IEffectivePermissionResolver, BitWrite.OcelotConsole.Application.Permissions.EffectivePermissionResolver>();

            // Security Service for JWT, tokens, sessions, etc.
            builder.Services.AddScoped<AppInterfaces.ISecurityService, BitWrite.OcelotConsole.Infrastructure.Services.SecurityService>();
            builder.Services.AddScoped<Microsoft.AspNetCore.Authorization.IAuthorizationHandler, BitWrite.OcelotConsole.Api.Authorization.CurrentStatePermissionAuthorizationHandler>();
            builder.Services.AddSingleton<Microsoft.AspNetCore.Authorization.IAuthorizationPolicyProvider, BitWrite.OcelotConsole.Api.Authorization.PermissionAuthorizationPolicyProvider>();

            // Token Blacklist Repository
            builder.Services.AddScoped<AppInterfaces.ITokenBlacklistRepository, RedisTokenBlacklistRepository>();

            // JsonEventSerializer is stateless, so the interface mapping is a singleton.
            builder.Services.AddSingleton<BitWrite.OcelotConsole.Infrastructure.Outbox.IEventSerializer, JsonEventSerializer>();
            builder.Services.AddScoped<AppInterfaces.IEventSerializer, EventSerializerAdapter>();

            // Runtime/config application adapters required by some handlers (e.g. reconcile).
            builder.Services.AddSingleton<InfraAdapters.IConfigurationProvider, InfraAdapters.RedisConfigurationProvider>();
            builder.Services.AddSingleton<AppInterfaces.IOcelotConfigApplier, InfraAdapters.OcelotConfigApplier>();
            // This host registers no Runtime Plugin implementations of its own; an
            // active release that names any Plugin therefore fails inventory
            // validation and keeps the last known-good release, which is the
            // fail-closed behavior. Deployment hosts register their real catalog.
            builder.Services.TryAddSingleton<Gateway.Abstractions.IRuntimePluginCatalog>(
                Gateway.Abstractions.RuntimePluginCatalog.Create([]));
            builder.Services.AddScoped(sp => new Gateway.Abstractions.GatewayReleaseVerifier(
                sp.GetRequiredService<Gateway.Abstractions.IRuntimePluginCatalog>()));

            // System Settings Handlers
            builder.Services.AddScoped<SystemSettingsCommandHandler>();

            // UseCase Handlers (Commands) - EXISTING
            builder.Services.AddScoped<CreateSnapshotCommandHandler>();
            builder.Services.AddScoped<PublishSnapshotCommandHandler>();
            builder.Services.AddScoped<RollbackSnapshotCommandHandler>();

            builder.Services.AddScoped<GetGatewayDeletionEligibilityQueryHandler>();

            // Route UseCase Handlers
            builder.Services.AddScoped<CreateRouteCommandHandler>();
            builder.Services.AddScoped<ReplaceRouteCommandHandler>();
            builder.Services.AddScoped<DeleteRouteCommandHandler>();
            builder.Services.AddScoped<EnableRouteCommandHandler>();
            builder.Services.AddScoped<DisableRouteCommandHandler>();
            builder.Services.AddScoped<GetRouteStatusCommandHandler>();
            builder.Services.AddScoped<RouteValidator>();
            builder.Services.AddScoped<ValidateRouteCommandHandler>();
            builder.Services.AddScoped<ValidateRouteDraftCommandHandler>();
            builder.Services.AddScoped<PreviewRouteQueryHandler>();
            builder.Services.AddScoped<GetEffectiveRouteQueryHandler>();
            builder.Services.AddScoped<ListRoutesQueryHandler>();
            builder.Services.AddScoped<GetRouteQueryHandler>();
            builder.Services.AddScoped<RouteHistoryQueryHandler>();

            // Service UseCase Handlers
            builder.Services.AddScoped<CreateServiceCommandHandler>();
            builder.Services.AddScoped<UpdateServiceCommandHandler>();
            builder.Services.AddScoped<DeleteServiceCommandHandler>();
            builder.Services.AddScoped<GetServiceQueryHandler>();
            builder.Services.AddScoped<ListServicesQueryHandler>();
            builder.Services.AddScoped<GetServiceRoutesQueryHandler>();
            // GlobalConfiguration UseCase Handlers
            builder.Services.AddScoped<GetGlobalConfigurationQueryHandler>();
            builder.Services.AddScoped<UpdateGlobalConfigurationCommandHandler>();
            // Snapshot UseCase Handlers
            builder.Services.AddScoped<ListSnapshotsQueryHandler>();
            builder.Services.AddScoped<GetSnapshotQueryHandler>();
            builder.Services.AddScoped<PreviewSnapshotCommandHandler>();
            builder.Services.AddScoped<ValidateSnapshotCommandHandler>();
            builder.Services.AddScoped<CompareSnapshotsQueryHandler>();
            builder.Services.AddScoped<CloneSnapshotCommandHandler>();
            builder.Services.AddScoped<ExportSnapshotQueryHandler>();
            builder.Services.AddScoped<GetSnapshotDeploymentQueryHandler>();
            // Publication UseCase Handlers
            builder.Services.AddScoped<ListPublicationsQueryHandler>();
            builder.Services.AddScoped<GetCurrentPublicationQueryHandler>();
            builder.Services.AddScoped<GetPublicationHistoryQueryHandler>();
            builder.Services.AddScoped<GetPublicationDetailQueryHandler>();
            builder.Services.AddScoped<CreatePublicationCommandHandler>();
            builder.Services.AddScoped<ExecutePublicationCommandHandler>();
            builder.Services.AddScoped<GetPublicationProgressQueryHandler>();
            builder.Services.AddScoped<GetPublicationDiffQueryHandler>();
            builder.Services.AddScoped<CancelPublicationCommandHandler>();
            // Plugin UseCase Handlers
            builder.Services.AddScoped<InstallPluginCommandHandler>();
            builder.Services.AddScoped<GetPluginQueryHandler>();
            builder.Services.AddScoped<UninstallPluginCommandHandler>();
            builder.Services.AddScoped<EnablePluginCommandHandler>();
            builder.Services.AddScoped<DisablePluginCommandHandler>();
            builder.Services.AddScoped<ListPluginsQueryHandler>();
            builder.Services.AddScoped<ListAvailablePluginsQueryHandler>();
            builder.Services.AddScoped<UpgradePluginCommandHandler>();
            builder.Services.AddScoped<UpdatePluginConfigurationCommandHandler>();
            builder.Services.AddScoped<GetPluginCatalogQueryHandler>();
            builder.Services.AddScoped<GetPluginCatalogEntryQueryHandler>();
            builder.Services.AddScoped<RegisterPluginCommandHandler>();
            builder.Services.AddScoped<ReplacePluginRegistrationCommandHandler>();
            builder.Services.AddScoped<UnregisterPluginCommandHandler>();
            builder.Services.AddScoped<ListPluginRegistrationsQueryHandler>();
            builder.Services.AddScoped<GetPluginRegistrationQueryHandler>();
            builder.Services.AddScoped<GetPluginReferencesQueryHandler>();
            builder.Services.AddScoped<GetPluginSettingsQueryHandler>();
            builder.Services.AddScoped<GetPluginConfigurationSchemaQueryHandler>();
            builder.Services.AddScoped<PluginDefaultConfigurationUseCases>();
            builder.Services.AddScoped<PluginSettingsCommandHandler>();
            builder.Services.AddScoped<ServicePluginBindingCommandHandler>();
            builder.Services.AddScoped<RoutePluginBindingCommandHandler>();
            builder.Services.AddScoped<GetPluginObservationsQueryHandler>();
            builder.Services.AddScoped<GetGatewayPluginObservationsQueryHandler>();
            // Runtime UseCase Handlers
            builder.Services.AddScoped<GetRuntimeStatusQueryHandler>();
            builder.Services.AddScoped<GetAllGatewaysQueryHandler>();
            builder.Services.AddScoped<GetDeliveryMetricsQueryHandler>();
            builder.Services.AddScoped<GetGatewayRuntimeDetailQueryHandler>();
            builder.Services.AddScoped<ReconcileGatewayCommandHandler>();
            // License UseCase Handlers
            builder.Services.AddScoped<CreateLicenseCommandHandler>();
            builder.Services.AddScoped<GetLicenseQueryHandler>();
            builder.Services.AddScoped<ListLicensesQueryHandler>();
            builder.Services.AddScoped<ActivateLicenseCommandHandler>();
            builder.Services.AddScoped<UpdateLicenseCommandHandler>();
            builder.Services.AddScoped<RenewLicenseCommandHandler>();
            builder.Services.AddScoped<RevokeLicenseCommandHandler>();
            // Audit UseCase Handlers
            builder.Services.AddScoped<GetAuditLogsQueryHandler>();
            builder.Services.AddScoped<GetAuditLogByIdQueryHandler>();
            builder.Services.AddScoped<GetAuditStatsQueryHandler>();

            // Identity UseCase Handlers (session/refresh token management)
            builder.Services.AddScoped<CreateSessionCommandHandler>();
            builder.Services.AddScoped<RefreshAccessTokenCommandHandler>();
            builder.Services.AddScoped<RevokeSessionCommandHandler>();
            builder.Services.AddScoped<RevokeRefreshTokenCommandHandler>();
            builder.Services.AddScoped<GetUserSessionsQueryHandler>();
            builder.Services.AddScoped<RotateRefreshTokenCommandHandler>();
            // User administration (IAM-15)
            builder.Services.AddScoped<CreateUserCommandHandler>();
            builder.Services.AddScoped<GetUserQueryHandler>();
            builder.Services.AddScoped<ListUsersQueryHandler>();
            builder.Services.AddScoped<UpdateUserCommandHandler>();
            builder.Services.AddScoped<EnableUserCommandHandler>();
            builder.Services.AddScoped<DisableUserCommandHandler>();
            // Role management (IAM-05)
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.CreateRoleCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.GetRoleQueryHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.GetRolesQueryHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.UpdateRoleDescriptionCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.RenameRoleCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.ActivateRoleCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.DeactivateRoleCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.AssignPermissionToRoleCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.RemovePermissionFromRoleCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.AssignRoleCommandHandler>();
            builder.Services.AddScoped<BitWrite.OcelotConsole.Application.UseCases.Role.RemoveRoleCommandHandler>();
            builder.Services.Configure<BitWrite.OcelotConsole.Application.UseCases.Identity.JitProvisionOptions>(
                builder.Configuration.GetSection(BitWrite.OcelotConsole.Application.UseCases.Identity.JitProvisionOptions.SectionName));
            var jitProvisionOptions = builder.Configuration.GetSection(BitWrite.OcelotConsole.Application.UseCases.Identity.JitProvisionOptions.SectionName)
                .Get<BitWrite.OcelotConsole.Application.UseCases.Identity.JitProvisionOptions>() ?? new BitWrite.OcelotConsole.Application.UseCases.Identity.JitProvisionOptions();
            builder.Services.AddSingleton(jitProvisionOptions);
            builder.Services.AddScoped<JitProvisionCommandHandler>();

            // IAM bootstrap (T-17): deployment-supplied secure config only; no default credentials.
            var bootstrapOptions = builder.Configuration.GetSection("Iam:BootstrapInitialAdmin").Get<BootstrapInitialAdminOptions>() ?? new BootstrapInitialAdminOptions();
            builder.Services.AddSingleton(bootstrapOptions);
            builder.Services.AddScoped<BootstrapInitialAdminCommandHandler>();
            builder.Services.AddHostedService<BootstrapInitialAdminHostedService>();
            // Gateway session and bootstrap-secret contracts.
            builder.Services.AddSingleton(new GatewayBootstrapOptions(
                builder.Configuration["Gateway:SessionPepper"] ?? string.Empty));
            builder.Services.AddSingleton<AppInterfaces.IGatewaySessionRepository, RedisGatewaySessionRepository>();
            builder.Services.AddScoped<AppRuntime.IGatewayInventoryReadService, GatewayInventoryReadService>();
            builder.Services.AddScoped<RegisterGatewayBootstrapSecretCommandHandler>();
            builder.Services.AddScoped<RevokeGatewayBootstrapSecretCommandHandler>();
            builder.Services.AddScoped<AcquireGatewaySessionCommandHandler>();

            // Gateway UseCase Handlers
            builder.Services.AddScoped<RegisterGatewayCommandHandler>();
            builder.Services.AddScoped<GetGatewayQueryHandler>();
            builder.Services.AddScoped<ListGatewaysQueryHandler>();
            builder.Services.AddScoped<UpdateGatewayCommandHandler>();
            builder.Services.AddScoped<UpdateGatewayStatusCommandHandler>();
            builder.Services.AddScoped<DeleteGatewayCommandHandler>();

            // Domain Event Dispatcher
            builder.Services.AddScoped<AppInterfaces.IDomainEventDispatcher, DomainEventDispatcher>();

            // IAM-12 security-state propagation (session/refresh revocation + invalidation/version signals)
            builder.Services.AddScoped<AppInterfaces.IAuthorizationStatePropagationService, AuthorizationStatePropagationService>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.UserDisabled>, UserDisabledPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.RoleDeactivated>, RoleDeactivatedPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.RoleActivated>, RoleActivatedPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.RoleRenamed>, RoleRenamedPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.RoleUpdated>, RoleUpdatedPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.PermissionAddedToRole>, PermissionAddedToRolePropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.PermissionRemovedFromRole>, PermissionRemovedFromRolePropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.RoleAssignedToUser>, RoleAssignedToUserPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.RoleRemovedFromUser>, RoleRemovedFromUserPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.LocalCredentialChanged>, LocalCredentialChangedPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.LocalCredentialReset>, LocalCredentialResetPropagationHandler>();
            builder.Services.AddScoped<AppInterfaces.IDomainEventHandler<BitWrite.OcelotConsole.Domain.Events.LocalCredentialLockedOut>, LocalCredentialLockedOutPropagationHandler>();

            // Background Services
            builder.Services.AddHostedService<OutboxPublisher>();
            builder.Services.AddHostedService<GatewayActivationProcessor>();
            if (!string.IsNullOrEmpty(builder.Configuration["Gateway:NodeName"]))
            {
                builder.Services.AddHostedService<RuntimeAdapters.RuntimeAdapter>();
            }

            // Add Swagger/OpenAPI
            builder.Services.AddEndpointsApiExplorer();
            builder.Services.AddSwaggerGen(c =>
            {
                c.CustomSchemaIds(type => type.FullName!.Replace("+", "."));
                c.SwaggerDoc("v1", new()
                {
                    Title = "BitWrite Ocelot Console API",
                    Version = "v1",
                    Description = "Management API for Ocelot Gateway Configuration"
                });

                c.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
                {
                    Description = "JWT Authorization header using the Bearer scheme",
                    Name = "Authorization",
                    In = Microsoft.OpenApi.Models.ParameterLocation.Header,
                    Type = Microsoft.OpenApi.Models.SecuritySchemeType.ApiKey,
                    Scheme = "Bearer"
                });

                c.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
                {
                    {
                        new Microsoft.OpenApi.Models.OpenApiSecurityScheme
                        {
                            Reference = new Microsoft.OpenApi.Models.OpenApiReference
                            {
                                Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme,
                                Id = "Bearer"
                            }
                        },
                        Array.Empty<string>()
                    }
                });
            });

            // Add JWT Authentication — symmetric key validation against the same
            // signing key used by SecurityService to issue tokens (§16).
            builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidateAudience = true,
                        ValidateLifetime = true,
                        ValidateIssuerSigningKey = true,
                        ValidIssuer = builder.Configuration["Security:Issuer"],
                        ValidAudience = builder.Configuration["Security:Audience"],
                        IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                            System.Text.Encoding.UTF8.GetBytes(builder.Configuration["Security:SigningKey"])),
                        ClockSkew = TimeSpan.Zero,
                        RoleClaimType = BitWrite.OcelotConsole.Infrastructure.Services.SecurityService.RoleClaimType,
                    };
                    options.MapInboundClaims = false;
                });

            builder.Services.AddAuthorization(options =>
            {
                // Legacy role-based policies removed/migrated in IAM-08; permission-based policies (perm:*) are provided dynamically.
                // Endpoint-to-permission mapping is gated (P-GATE-1/2) and applied in IAM-09/10.
            });

            var app = builder.Build();

            // Resolve the plugin catalog at startup so a missing or broken plugin
            // is visible in the log immediately, not on the first config request.
            _ = app.Services.GetRequiredService<AppInterfaces.IConfigurationPluginCatalog>();

            // Background work has no request to name an environment, so it needs the
            // configured one. Said once at startup rather than as an exception per
            // retry inside the poller that needs it.
            if (string.IsNullOrWhiteSpace(app.Configuration[EnvironmentContextRegistration.ConfigurationKey]))
            {
                app.Logger.LogWarning(
                    "No '{Key}' configured, so background work has no environment. Requests are unaffected — they name their own. Set it to the environment this installation serves.",
                    EnvironmentContextRegistration.ConfigurationKey);
            }

            // Configure the HTTP request pipeline.
            app.UseMiddleware<GlobalExceptionMiddleware>();
            app.UseMiddleware<CorrelationIdMiddleware>();
            app.UseCors(DashboardCorsPolicy);

            app.UseMiddleware<AuthenticationThrottleMiddleware>();

            if (app.Environment.IsDevelopment())
            {
                app.UseSwagger();
                app.UseSwaggerUI();
            }

            app.UseHttpsRedirection();
            app.UseAuthentication();
            app.UseAuthorization();
            app.MapControllers();

            // Seed admin user for development (admin / admin)
            if (app.Environment.IsDevelopment())
            {
                SeedAdminUserAsync(app.Services, bootstrapOptions).GetAwaiter().GetResult();
            }

            app.Run();

            static async Task SeedAdminUserAsync(IServiceProvider services, BootstrapInitialAdminOptions options)
            {
                if (!options.Enabled)
                    return;

                using var scope = services.CreateScope();
                var userRepo = scope.ServiceProvider.GetRequiredService<AppInterfaces.IUserRepository>();
                var credentialRepo = scope.ServiceProvider.GetRequiredService<AppInterfaces.ILocalCredentialRepository>();
                var passwordHasher = scope.ServiceProvider.GetRequiredService<AppInterfaces.IPasswordHasher>();
                var roleRepo = scope.ServiceProvider.GetRequiredService<AppInterfaces.IRoleRepository>();
                var permCatalog = scope.ServiceProvider.GetRequiredService<BitWrite.OcelotConsole.Application.Permissions.IPermissionCatalog>();

                var username = options.Username ?? "admin";
                var password = options.Password;

                if (string.IsNullOrWhiteSpace(password))
                    throw new InvalidOperationException(
                        "Iam:BootstrapInitialAdmin:Password must be set to seed the initial admin user.");
                if (password.Length < 8)
                    throw new InvalidOperationException(
                        "Iam:BootstrapInitialAdmin:Password must be at least 8 characters.");

                var existingUsers = await userRepo.GetAllAsync();
                if (existingUsers.Count == 0)
                {
                    // Ensure Admin role exists
                    var adminRoleId = await roleRepo.GetIdByNameAsync(options.RoleName);
                    AppRole adminRole;
                    if (adminRoleId is null)
                    {
                        try
                        {
                            adminRole = AppRole.Create(BitWrite.OcelotConsole.Domain.ValueObjects.Identity.RoleId.New(), options.RoleName, "Initial administrator bootstrap role", "system");
                            await roleRepo.AddAsync(adminRole);
                            adminRoleId = adminRole.Id;
                        }
                        catch (DomainException)
                        {
                            // Role may exist with different case (e.g. "admin" vs "Admin")
                            adminRoleId = await roleRepo.GetIdByNameAsync(options.RoleName);
                            if (adminRoleId is null)
                                throw;
                            adminRole = await roleRepo.GetByIdAsync(adminRoleId);
                        }
                    }
                    else
                    {
                        adminRole = await roleRepo.GetByIdAsync(adminRoleId);
                    }

                    // Assign all catalog permissions to Admin role
                    if (adminRole is not null)
                    {
                        foreach (var perm in permCatalog.GetAll())
                        {
                            if (!adminRole.Permissions.Contains(perm.Code))
                            {
                                adminRole.AddPermission(perm.Code, "system");
                            }
                        }
                        await roleRepo.UpdateAsync(adminRole);
                    }

                    // Create admin user
                    var userId = BitWrite.OcelotConsole.Domain.ValueObjects.Identity.UserId.New();
                    var user = BitWrite.OcelotConsole.Domain.Aggregates.User.User.CreateLocal(userId, username, null, null, "system");
                    await userRepo.AddAsync(user);

                    var hashedPassword = await passwordHasher.HashPasswordAsync(password);
                    var credential = BitWrite.OcelotConsole.Domain.Aggregates.User.LocalCredential.Create(
                        userId,
                        password,
                        BitWrite.OcelotConsole.Domain.ValueObjects.Identity.PasswordHash.From(hashedPassword, "SHA-256", 1),
                        "system"
                    );
                    await credentialRepo.AddAsync(credential);

                    if (adminRoleId is not null && adminRole is not null)
                    {
                        user.AssignRole(adminRoleId, "system");
                        await userRepo.UpdateAsync(user);
                    }
                }
            }
        }
    }
}
