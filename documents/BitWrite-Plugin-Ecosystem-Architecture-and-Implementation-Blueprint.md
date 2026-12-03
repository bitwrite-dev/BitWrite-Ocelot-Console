# BitWrite Ocelot Console --- Plugin Ecosystem Architecture & Implementation Blueprint

> **Document type:** Architecture Decision + Engineering Mission /
> Implementation Specification\
> **Status:** Approved direction for implementation planning\
> **Repository:** `bitwrite-dev/BitWrite-Ocelot-Console`, branch `develop`\
> **Historical documentation baseline:** source archive
> `BitWrite-Ocelot-Console-develop.zip`, commit
> `c936c4334aa8b9277620374d5b34f0ac4ecca542`. This is the source
> inspected for this Blueprint, not necessarily the current `develop`
> HEAD.\
> **Last recorded `develop` integration state:** commit `b8aba7d`, the
> PR #825 merge reported with this documentation. Re-check `develop`
> before treating it as the current HEAD.\
> **Previous audit source snapshot:** commit `5304d8e`, used only for
> the read-only Plugin/Capability architecture audit. Its findings are
> historical and are not a full audit of `b8aba7d` or the current
> `develop` branch.\
> **Current project target framework:** `.NET 10`\
> **Current Gateway Ocelot package:** `18.0.0`\
> **Primary audience:** AI coding agent, maintainers, and third-party
> Plugin developers

------------------------------------------------------------------------

## 1. Mission

Transform BitWrite Ocelot Console from a product that can discover and
execute a limited configuration-contributing assembly into a
**production-grade, extensible API Gateway Control Plane and Plugin
Platform**.

The target is not merely to add another Plugin interface. The target is
to establish a complete, versioned, secure, testable, and documented
Plugin ecosystem that:

1.  Allows BitWrite and third-party developers to create independently
    distributable Plugins.
2.  Separates Control Plane capabilities from Gateway Runtime
    capabilities.
3.  Supports Configuration-only, Runtime-only, and Hybrid Plugins.
4.  Allows one Plugin package to expose multiple independent
    capabilities.
5.  Preserves the customer's ability to use their own Ocelot Gateway
    process and deployment model.
6.  Executes Runtime Plugin code **inside the Gateway process**.
7.  Uses NuGet packages and compile-time registration for Runtime
    Plugins; no arbitrary runtime DLL loading in the Gateway.
8.  Makes Plugin requirements and configuration part of the same
    immutable Snapshot and Publication lifecycle as the Ocelot
    configuration.
9.  Prevents a Snapshot from being published to a Gateway that does not
    have the required Runtime Plugin capabilities or compatible
    versions.
10. Provides a stable Public Plugin SDK, documentation, examples,
    compatibility policy, tests, and developer experience.

The finished product must be a **Plugin-ready platform**, not a one-off
Rate Limiting integration.

## 2. Approved architectural decisions

The following decisions are considered approved constraints for this
implementation unless the product owner explicitly changes them.

  -----------------------------------------------------------------------
  Area                                Approved direction
  ----------------------------------- -----------------------------------
  Execution location                  Runtime Plugins execute inside the
                                      Gateway process

  Runtime installation                NuGet package reference,
                                      compile-time registration, Build
                                      and Deploy

  Dynamic loading                     Do not load arbitrary Plugin DLLs
                                      dynamically in Gateway

  Process model                       Embedded/in-process Runtime; no
                                      mandatory Agent or Sidecar

  Gateway ownership                   Do not force customers to replace
                                      their existing Ocelot Gateway with
                                      a BitWrite-owned Gateway
                                      distribution

  Integration                         Provide a supported BitWrite
                                      Gateway Integration package/API
                                      that customers add to their
                                      existing Gateway

  Ocelot baseline                     Start with the repository's current
                                      Ocelot `18.0.0`; design version
                                      compatibility explicitly and expand
                                      later

  Plugin model                        One Plugin may expose one or
                                      multiple Capabilities

  Plugin categories                   Configuration Plugin, Runtime
                                      Plugin, Hybrid Plugin

  Control Plane vs Runtime            Separate contracts,
                                      responsibilities, dependencies, and
                                      execution hosts

  Snapshot                            Remains an immutable, independently
                                      managed artifact

  Ocelot JSON                         Keep `ocelot.json` standard and
                                      Ocelot-compatible; do not inject
                                      BitWrite-only metadata into it

  Runtime configuration               Store separately from standard
                                      Ocelot JSON and bind it to the same
                                      Snapshot

  Public SDK                          Provide stable, versioned,
                                      independently consumable Plugin
                                      abstractions; do not make
                                      third-party Plugin authors
                                      reference the product Domain
                                      project
  -----------------------------------------------------------------------

### 2.1 Important interpretation of in-process Runtime

"In-process" means the Plugin implementation is loaded as part of the
Gateway application's normal .NET dependency graph and registered
through its service container and supported Ocelot integration points.

It does **not** mean:

-   Downloading arbitrary DLLs into a running Gateway.
-   Calling `Assembly.LoadFrom` against untrusted Plugin files at
    runtime.
-   Treating `AssemblyLoadContext` as a security sandbox.
-   Replacing the customer's Gateway startup or middleware pipeline
    without an explicit integration contract.
-   Assuming every ASP.NET Core middleware can be inserted at every
    internal Ocelot execution point.

Runtime Plugin changes that add/remove code or dependencies require a
normal application Build/Deploy/restart. Configuration-only changes
should be applied through the supported configuration refresh mechanism
where safe.

### 2.2 Direct replacement of the legacy Plugin implementation

BitWrite Ocelot Console has not shipped an official release. There are
no production installations or external consumers that require backward
compatibility with the existing Plugin implementation.

The legacy Plugin architecture must therefore be replaced directly, not
preserved through compatibility work:

-   No backward compatibility with `IOcelotPlugin`,
    `Domain.Plugins.PluginManifest`, `PluginCapability`, the legacy
    catalog/registry/loader, legacy configuration contribution, legacy
    API/DTOs, or legacy Dashboard behavior is required.
-   Legacy contracts, Domain/Application models, Infrastructure
    registrations, API/DTOs, UI, samples, and tests must be removed or
    rewritten against the new architecture.
-   No adapter or compatibility layer may be added or maintained to
    preserve legacy Plugin contracts.
-   Existing development Redis data and Route bindings may be cleared or
    replaced. No compatible conversion of legacy Plugin data is
    required.
-   API, DTO, persistence-model, and UI designs may change without
    legacy compatibility guarantees.
-   New tests must verify the public Plugin SDK and target behavior;
    tests that merely preserve legacy behavior must be removed or
    rewritten.
-   This policy does not remove Snapshot/Publication or Plugin awareness
    from them. Snapshot and Publication remain first-class and must be
    reimplemented against the new Plugin architecture with no dependency
    on legacy Plugin models or contracts.

## 3. Repository baseline: facts established from the inspected source

This section records the baseline found in the uploaded `develop`
source at commit
`c936c4334aa8b9277620374d5b34f0ac4ecca542`. It is not a description of
the target architecture and must not be confused with the last recorded
`develop` integration state (`b8aba7d`) or the previous audit snapshot
(`5304d8e`). Before implementation, re-inspect the current `develop`
branch as required by `§18.1`.

The previous audit was performed against the separate source snapshot
`5304d8e`. It must not be treated as a complete audit of `b8aba7d` or of
the latest repository state without a fresh repository review.

### 3.1 Solution and technology facts

-   The source projects inspected target `net10.0`.
-   The Gateway node project references `Ocelot` version `18.0.0`.
-   The solution includes Domain, Application, Infrastructure, API,
    Runtime, SDK, Migration, Gateway node, Plugin sample, and test
    projects.
-   `src/BitWrite.OcelotConsole.SDK` is currently a Management API
    Client SDK, not a Public Plugin SDK.
-   `src/BitWrite.OcelotConsole.Runtime` currently contains
    `RuntimeAdapter` and `OcelotConfigApplier`; it is not the Gateway
    Plugin Runtime Host.
-   The sample Plugin is
    `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting`.

Relevant project files:

-   `src/BitWrite.OcelotConsole.Domain/BitWrite.OcelotConsole.Domain.csproj`
-   `src/BitWrite.OcelotConsole.Application/BitWrite.OcelotConsole.Application.csproj`
-   `src/BitWrite.OcelotConsole.Infrastructure/BitWrite.OcelotConsole.Infrastructure.csproj`
-   `src/BitWrite.OcelotConsole.Runtime/BitWrite.OcelotConsole.Runtime.csproj`
-   `src/BitWrite.OcelotConsole.SDK/BitWrite.OcelotConsole.SDK.csproj`
-   `nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj`
-   `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/BitWrite.OcelotConsole.Plugin.RateLimiting.csproj`

### 3.2 Current Plugin contract

Current contract:

`src/BitWrite.OcelotConsole.Domain/Plugins/IOcelotPlugin.cs`

``` csharp
public interface IOcelotPlugin
{
    PluginManifest Manifest { get; }
    void ConfigureRoute(PluginRouteContext context);
}
```

Current manifest:

`src/BitWrite.OcelotConsole.Domain/Plugins/PluginManifest.cs`

It contains:

-   `Id`
-   `Name`
-   `Version`
-   `Description`
-   `Scope`
-   `Capabilities`
-   `ConfigurationSchemaJson`
-   `DefaultConfiguration`

Current route context:

`src/BitWrite.OcelotConsole.Domain/Plugins/PluginRouteContext.cs`

It exposes:

-   A `RouteConfiguration`
-   Effective Plugin configuration as JSON
-   A mutable `PluginRouteContributions` object

The current `PluginRouteContributions` exposes only `RateLimitOptions`.

**Finding:** This is a narrow Configuration Contribution contract. It
has no Gateway request context, no Runtime registration contract, no DI
registration contract, no lifecycle contract for Gateway
startup/shutdown, no Runtime capability configuration, and no public
extension model for third-party developers.

The current interface documentation itself says Runtime middleware
Plugins will use a separate contract later. That future contract has not
been implemented in the inspected source.

### 3.3 Current discovery and loading

Relevant files:

-   `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginAssemblyLoader.cs`
-   `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginLoadContext.cs`
-   `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginCatalog.cs`
-   `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginsOptions.cs`
-   `src/BitWrite.OcelotConsole.Api/Program.cs`

Observed behavior:

-   The Control Plane scans the configured `Plugins:Directory` at
    startup.
-   The scan uses top-level `*.dll` files.
-   Each Plugin assembly is loaded in a collectible
    `AssemblyLoadContext`.
-   The Domain contract assembly is shared with the host to preserve
    type identity.
-   Plugin classes are instantiated through `Activator.CreateInstance`.
-   A parameterless public constructor is required by the current
    loader.
-   Constructor failures are swallowed by the loader.
-   Assembly load errors are logged and skipped.
-   The catalog is registered as a Singleton and is effectively fixed
    for the host lifetime.
-   Duplicate manifest IDs are assigned into a dictionary; there is no
    explicit duplicate-ID rejection/reporting policy.
-   The loader does not establish a trusted package source, package
    signature validation, package provenance, or a full
    dependency/install lifecycle.

**Finding:** This is startup assembly discovery for Control Plane
Configuration Plugins, not a production Plugin Package Manager and not a
Gateway Runtime Plugin Host.

### 3.4 Current Plugin management behavior

Relevant files:

-   `src/BitWrite.OcelotConsole.Domain/Aggregates/Plugin/Plugin.cs`
-   `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/`
-   `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginRepository.cs`
-   `src/BitWrite.OcelotConsole.Api/Controllers/PluginsController.cs`
-   `dashboard/src/features/plugins/plugin-page.tsx`

Current operations include discovery/listing, install, enable, disable,
uninstall, upgrade, and configuration update.

Important implementation facts:

-   `InstallPluginCommandHandler` looks up the Plugin implementation in
    the already-loaded `IPluginRegistry`.
-   It takes identity and metadata from the discovered Manifest, rather
    than trusting client-supplied identity values.
-   It stores an installed Plugin record in Redis.
-   It does not download, extract, or install a NuGet package.
-   `UpgradePluginCommandHandler` changes the stored version value
    through `Plugin.Upgrade`; it does not replace the loaded assembly or
    deploy a new package.
-   `UninstallPluginCommandHandler` invokes the aggregate's
    soft-uninstall behavior; it does not remove a package from disk or
    unload the assembly.
-   `Enable` and `Disable` change the persisted Plugin record; they do
    not dynamically register/unregister code in the running process.
-   The Dashboard's Available Plugins section is explicitly described as
    Plugins discovered on the current host.
-   The Dashboard currently edits Plugin-wide configuration through a
    JSON editor.
-   The route wizard selects installed Plugins and supports per-route
    configuration overrides.

**Finding:** Current Install/Upgrade/Uninstall names describe persisted
Control Plane registration state, not actual package deployment
lifecycle. The implementation and UI must be made explicit about this
distinction.

### 3.5 Current configuration generation

Relevant files:

-   `src/BitWrite.OcelotConsole.Domain/Services/ConfigurationBuilder.cs`
-   `src/BitWrite.OcelotConsole.Domain/Plugins/PluginRouteContext.cs`
-   `src/BitWrite.OcelotConsole.Domain/Services/ConfigurationCanonicalizer.cs`
-   `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/RateLimitingPlugin.cs`

Observed behavior:

1.  `ConfigurationBuilder` reads Route Plugin bindings.
2.  It finds the persisted installed Plugin record.
3.  It checks `IsEnabled`.
4.  It looks up the implementation in the in-memory registry.
5.  It passes route override configuration if nonblank; otherwise
    Plugin-wide configuration.
6.  The implementation may contribute to the generated Route.
7.  The only currently supported contribution slot is
    `RateLimitOptions`.
8.  If an installed Plugin is missing, disabled, or not deployed on the
    Control Plane host, it is silently skipped.
9.  If the Plugin contributes no RateLimit options, the builder falls
    back to the Route's own RateLimit options.

The Rate Limiting sample currently:

-   Implements `IOcelotPlugin`.
-   Declares `PluginScope.Global`.
-   Declares one capability key.
-   Provides JSON Schema and default JSON configuration.
-   Parses `limit` and `period`.
-   Contributes `OcelotRateLimitOptions`.

The sample schema also declares `clientIdHeader` and `whitelist`, but
the sample parser does not consume those fields. This is a mismatch
between the advertised schema and the actual implementation.

**Finding:** Configuration Plugin contribution works for the narrow Rate
Limiting sample, but unknown/missing required Plugins can produce a
configuration without the intended behavior. Silent skipping is
unacceptable for a required capability.

### 3.6 Schema and configuration validation

Relevant files:

-   `src/BitWrite.OcelotConsole.Domain/Plugins/PluginManifest.cs`
-   `src/BitWrite.OcelotConsole.Api/DTOs/PluginDtos.cs`
-   `src/BitWrite.OcelotConsole.Api/Mapping/RouteRequestMapper.cs`
-   `dashboard/src/features/plugins/plugin-page.tsx`
-   `dashboard/src/features/routes-wizard/create-route-wizard.tsx`

Observed behavior:

-   Manifest Schema is returned by the Available Plugins API.
-   Plugin-wide configuration is edited as raw JSON in the Dashboard.
-   Route-level Plugin configuration is stored as a JSON override.
-   Route binding mapping creates Plugin bindings from IDs and
    configuration values.
-   The current implementation does not establish a complete JSON Schema
    validation pipeline covering API input, Plugin-wide configuration,
    route overrides, and Snapshot validation.
-   The Rate Limiting sample silently returns no contribution when JSON
    parsing fails.

**Required outcome:** The Manifest's declared Schema must become an
enforced contract, not display-only metadata. Invalid configuration must
be reported before Snapshot creation and must never silently remove a
required behavior.

### 3.7 Current Snapshot and Publication integration

Relevant files:

-   `src/BitWrite.OcelotConsole.Application/UseCases/Snapshot/CreateSnapshotCommandHandler.cs`
-   `src/BitWrite.OcelotConsole.Domain/Services/SnapshotComposition.cs`
-   `src/BitWrite.OcelotConsole.Domain/Services/ConfigurationBuilder.cs`
-   `src/BitWrite.OcelotConsole.Application/UseCases/Publication/`
-   `src/BitWrite.OcelotConsole.Api/Controllers/SnapshotsController.cs`
-   `src/BitWrite.OcelotConsole.Api/Controllers/PublicationsController.cs`

Observed behavior:

-   `CreateSnapshotCommandHandler` loads Plugins and passes them to the
    Configuration Builder.
-   Snapshot eligibility currently checks Draft state on Routes,
    Services, and Global Configuration.
-   It does not check Plugin lifecycle/configuration changes as
    independent pending changes.
-   After storing a Snapshot, it marks Routes, Services, and Global
    Configuration as captured.
-   Plugin Aggregate has no equivalent Draft/Captured state in the
    inspected implementation.
-   `ConfigurationBuilder` returns only `Routes` and
    `GlobalConfiguration` in the Ocelot configuration object.
-   `SnapshotComposition.PluginVersions` tries to read a
    `PluginConfigurations` or `Plugins` array from Snapshot JSON.
-   The generated configuration currently does not emit either of those
    arrays.
-   Therefore Plugin version extraction from actual generated Snapshot
    content cannot be relied on and will normally return an empty list.
-   Snapshot content remains the Ocelot JSON document; there is no
    implemented multi-file Plugin Runtime deployment artifact in the
    current flow.

**Finding:** Plugin configuration can influence the generated Ocelot
Route, but Plugin state/version/dependencies are not sealed as a
first-class part of Snapshot. Plugin-only changes can also be excluded
by the current Draft eligibility guard.

### 3.8 Current Gateway

Relevant files:

-   `nodes/ocelot.gateway.node-1/Program.cs`
-   `nodes/ocelot.gateway.node-1/Configuration/ConfigurationSubscriber.cs`
-   `nodes/ocelot.gateway.node-1/Configuration/OcelotConfigurationWriter.cs`
-   `nodes/ocelot.gateway.node-1/Configuration/ConfigurationReloader.cs`
-   `nodes/ocelot.gateway.node-1/Configuration/GatewayRegistrar.cs`
-   `nodes/ocelot.gateway.node-1/Configuration/GatewayStartupValidator.cs`
-   `nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj`

Observed behavior:

-   The Gateway references Ocelot `18.0.0`.
-   It receives the published configuration through the existing
    Redis-backed publication/subscription flow.
-   It writes the received Ocelot JSON to the environment-specific
    Ocelot configuration file.
-   It signals Ocelot's configuration change token/polling mechanism to
    reload configuration.
-   It registers itself with the Control Plane and reports status.
-   The pipeline currently calls `app.UseOcelot()` without a BitWrite
    Plugin Runtime composition mechanism.
-   The Gateway project does not reference a BitWrite Public Plugin
    Abstractions package or Runtime Plugin package.
-   No Plugin Runtime inventory/capability report is present in the
    Gateway registration/heartbeat contract in the inspected code.

**Finding:** The Gateway has a working configuration delivery/reload
foundation, but it does not yet host or report Runtime Plugins.

### 3.9 Current SDK and architecture dependency problem

`src/BitWrite.OcelotConsole.SDK` currently references the Domain project
and provides management API client functionality.

The sample Plugin also references the product Domain project directly:

`Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/BitWrite.OcelotConsole.Plugin.RateLimiting.csproj`

**Finding:** Third-party Plugin developers would be coupled to internal
product Domain assemblies and implementation details. This is not an
acceptable Public SDK boundary.

The public contracts must be extracted into stable package(s)
independent of the product Domain and Application layers.

### 3.10 Current tests

Existing Plugin-focused tests include:

-   `tests/BitWrite.OcelotConsole.Domain.Tests/Services/PluginContributionTests.cs`
-   `tests/BitWrite.OcelotConsole.Infrastructure.Tests/Plugins/PluginAssemblyLoaderTests.cs`
-   `tests/BitWrite.OcelotConsole.Infrastructure.Tests/Plugins/PluginEndToEndTests.cs`
-   `tests/BitWrite.OcelotConsole.Application.Tests/UseCases/Plugins/PluginUseCaseTests.cs`
-   `tests/BitWrite.OcelotConsole.Domain.Tests/Services/SnapshotCompositionTests.cs`

These tests provide a starting point for the current configuration
contribution path. They do not establish the full Public SDK, Gateway
Runtime lifecycle, runtime extension ordering, package compatibility,
Runtime inventory, immutable Plugin lock in Snapshot, or end-to-end
third-party Plugin experience.

### 3.11 Build verification limitation

The inspected environment did not contain the `dotnet` CLI. Therefore
this review is a static source review; no claim is made that the
solution or tests were rebuilt during this inspection.

The implementation agent must run restore/build/test in a suitable .NET
10 environment and record the actual results.

------------------------------------------------------------------------

## 4. Target architecture

The target must have two distinct execution hosts and a shared Plugin
identity/manifest model.

``` text
                    THIRD-PARTY PLUGIN AUTHORS
                               |
                         Public Plugin SDK
                               |
                  NuGet Plugin Package(s)
                               |
                +--------------+--------------+
                |                             |
        CONTROL PLANE HOST              GATEWAY HOST
        BitWrite Ocelot Console         Customer's Ocelot app
                |                             |
      Plugin Catalog / Registry       BitWrite Gateway Integration
      Manifest / Configuration        Plugin Runtime Composition
      UI Schema / Validation          DI / Middleware / Handlers
      Configuration Builder           Runtime capability execution
      Snapshot / Publication          Ocelot 18 pipeline
                |                             |
                +------ Immutable Snapshot ---+
                       ocelot.json
                       extensions.json
                       manifest.json
```

### 4.1 Control Plane responsibilities

The Control Plane is responsible for:

-   Discovering and cataloging Control Plane-compatible Plugin metadata.
-   Presenting Plugin identity, version, description, capabilities,
    dependencies, compatibility, and configuration schemas.
-   Managing installed/available/enabled/disabled/retired states at the
    Control Plane configuration level.
-   Validating Plugin-wide and per-resource configuration.
-   Building standard Ocelot JSON.
-   Building the BitWrite Runtime Extension configuration document.
-   Resolving dependencies and conflicts.
-   Determining which Runtime capabilities are required by the resulting
    Snapshot.
-   Producing immutable Snapshot artifacts.
-   Validating target Gateway Runtime inventories before publication.
-   Recording audit, provenance, Plugin versions, package digests, and
    compatibility.
-   Managing rollback by republishing an earlier immutable Snapshot.

The Control Plane must not execute Gateway request middleware or pretend
that a Runtime Plugin is active merely because its metadata is
registered in Redis.

### 4.2 Gateway responsibilities

The Gateway is responsible for:

-   Running the customer's Ocelot application.
-   Registering compile-time installed Runtime Plugin packages through
    DI.
-   Composing supported Runtime extension points before the Ocelot
    pipeline is built.
-   Loading the Runtime extension configuration associated with the
    published Snapshot.
-   Executing Runtime capabilities in the same process as Ocelot.
-   Providing a controlled request context/shared feature context for
    cooperating Plugins.
-   Reporting its installed Plugin packages, versions, digests, and
    capabilities to the Control Plane.
-   Rejecting or withholding activation of a Snapshot whose required
    Runtime dependencies are unavailable or incompatible.
-   Reporting Runtime activation/configuration errors and health status.

The Gateway owns actual execution. The Control Plane owns desired
configuration and publication.

### 4.3 Public SDK package boundaries

Create independently versioned packages. Names may be refined during
implementation, but boundaries must remain.

  -----------------------------------------------------------------------------------
  Package                                         Responsibility
  ----------------------------------------------- -----------------------------------
  `BitWrite.OcelotConsole.Plugin.Abstractions`    Stable manifest, Plugin identity,
                                                  capability descriptors,
                                                  configuration contract, shared SDK
                                                  abstractions

  `BitWrite.OcelotConsole.Plugin.Configuration`   Control Plane Configuration Plugin
                                                  contracts and contribution context

  `BitWrite.OcelotConsole.Gateway.Abstractions`   Runtime Plugin contracts, Gateway
                                                  context, capability context,
                                                  diagnostics and lifecycle

  `BitWrite.OcelotConsole.Gateway.Ocelot`         Supported integration with Ocelot
                                                  and registration APIs; its
                                                  adapter is version-specific to
                                                  Ocelot, not a legacy Plugin
                                                  compatibility layer

  `BitWrite.OcelotConsole.SDK`                    Existing Management API Client;
                                                  keep distinct from Plugin authoring
                                                  contracts
  -----------------------------------------------------------------------------------

The exact number of NuGet packages may be optimized, but public
contracts must not reference internal Domain, Application,
Infrastructure, or API projects.

The Plugin Abstractions package must have a deliberate compatibility
policy and must not transitively pull in the full Control Plane.

### 4.4 Suggested solution layout

``` text
src/
  BitWrite.OcelotConsole.Domain/
  BitWrite.OcelotConsole.Application/
  BitWrite.OcelotConsole.Infrastructure/
  BitWrite.OcelotConsole.Api/
  BitWrite.OcelotConsole.Runtime/          # Existing Control Plane runtime integration; replace/rename legacy types
  BitWrite.OcelotConsole.SDK/              # Management API Client

  BitWrite.OcelotConsole.Plugin.Abstractions/
  BitWrite.OcelotConsole.Plugin.Configuration/
  BitWrite.OcelotConsole.Gateway.Abstractions/
  BitWrite.OcelotConsole.Gateway.Ocelot/

nodes/
  ocelot.gateway.node-1/

Plugins/
  BitWrite.OcelotConsole.Plugin.RateLimiting/
  BitWrite.OcelotConsole.Plugin.Consumer/
  BitWrite.OcelotConsole.Plugin.Keycloak/

samples/
  ThirdParty.ConfigurationPlugin/
  ThirdParty.RuntimePlugin/
  ThirdParty.HybridPlugin/
```

Do not blindly create every project before defining package dependency
direction and public API. The layout is a target proposal, not a
requirement to duplicate abstractions.

------------------------------------------------------------------------

## 5. Plugin taxonomy and Capability model

A Plugin is a separately versioned, independently identifiable
product/package. A Capability is a specific responsibility the Plugin
offers to one or more hosts.

**Plugin category is determined by the capabilities it implements, not
by a mutually exclusive Plugin type field.** A single Plugin may be
Hybrid.

### 5.1 Configuration Plugin

A Configuration Plugin contributes to the Control Plane configuration
lifecycle.

It may provide:

-   Manifest and capability metadata.
-   Global, Service, Route, or Gateway configuration schemas where
    supported.
-   Default configuration.
-   JSON Schema or another versioned schema format.
-   Configuration validation and diagnostics.
-   Dashboard form metadata.
-   Configuration transformation/contribution to Ocelot JSON.
-   Validation against the selected Ocelot version.
-   Preview/diff support.

It does not execute request-time logic in the Gateway unless it also
implements a Runtime capability.

Examples:

-   A plugin that adds a supported Ocelot configuration section.
-   A configuration-only integration that maps user settings to existing
    Ocelot authentication settings.
-   A configuration generator for a downstream routing feature that is
    already natively supported by the selected Ocelot version.

### 5.2 Runtime Plugin

A Runtime Plugin provides executable code inside the Gateway process.

Supported Runtime capability families should be designed explicitly:

-   ASP.NET Core middleware at approved pipeline locations.
-   Ocelot pipeline overrides only where Ocelot exposes supported public
    hooks.
-   Authentication scheme registration/handlers.
-   Authorization integration/handlers where supported.
-   Ocelot `DelegatingHandler` registration.
-   Gateway startup/service registration.
-   Hosted background services only where a clear lifecycle and shutdown
    contract exists.
-   Request-scoped context/features shared between Runtime Plugins.
-   Runtime health/diagnostics and capability reporting.

Runtime Plugins must not assume arbitrary access to Ocelot
internal/private middleware. The public SDK must expose controlled
extension points, not an unconstrained promise that every internal
pipeline location is extensible.

### 5.3 Hybrid Plugin

A Hybrid Plugin implements both Control Plane and Runtime capabilities.

Examples:

**Consumer Plugin** - Control Plane: schema, settings, validation, UI
metadata, configuration contribution. - Runtime: resolve and validate
Consumer from request claims/header/token and publish a strongly typed
Consumer context for other capabilities.

**Rate Limiting Plugin** - Control Plane: define strategy, limit,
period, partition key and configuration. - Runtime: enforce the selected
policy in the Gateway. - It may consume Consumer context, but must not
own Consumer identity resolution.

**Keycloak Integration** - Configuration-only if it merely configures
standard JWT bearer/Ocelot authentication. - Runtime capability if it
needs custom introspection, user-info lookup, special token validation,
or custom claim mapping. - Do not create a Plugin when existing standard
Ocelot/ASP.NET Core configuration already provides the required
behavior.

### 5.4 Multiple capabilities per Plugin

One Plugin package may declare multiple capabilities. Each capability
must have:

-   Stable key/ID.
-   Display name and description.
-   Host target (`ControlPlane`, `GatewayRuntime`, or both).
-   Capability contract version.
-   Configuration schema/version if it has configuration.
-   Scope(s) where applicable.
-   Dependencies on other capabilities, if any.
-   Compatibility metadata.
-   A clear failure/diagnostic policy.

Capabilities are independently identifiable and validated, even when
delivered in one package.

A capability must not be inferred solely from the Plugin name or package
ID.

### 5.5 Avoid ambiguous current Scope semantics

The current code has both `PluginScope` (`Global`/`Route`) and
`CapabilityScope` (`Route`/`Gateway`/`Global`). These concepts must not
be conflated.

Define separate concepts:

-   **Host:** where a capability executes (`ControlPlane`,
    `GatewayRuntime`).
-   **Configuration scope:** where its configuration can be attached
    (`Global`, `Gateway`, `Service`, `Route`), limited by actual product
    support.
-   **Execution scope:** request, route, gateway process, or background
    lifecycle as appropriate.
-   **Capability type:** configuration contribution, middleware,
    authentication, delegating handler, etc.

Do not retain a single `PluginScope` property as a substitute for these
independent dimensions.

------------------------------------------------------------------------

## 6. Public Plugin developer experience

A third-party developer must be able to create a Plugin without
referencing BitWrite's internal projects.

### 6.1 Expected author workflow

1.  Create a .NET class library.
2.  Reference the appropriate BitWrite Plugin SDK package(s).
3.  Declare a stable Plugin ID and package version.
4.  Declare one or more capabilities.
5.  Implement the relevant Configuration and/or Runtime contracts.
6.  Define and validate configuration schemas.
7.  Add unit and contract tests.
8.  Package and publish to a NuGet feed.
9.  A Control Plane operator makes the Configuration capability
    available/registered.
10. A Gateway owner adds the Runtime package to the Gateway project and
    registers the BitWrite integration.
11. The Gateway reports its installed package inventory.
12. The operator configures and binds the Plugin, validates the
    configuration, creates a Snapshot, and publishes it.
13. The Gateway verifies compatibility and activates the matching
    Runtime configuration.

The Control Plane must not claim it has deployed a Runtime assembly to
the Gateway. Runtime package installation is a Gateway build/deployment
responsibility.

### 6.2 Developer-facing sample projects

Provide complete, buildable samples:

-   Configuration-only Plugin.
-   Runtime-only Plugin.
-   Hybrid Plugin.
-   Plugin with multiple capabilities.
-   Consumer context provider.
-   Rate Limiting capability consuming Consumer context.
-   Standard JWT configuration example that does not unnecessarily
    introduce custom Runtime code.
-   A deliberately invalid Plugin showing contract validation and
    diagnostics.

Samples must use only public NuGet packages and must not reference
product Domain or Infrastructure assemblies.

### 6.3 Public contract quality requirements

-   Stable public namespaces and XML documentation.
-   Semantic versioning.
-   Explicit breaking-change policy.
-   No leaking internal domain entities.
-   No dependency on internal Redis key names or internal persistence
    models.
-   No dependency on Control Plane API DTOs.
-   CancellationToken for asynchronous operations.
-   Clear lifetime semantics for Singleton, Scoped, Transient,
    request-scoped and hosted services.
-   Clear thread-safety requirements.
-   No mutable global static state as a communication mechanism.
-   No hidden synchronous blocking on async work.
-   No use of `.Result` or `.Wait()` in async paths.
-   Diagnostics must identify Plugin ID, capability ID, stage, and
    actionable reason without leaking secrets.

------------------------------------------------------------------------

## 7. Gateway Runtime integration

### 7.1 Compile-time registration model

Runtime Plugin packages are referenced by the Gateway application as
NuGet dependencies.

The customer should be able to register BitWrite integration through a
small, explicit API, conceptually similar to:

``` csharp
builder.Services
    .AddBitWriteGateway(options =>
    {
        options.ControlPlaneEndpoint = "...";
        options.Environment = "...";
    })
    .AddBitWritePlugin<ConsumerRuntimePlugin>()
    .AddBitWritePlugin<RateLimitingRuntimePlugin>();
```

This is illustrative only. Do not copy this API without designing the
actual contracts, registration order, and Ocelot 18 integration
behavior.

The implementation must provide:

-   DI registration.
-   Runtime Plugin discovery from compile-time registrations.
-   Capability catalog.
-   Duplicate ID/version conflict detection.
-   Startup validation.
-   Pipeline composition.
-   Runtime inventory reporting.
-   Snapshot extension configuration loading.
-   Graceful failure and diagnostics.
-   Deterministic activation order.

### 7.2 Ocelot 18 extension points

The Gateway currently targets Ocelot `18.0.0`. Implementation must be
based on the exact Ocelot 18 APIs and package behavior, not on current
Ocelot documentation for newer major versions.

Ocelot 18 documentation describes:

-   `OcelotPipelineConfiguration` for supported middleware
    injection/overrides.
-   Hooks including `PreErrorResponderMiddleware`,
    `PreAuthenticationMiddleware`, `AuthenticationMiddleware`,
    `PreAuthorizationMiddleware`, `AuthorizationMiddleware`, and
    `PreQueryStringBuilderMiddleware`.
-   `AddDelegatingHandler<T>()` for registering downstream HTTP handlers
    through Ocelot's DI integration.

These extension points have ordering and stability implications. In
particular:

-   Do not promise arbitrary insertion into private Ocelot middleware.
-   Do not add middleware after `UseOcelot()` as a general Plugin
    extension mechanism.
-   Do not override Ocelot Authentication or Authorization middleware
    unless the capability explicitly intends to replace the default
    behavior.
-   Do not register a DelegatingHandler without defining route/global
    selection, ordering, naming, configuration, and conflict behavior.
-   Verify every proposed extension point against Ocelot 18.0.0
    source/package and integration tests.
-   Create a compatibility adapter if a later Ocelot version changes
    extension APIs.

Official Ocelot 18 references: - Middleware injection:
https://ocelot.readthedocs.io/*/downloads/en/v18.0/pdf/#page=85 -
Delegating handlers:
https://ocelot.readthedocs.io/*/downloads/en/v18.0/pdf/#page=93

These references are version-specific evidence for the current baseline.
They are not permission to assume the same API behavior in future Ocelot
versions.

### 7.3 Controlled Gateway Extension Context

Expose a controlled context instead of exposing arbitrary internal host
objects.

The Runtime SDK should define an explicit extension context with only
the capabilities needed by Plugins, for example:

-   Service registration context.
-   Approved pipeline extension registration.
-   Ocelot integration registration.
-   Runtime configuration access.
-   Runtime Plugin catalog access.
-   Structured diagnostics/logger.
-   Host/application lifetime.
-   Request-scoped shared feature/context access.
-   Environment and Gateway identity.
-   Cancellation/lifetime signals.

Avoid exposing private Ocelot types as public long-term SDK contracts
unless unavoidable and isolated behind a version-specific adapter.

### 7.4 Runtime ordering and dependencies

The Runtime host must define deterministic ordering.

At minimum, support:

-   Explicit Plugin/capability dependencies.
-   Before/after ordering constraints where meaningful.
-   Conflict detection.
-   Duplicate registration detection.
-   Cycle detection in dependency/order graph.
-   Stable fallback order (e.g. deterministic by ID only when no
    ordering constraint exists).
-   Diagnostics describing the final composition.

Never rely on filesystem enumeration order, assembly discovery order, or
DI registration accident to determine security-sensitive middleware
order.

### 7.5 Shared request context: Consumer example

Define a strongly typed, request-scoped feature contract for information
produced by one Plugin and consumed by another.

Conceptual flow:

``` text
Incoming Request
      |
      v
Consumer Resolution Capability
      |
      +-- validate claims/header/token
      |
      v
ConsumerContext (request-scoped)
      |
      +--------------------+
      |                    |
      v                    v
Rate Limiting          Audit/Telemetry
Capability             Capability
      |
      v
Ocelot downstream flow
```

Requirements:

-   Consumer resolution and Rate Limiting are separate capabilities.
-   Rate Limiting must not parse identity tokens itself.
-   The shared context must be immutable after successful resolution, or
    have a clearly controlled mutation model.
-   Missing/invalid Consumer must have explicit behavior configured by
    policy; it must not silently become an anonymous shared identity.
-   Request data must never leak across requests.
-   Context keys/types must be versioned and collision-safe.
-   A Runtime Plugin may declare that it provides or consumes a
    capability/context contract.
-   Dependency validation must ensure required providers exist.

------------------------------------------------------------------------

## 8. Manifest, package metadata, and compatibility

The Manifest is the declarative contract between a Plugin package and
the hosts.

It must be versioned and validated. It should include at least:

-   `id`: stable reverse-DNS or similarly collision-resistant
    identifier.
-   `name`
-   `version`: semantic version.
-   `description`
-   `publisher` / owner identity.
-   `license`
-   `documentationUrl`
-   `sourceRepository`
-   `packageId`
-   `packageDigest` / artifact hash where known.
-   `manifestVersion`
-   `minimumBitWriteVersion` / supported BitWrite range.
-   `supportedTargetFrameworks`.
-   `supportedOcelotVersions`.
-   `capabilities[]`.
-   `dependencies[]`.
-   `configurationSchemas[]`.
-   `defaultConfigurations[]` where relevant.
-   `permissions` or declared host privileges where applicable.
-   `signature/provenance` metadata.
-   deprecation/retirement metadata.

Do not place secret values in Manifest or default configuration.

### 8.1 Version dimensions

Do not confuse:

1.  Plugin package version.
2.  Plugin Manifest schema version.
3.  Plugin capability contract version.
4.  BitWrite Plugin SDK version.
5.  BitWrite Control Plane version.
6.  BitWrite Gateway Integration version.
7.  .NET target framework.
8.  Ocelot version.

Compatibility must be checked across the relevant dimensions.

### 8.2 Compatibility policy

Start with the current repository baseline:

-   .NET 10
-   Ocelot 18.0.0

Do not claim compatibility with other Ocelot versions just because the
generated JSON appears similar. Support must be backed by a
version-specific Ocelot adapter and automated tests. This is not a
legacy Plugin compatibility adapter and must not preserve old Plugin
contracts.

Future support may use a matrix:

  Plugin capability   SDK contract   .NET     Ocelot    Result
  ------------------- -------------- -------- --------- -------------------------
  Capability A        version        target   version   supported / unsupported

A Plugin that is incompatible must be rejected during Gateway startup or
Snapshot publication, with a precise diagnostic.

------------------------------------------------------------------------

## 9. Snapshot and Publication must become Plugin-aware

This is one of the highest-priority architectural changes.

### 9.1 One immutable release unit

A Snapshot must represent a consistent release unit containing:

1.  Standard Ocelot configuration.
2.  BitWrite Runtime Extension configuration.
3.  Plugin/capability lock and compatibility metadata.
4.  Artifact integrity information.

Conceptual layout:

``` text
snapshot-{version}/
  ocelot.json
  bitwrite.extensions.json
  manifest.json
```

The exact storage mechanism may remain Redis-backed initially. The
logical artifact must nevertheless be immutable and self-describing.

### 9.2 `ocelot.json`

-   Must remain valid Ocelot JSON for the targeted Ocelot version.
-   Must contain only properties supported by that Ocelot version.
-   Must not contain BitWrite-only extension metadata.
-   Must be canonicalized and hashed.
-   Must be the document consumed by Ocelot.

### 9.3 `bitwrite.extensions.json`

Contains only Runtime extension configuration, for example:

-   Plugin ID.
-   Capability ID.
-   Plugin package version.
-   Capability contract version.
-   Configuration schema version.
-   Effective configuration.
-   Route/service/global association as appropriate.
-   Required dependencies.
-   Configuration references to secrets (never raw secrets).
-   Required/optional flag.
-   Ordering constraints if the runtime needs them.

The file is not executable code. Runtime code comes from NuGet packages
installed in the Gateway.

### 9.4 `manifest.json`

Contains the release lock/provenance:

-   Snapshot ID/version.
-   Ocelot version.
-   BitWrite extension format version.
-   Plugin IDs and versions.
-   Capability IDs and versions.
-   Package digests.
-   Required/optional status.
-   Dependency resolution result.
-   Target compatibility.
-   Hashes for all artifact files.
-   Creation metadata.

### 9.5 Hash and integrity

-   Compute a deterministic hash over each artifact.
-   Compute a deterministic top-level Snapshot hash over the canonical
    artifact manifest and file hashes.
-   Persist exactly the bytes/content that were hashed.
-   Verify all hashes before Gateway activation.
-   Ensure no mutable Redis data is consulted to reinterpret an old
    Snapshot.
-   Secrets must be represented by references to an approved secret
    provider; never put raw secrets in Snapshot JSON, logs, or
    diagnostics.

### 9.6 Plugin-only changes must be Snapshot-eligible

Current `CreateSnapshotCommandHandler` only checks Route, Service, and
Global Configuration Draft flags. It does not account for Plugin
configuration, enable/disable, binding, or version changes as
independent pending state.

Correct this by introducing a coherent pending-change model.

Requirements:

-   Any change that can affect `ocelot.json`, Runtime extension
    configuration, required capabilities, or compatibility must make the
    release state pending.
-   Snapshot creation must capture all related changes consistently.
-   Snapshot creation must not seal only part of the state.
-   A failed Snapshot must leave pending changes pending.
-   A successful Snapshot must mark the exact captured revision as
    sealed.
-   Concurrent edits during Snapshot creation must not be accidentally
    marked captured if they were not part of the captured artifact.
-   Plugin install/configuration/enable/disable/upgrade/uninstall and
    route binding changes must be considered.
-   The design may use a unified revision/change-set mechanism rather
    than adding ad hoc `IsDraft` booleans to every aggregate.

### 9.7 Snapshot validation

Before a Snapshot can be sealed:

-   Every referenced Plugin must be known.
-   Every required Plugin must be enabled/available in the intended
    Control Plane context.
-   Every Configuration capability must validate its configuration.
-   Every Runtime capability requirement must be represented in the
    extension manifest.
-   Every Plugin/capability dependency must resolve.
-   Every configuration scope must be supported.
-   Conflicts and ordering cycles must be rejected.
-   The selected Ocelot version must support all generated standard
    settings.
-   The Snapshot must be deterministic and internally consistent.
-   Required capabilities must never be silently omitted.

### 9.8 Publication preflight

Before publishing a Snapshot to target Gateways:

-   Retrieve the target Gateway Runtime inventory.
-   Verify required Plugin packages are installed.
-   Verify exact compatible versions or a compatible range.
-   Verify package digest where available.
-   Verify required capability versions.
-   Verify Ocelot and .NET compatibility.
-   Verify the extension configuration format version.
-   Verify the Gateway reports healthy and can accept the Snapshot.
-   Reject or explicitly mark unsupported nodes; do not report full
    success when any required target cannot activate the release.

Publication must have clear states for preflight, distributing/applying,
active, failed, and partial outcome as appropriate to the existing
publication model.

### 9.9 Gateway activation and rollback

-   Gateway receives a Snapshot identity/version, fetches immutable
    artifacts, verifies hashes, validates required runtime inventory,
    validates extension configuration, and only then activates it.
-   Configuration activation must be atomic from the Gateway's point of
    view.
-   Do not route requests using a half-applied combination of old Ocelot
    JSON and new Plugin configuration.
-   On failure, retain the last known-good active release.
-   Report the failed stage and diagnostic to the Control Plane.
-   Rollback republishes an older immutable Snapshot and uses its exact
    Plugin configuration/lock. It must not reinterpret old configuration
    using an arbitrary latest Plugin version.

------------------------------------------------------------------------

## 10. Plugin lifecycle and terminology

Separate package deployment lifecycle from Control Plane configuration
lifecycle.

### 10.1 Gateway package lifecycle

``` text
Declared in project
    -> Restored
    -> Built
    -> Deployed
    -> Registered in Gateway Runtime
    -> Reported in Runtime Inventory
    -> Available for Snapshot activation
```

This is controlled by the Gateway owner and their deployment pipeline.

### 10.2 Control Plane Plugin lifecycle

Suggested states:

``` text
Discovered
  -> Registered/Available
  -> Configured
  -> Validated
  -> Included in Snapshot
  -> Published
  -> Active on target Gateway(s)
  -> Disabled/Retired
```

Do not imply that Control Plane `Install` physically installs a NuGet
package into the Gateway.

### 10.3 Rename misleading operations

Review current API/UI labels:

-   "Install" may mean "Register/Enable for Control Plane use" rather
    than deploy a package.
-   "Upgrade" must not just update a string version. It must reconcile
    with the actual discovered/package metadata and Gateway inventory.
-   "Uninstall" must distinguish removing a Control Plane
    registration/configuration from removing a package from the Gateway
    project.
-   "Available on this host" must distinguish Control Plane-discovered
    configuration implementations from Gateway Runtime-installed
    capabilities.

Because the product has no released API contract, redesign the API,
DTOs, persistence model, and Dashboard directly. Do not preserve legacy
Plugin API semantics or add compatibility shims for them.

------------------------------------------------------------------------

## 11. Configuration and Dashboard experience

The Dashboard must make the Plugin model understandable.

### 11.1 Plugin catalog page

Display:

-   Plugin name, ID, publisher, version.
-   Description and documentation link.
-   Plugin categories (Configuration, Runtime, Hybrid).
-   Capability list with host and capability type.
-   Compatibility information.
-   Dependencies.
-   Package/digest/provenance information where available.
-   Control Plane registration state.
-   Runtime adoption status across Gateway nodes.
-   Validation/diagnostic state.
-   Whether the Plugin is required by current Draft or Published
    configuration.

Avoid one ambiguous "Installed" badge for multiple different realities.

### 11.2 Capability details

Show each capability separately:

-   Capability name/key.
-   Host (Control Plane or Gateway Runtime).
-   Supported configuration scopes.
-   Schema version.
-   Configuration editor generated from validated schema when feasible.
-   Validation messages.
-   Required dependencies.
-   Runtime availability per Gateway.

### 11.3 Configuration editor

-   Use Manifest schema as an actual validation contract.
-   Validate JSON syntax and schema.
-   Show field-level errors where possible.
-   Support Plugin-wide and Route/Service/Gateway overrides only where
    declared.
-   Make precedence explicit.
-   Show effective configuration preview.
-   Prevent unknown properties when schema disallows them.
-   Never store secrets as plain configuration.
-   Keep an advanced JSON editor fallback for schemas that cannot be
    rendered as forms.

### 11.4 Route Wizard

-   Show only capabilities applicable to Route scope.
-   Clearly identify Configuration vs Runtime effects.
-   Show whether a Runtime capability is available on all target
    Gateways.
-   Show required/optional state.
-   Explain configuration inheritance and override precedence.
-   Do not allow binding a capability whose package is missing from
    target Gateways without a visible validation error.
-   Do not silently drop a binding during mapping or configuration
    generation.

------------------------------------------------------------------------

## 12. Security, trust, and isolation

Plugins execute trusted code with the privileges of their host process.
In-process Runtime Plugins are not sandboxed.

Therefore:

-   Only load packages from explicitly trusted feeds/sources.
-   Validate package provenance and publisher identity.
-   Verify package digest.
-   Support package signing and signature verification where the package
    ecosystem supports it.
-   Keep a trusted publisher/allowlist policy.
-   Record installation/deployment and activation audit events.
-   Apply least privilege to credentials and secret references.
-   Never expose Control Plane credentials or Redis credentials to
    arbitrary Plugin code unless explicitly required and scoped.
-   Do not provide unrestricted access to internal service providers or
    infrastructure objects.
-   Avoid exposing raw Redis multiplexer, database connections, signing
    keys, or token secrets in Plugin context.
-   Define which environment variables/configuration sections a Plugin
    may read.
-   Treat Plugin exceptions as untrusted operational failures; do not
    leak secrets or stack traces to API consumers.
-   Define timeout/cancellation behavior for Plugin validation and
    request execution.
-   Ensure request-scoped state cannot leak across requests.
-   Add health checks and diagnostics for failed or degraded
    capabilities.
-   Make clear in documentation that in-process Plugins are trusted code
    and must be reviewed before deployment.

`AssemblyLoadContext` is not a security sandbox. The existing Control
Plane loader must not be treated as proof of secure isolation.

------------------------------------------------------------------------

## 13. Failure semantics and observability

Every Plugin operation must produce actionable diagnostics.

At minimum, diagnostics should include:

-   Plugin ID and package version.
-   Capability ID and contract version.
-   Host (`ControlPlane` or `GatewayRuntime`).
-   Stage (discovery, manifest validation, configuration validation,
    build, Snapshot, preflight, startup, activation, request execution).
-   Severity.
-   Stable error code.
-   Human-readable message.
-   Correlation ID / Snapshot version / Gateway ID where relevant.
-   Safe details that do not contain secrets.

Define failure policy by capability:

-   Required capability missing: fail Snapshot validation or Publication
    preflight.
-   Optional capability missing: allow only if the configuration
    explicitly declares it optional and the operator is warned.
-   Invalid configuration: fail validation; never silently ignore.
-   Runtime activation failure: keep last known-good Snapshot active.
-   Runtime request failure: follow explicit capability policy; never
    swallow security failures.
-   Plugin dependency cycle: fail composition with a cycle path.
-   Duplicate Plugin or capability ID: fail discovery/registration with
    a clear diagnostic.
-   Plugin package version mismatch: fail compatibility validation.

------------------------------------------------------------------------

## 14. Implementation workstreams and order

The coding agent must work incrementally. Do not attempt a broad rewrite
in one pass.

### Phase 0 --- Baseline and design lock

1.  Re-read the current source and existing tests.
2.  Confirm current branch/commit and project target frameworks.
3.  Create an architecture decision record for package boundaries and
    dependency direction.
4.  Map all existing Plugin code and Dashboard/API use cases.
5.  Identify the product behavior to preserve, not the legacy Plugin
    implementation that currently provides it.
6.  Produce a dependency graph before adding new projects.

**Exit criteria:** approved architecture diagram, package responsibility
matrix, direct-replacement plan, and test plan.

### Phase 1 --- Public abstractions and manifest

1.  Extract public Plugin contracts from Domain.
2.  Define stable Plugin Manifest and Capability descriptors.
3.  Define host/category/scope concepts without conflating them.
4.  Define Configuration Plugin contracts.
5.  Define Runtime Plugin contracts.
6.  Define Hybrid composition semantics.
7.  Define contract and manifest versioning.
8.  Define diagnostics and validation result contracts.
9.  Update the Rate Limiting sample to use only public abstractions.
10. Add third-party sample projects.

**Exit criteria:** - Sample Plugin projects reference only public SDK
packages. - No public contract leaks Domain/Application/Infrastructure
types. - Contract tests verify manifest and capability validation. -
Rate Limiting product behavior is reimplemented against the public
contracts, with no legacy contract test remaining.

### Phase 2 --- Configuration Plugin pipeline

1.  Replace the single `ConfigureRoute` contribution slot with a
    deliberate extensible contribution model.
2.  Support only scopes and Ocelot settings that are verified for the
    target version.
3.  Add global/route/service/gateway contribution points only where
    product semantics and Ocelot output support them.
4.  Define deterministic conflict/merge rules.
5.  Validate Plugin configuration using its declared schema.
6.  Validate defaults and per-resource overrides.
7.  Make Plugin bindings resolve strictly.
8.  Replace silent skip behavior with diagnostics and required/optional
    semantics.
9.  Ensure generated Ocelot JSON remains canonical and standard.
10. Add tests for conflicts, missing Plugins, disabled Plugins, invalid
    JSON, schema errors, defaults, overrides, and deterministic output.

**Exit criteria:** Configuration Plugin behavior is extensible,
validated, deterministic, and cannot silently omit required behavior.

### Phase 3 --- Gateway Runtime foundation

1.  Create Gateway Runtime Abstractions.
2.  Create Ocelot 18 integration adapter.
3.  Define compile-time Plugin registration.
4.  Define service registration lifecycle.
5.  Define supported middleware and Ocelot pipeline hooks.
6.  Define Authentication/Authorization extension registration.
7.  Define DelegatingHandler registration and route/global selection.
8.  Define request-scoped shared context/features.
9.  Define startup/shutdown lifecycle and cancellation semantics.
10. Define deterministic ordering, dependencies, and conflicts.
11. Add Runtime Plugin catalog.
12. Add Gateway Runtime inventory reporting.
13. Add integration tests against the exact Ocelot 18 package.

**Exit criteria:** - A third-party Runtime Plugin can be referenced by
NuGet and registered in a customer's Gateway. - It runs inside the
Gateway process. - No dynamic DLL loading is needed. - Ocelot 18
extension behavior is tested. - The Gateway reports accurate
Plugin/capability inventory.

### Phase 4 --- Hybrid Plugins and capability composition

1.  Allow one package to expose multiple capabilities.
2.  Allow a capability to target Control Plane, Gateway Runtime, or
    both.
3.  Define provider/consumer dependencies between capabilities.
4.  Implement dependency graph validation and deterministic ordering.
5.  Implement shared request context.
6.  Implement Consumer Plugin as a provider.
7.  Implement Rate Limiting as a consumer of Consumer context where
    applicable.
8.  Ensure either Plugin can be used independently where its contract
    permits.
9.  Add Hybrid Plugin tests.

**Exit criteria:** Consumer and Rate Limiting are independent
Plugins/capabilities and can cooperate through public contracts without
direct implementation coupling.

### Phase 5 --- Snapshot, publication, and runtime activation

1.  Define the immutable Snapshot artifact structure.
2.  Add Runtime extension configuration alongside `ocelot.json`.
3.  Add Plugin/capability lock and package digests.
4.  Make Plugin-only changes Snapshot-eligible.
5.  Make Snapshot capture consistent across all management state.
6.  Add complete Plugin/capability/schema/dependency validation.
7.  Add Gateway inventory preflight.
8.  Reject incompatible or missing required Runtime capabilities.
9.  Implement Gateway artifact verification and atomic activation.
10. Keep last known-good configuration on failure.
11. Add Runtime activation status to Gateway health/reporting.
12. Ensure rollback restores exact historical Plugin configuration/lock.
13. Update Snapshot preview, export, compare, details, and Dashboard UI.

**Exit criteria:** A Snapshot is a complete immutable release unit;
publication cannot falsely succeed if a required Runtime capability is
absent or incompatible.

### Phase 6 --- Plugin lifecycle, API, and Dashboard

1.  Separate Control Plane registration from Gateway package
    installation.
2.  Correct Install/Upgrade/Uninstall semantics and UI labels.
3.  Expose Manifest and capability details.
4.  Add schema-based configuration editing/validation.
5.  Add Gateway adoption/inventory visibility.
6.  Add diagnostics and audit history.
7.  Replace existing Redis Plugin records and Route bindings with the
    new lifecycle/capability model. Development data may be cleared; no
    legacy data conversion is required.
8.  Redesign the API, DTOs, and Dashboard without legacy Plugin
    compatibility.

**Exit criteria:** Operators can understand what is registered, what is
deployed, what is configured, and what is active on each Gateway, with
no legacy Plugin model or API remaining.

### Phase 7 --- Security, documentation, packaging, and release

1.  Package signing/provenance and trusted publisher policy.
2.  Package digest verification.
3.  Security review of Plugin host context.
4.  Compatibility matrix and semantic versioning.
5.  NuGet packaging and release automation.
6.  Public developer documentation.
7.  End-to-end samples and quick starts.
8.  Removal/replacement guide for the current `IOcelotPlugin`
    implementation.
9.  Threat model and operational guide.
10. Release checklist.

**Exit criteria:** External developers can build, test, package, deploy,
and operate Plugins using documented public contracts.

------------------------------------------------------------------------

## 15. Direct replacement requirements for the legacy Plugin implementation

The current Plugin implementation is not a compatibility surface. It is
legacy development code that must be replaced. Do not add adapters,
deprecation shims, or compatibility layers.

### 15.1 Existing `IOcelotPlugin`

-   Treat it as legacy code to remove, not as a contract to support.
-   Implement the new public Configuration Plugin contracts in their own
    packages.
-   Replace every production use of `IOcelotPlugin`,
    `Domain.Plugins.PluginManifest`, `PluginRouteContext`,
    `IPluginRegistry`, `PluginCatalog`, `PluginAssemblyLoader`, and
    `PluginLoadContext`.
-   Delete the legacy types, registrations, and their tests after the
    replacement is complete.
-   Do not create an adapter that lets legacy Plugins continue to run.
-   Do not make Runtime Plugin implementations implement Configuration
    interfaces unless they actually provide those capabilities.

### 15.2 Existing Rate Limiting Plugin

Rewrite the Rate Limiting sample directly against the public contracts.
Do not migrate the old implementation for compatibility.

The design must decide whether Rate Limiting is: - Configuration-only,
relying on Ocelot's built-in rate limiting; or - Hybrid, with a Runtime
capability for custom Consumer-aware partitioning/policies.

Do not claim custom Consumer-aware rate limiting is delivered by the
current sample. The current sample only contributes Ocelot
`RateLimitOptions`.

Fix the current mismatch between the sample Schema and parser. Every
declared configuration field must be implemented or removed from the
Schema.

Remove the legacy sample project and its Domain reference, or replace it
in place with a public-SDK sample. No legacy sample may remain.

### 15.3 Existing Plugin Aggregate and Redis persistence

Replace the current Aggregate and Redis record model. Separate: - Plugin
package/manifest metadata. - Control Plane registration state. -
Configuration state. - Capability declarations. - Runtime
deployment/inventory (owned by Gateway reports). - Snapshot
lock/provenance.

Do not store an assumed Gateway deployment state in the Control Plane
Plugin Aggregate without a source of truth from Gateway inventory.

No backward compatibility with legacy records is required. Existing
development Redis data may be cleared or replaced. Remove
`PluginCapability`, the legacy `PluginScope`/`CapabilityScope`
conflation, and legacy `IOcelotPlugin` metadata from the target model.
Do not preserve legacy Plugin IDs or Route bindings unless they are
recreated under the new model.

### 15.4 Existing API and Dashboard

Redesign the management API and Dashboard directly around the new Plugin
and Capability model. No legacy API/DTO/UI compatibility is required.

-   Do not show "Installed" when only Control Plane metadata is
    registered.
-   Show Control Plane availability and Gateway runtime availability
    separately.
-   Validate before saving and before Snapshot.
-   Surface missing runtime dependencies.
-   Show actual Plugin versions reported by Gateways.
-   Do not let a UI-only state imply a successful package deployment.
-   Replace plugin-ID-based binding assumptions with capability binding.
-   Remove legacy DTO fields, routes, and UI states rather than keeping
    compatibility shims.

------------------------------------------------------------------------

## 16. Required test strategy

The implementation is incomplete until tests cover the following.

### 16.1 Public contract tests

-   Manifest validity.
-   Unique Plugin and capability IDs.
-   Version parsing and compatibility.
-   Host/category declarations.
-   Missing required metadata.
-   Unsupported manifest version.
-   Capability dependencies.
-   Duplicate and cyclic dependencies.
-   Configuration schema validity.
-   Public package dependency boundaries.
-   Architecture tests proving legacy Plugin contracts and registrations
    are absent from production and public packages.

### 16.2 Configuration pipeline tests

-   Configuration-only Plugin.
-   Plugin with multiple capabilities.
-   Global and route override precedence.
-   Supported scopes.
-   Unsupported scope rejection.
-   Required Plugin missing.
-   Disabled Plugin.
-   Invalid configuration JSON.
-   Schema validation errors.
-   Conflict/merge policy.
-   Deterministic output and hash.
-   No silent contribution omission.
-   Ocelot 18 output compatibility.

### 16.3 Runtime tests

-   NuGet/compile-time registration.
-   DI registration and lifetime correctness.
-   Runtime catalog construction.
-   Duplicate Plugin/capability rejection.
-   Middleware ordering.
-   DelegatingHandler ordering and route selection.
-   Authentication registration.
-   Authorization registration.
-   Request-scoped context isolation.
-   Consumer provider and Rate Limiting consumer integration.
-   Cancellation and shutdown.
-   Plugin startup failure.
-   Runtime inventory accuracy.
-   Exact Ocelot 18 integration.

### 16.4 Snapshot and Publication tests

-   Plugin-only change makes Snapshot eligible.
-   Plugin config change creates new immutable artifact.
-   Plugin version change updates lock.
-   Missing Runtime Plugin fails preflight.
-   Incompatible Ocelot version fails preflight.
-   Package digest mismatch fails activation.
-   Invalid extension config fails activation.
-   Snapshot hash covers all artifact parts.
-   Atomic activation prevents mixed versions.
-   Last known-good remains active after failure.
-   Rollback restores exact Plugin lock/configuration.
-   Multiple Gateway nodes with different inventories produce correct
    publication outcome.

### 16.5 End-to-end third-party test

Create a sample Plugin in a separate project that references only public
NuGet packages.

Test the complete journey:

1.  Build the third-party Plugin package.
2.  Add the package to a sample customer Gateway.
3.  Register BitWrite Gateway Integration.
4.  Start Gateway and report Runtime inventory.
5.  Register/configure the Plugin in Control Plane.
6.  Bind the capability to a Route.
7.  Validate and create Snapshot.
8.  Publish to Gateway.
9.  Send a request and prove the Runtime Plugin executes.
10. Change configuration and publish a new Snapshot.
11. Force an incompatible version and prove publication is rejected.
12. Roll back and prove the old behavior is restored.

------------------------------------------------------------------------

## 17. Definition of Done

The Plugin Ecosystem is not complete merely because a new interface
compiles.

It is complete only when all of the following are true:

-   [ ] Public Plugin contracts are independently packaged and
    versioned.
-   [ ] Third-party Plugin projects do not reference BitWrite internal
    Domain/Application/Infrastructure projects.
-   [ ] Configuration, Runtime, and Hybrid Plugins are supported.
-   [ ] One Plugin can expose multiple independently identified
    capabilities.
-   [ ] Configuration schemas are validated, not merely displayed.
-   [ ] Configuration Plugin contributions are deterministic and have
    explicit conflict rules.
-   [ ] Missing required Plugins/capabilities cannot be silently
    ignored.
-   [ ] Runtime Plugins are installed as NuGet dependencies and execute
    in the Gateway process.
-   [ ] Gateway integration preserves customer ownership of the Gateway
    application.
-   [ ] Ocelot 18 extension points are verified by tests.
-   [ ] Runtime Plugin dependencies and ordering are deterministic.
-   [ ] Shared request context is safe and request-scoped.
-   [ ] Gateway Runtime inventory reports Plugin/capability versions and
    digests.
-   [ ] Snapshot includes Ocelot JSON, Runtime extension configuration,
    and Plugin lock/provenance.
-   [ ] Plugin-only changes are Snapshot-eligible.
-   [ ] Publication validates target Gateway inventory and
    compatibility.
-   [ ] Gateway verifies and activates a Snapshot atomically.
-   [ ] Failed activation retains the last known-good release.
-   [ ] Rollback restores the exact historical Plugin configuration and
    lock.
-   [ ] Legacy Plugin contracts, models, registrations, API/DTOs, UI,
    samples, and tests are removed or rewritten.
-   [ ] No adapter or compatibility layer preserves the legacy Plugin
    architecture.
-   [ ] Dashboard distinguishes Control Plane registration from Gateway
    deployment/activation.
-   [ ] Security, trust, diagnostics, audit, and package provenance are
    addressed.
-   [ ] Public documentation and three Plugin samples are available.
-   [ ] Build, unit, integration, architecture, and end-to-end tests
    pass in CI.

------------------------------------------------------------------------

## 18. Rules for the AI coding agent

This section is mandatory. Treat it as operating instructions for all
implementation work.

### 18.1 Work from repository reality

1.  Inspect the current code before editing.
2.  Verify names, project references, package versions, tests, and
    actual behavior.
3.  Do not assume this document's proposed file names or APIs already
    exist.
4.  If the repository differs from this baseline, report the difference
    and update the plan based on the current source.
5.  Distinguish confirmed code facts from architectural proposals.
6.  Do not invent methods, Ocelot APIs, extension points, Redis keys, or
    DTO fields.

### 18.2 Work incrementally

1.  Implement one phase or a clearly bounded subtask at a time.
2.  Before each phase, list affected projects/files and dependencies.
3.  State the intended behavior and acceptance tests.
4.  Make the smallest coherent change.
5.  Build and run targeted tests after each meaningful change.
6.  Run broader tests before closing a phase.
7.  Update docs and replacement notes with code changes.
8.  Report exact commands and actual outcomes.
9.  Do not mark a task complete when tests were not run.
10. Do not move to a later phase while a foundational contract is
    unresolved.

### 18.3 Architecture constraints

-   Preserve the existing DDD/Clean Architecture direction.
-   Keep public SDK contracts outside internal
    Domain/Application/Infrastructure projects.
-   Do not introduce MediatR.
-   Do not introduce abstractions named `Mediator`, `Message`,
    `IRequest`, or `IRequestHandler`.
-   Keep Gateway Runtime concerns out of Control Plane Domain.
-   Keep Control Plane persistence concerns out of public Plugin
    contracts.
-   Do not let Runtime Plugins directly depend on other Plugin
    implementations.
-   Use capability contracts and explicit dependency declarations.
-   Do not make `ocelot.json` contain BitWrite-specific metadata.
-   Do not dynamically load arbitrary Gateway Plugin DLLs.
-   Do not silently skip required capabilities.
-   Do not claim a Plugin is deployed/active based only on a Control
    Plane Redis record.
-   Do not store secrets in Plugin JSON, Snapshot artifacts, or logs.
-   Replace legacy Plugin architecture directly. No backward
    compatibility, adapter, compatibility layer, or legacy data
    conversion is required.
-   Remove legacy Plugin code, API/DTOs, persistence models, UI, samples,
    and tests rather than preserving them alongside the new
    architecture.

### 18.4 Ocelot and framework constraints

-   Current baseline is .NET 10 and Ocelot 18.0.0 as declared in the
    inspected projects.
-   Verify exact Ocelot 18 APIs before implementing integration.
-   Do not copy code from newer Ocelot documentation without
    compatibility verification.
-   Keep Ocelot-specific code behind a version-specific adapter.
-   Add tests against the exact package version.
-   Do not promise support for other Ocelot versions without a tested
    adapter and compatibility entry.

### 18.5 Engineering quality

-   Use asynchronous APIs where appropriate.
-   Pass CancellationToken through async operations.
-   Do not use `.Result` or `.Wait()` in async code.
-   Validate at boundaries and in domain/application workflows as
    appropriate.
-   Use stable error codes and structured diagnostics.
-   Ensure deterministic output.
-   Add unit tests for domain rules and integration tests for host
    behavior.
-   Keep public APIs minimal, documented, and semantically versioned.
-   Do not create unnecessary generic frameworks before a real
    capability needs them.
-   Prefer explicit contracts over reflection-driven magic.
-   Treat plugin code as trusted in-process code, not sandboxed code.

### 18.6 Required response format for each implementation task

Before coding, the agent should state:

1.  **Current code evidence:** relevant files/types and actual behavior.
2.  **Gap:** why current implementation does not meet the target.
3.  **Proposed change:** contracts and responsibilities.
4.  **Affected projects/files:** exact list.
5.  **Replacement/compatibility impact:** which legacy Plugin
    code/API/data is removed, and which public SDK or Ocelot
    compatibility surfaces remain relevant.
6.  **Tests:** expected new and existing tests.
7.  **Acceptance criteria:** observable proof of completion.

After coding, the agent should report:

1.  Files changed.
2.  Behavior implemented.
3.  Tests/build commands executed.
4.  Actual test/build results.
5.  Known limitations.
6.  Remaining work in the current phase.

If an architectural decision is required that is not settled by this
document, stop and ask the product owner. Do not silently choose a
materially different architecture.

------------------------------------------------------------------------

## 19. Explicit non-goals for the first implementation

To keep the first release focused, do not implement these unless
separately approved:

-   A mandatory BitWrite-owned Gateway distribution.
-   A mandatory Agent or Sidecar process.
-   Dynamic download and hot-load of Runtime Plugin DLLs.
-   A general-purpose arbitrary code sandbox.
-   Support for every Ocelot major version at launch.
-   A marketplace/payment system for third-party Plugins.
-   Arbitrary custom UI code execution from Plugins.
-   Unrestricted access to internal Control Plane services.
-   Automatic installation of Runtime NuGet packages into customer
    Gateways by the Control Plane.
-   A Plugin-to-Plugin direct implementation reference mechanism.

The first release should establish a secure, reliable, extensible
foundation and prove it through a small number of complete sample
Plugins.

------------------------------------------------------------------------

## 20. Final product outcome

When this work is complete, BitWrite Ocelot Console will provide:

-   A Control Plane that understands Plugin identity, configuration,
    capabilities, dependencies, and compatibility.
-   A Public Plugin SDK that external .NET developers can use without
    depending on internal BitWrite projects.
-   A Configuration Plugin pipeline for generating validated, standard
    Ocelot configuration.
-   An in-process Gateway Runtime extension system based on compile-time
    NuGet packages.
-   A Hybrid Plugin model in which one Plugin can expose multiple
    capabilities to different hosts.
-   A safe cooperation model where capabilities such as Consumer
    Resolution and Rate Limiting can exchange typed context without
    direct coupling.
-   An immutable Snapshot and Publication lifecycle that captures both
    Ocelot configuration and Runtime requirements.
-   Gateway inventory and preflight checks that prevent publishing
    configurations the target nodes cannot execute.
-   A clear developer and operator experience for building, configuring,
    deploying, validating, publishing, monitoring, and rolling back
    Plugins.

**The final objective is that a developer outside the BitWrite team can
create a Plugin using public documentation and NuGet packages, integrate
its Runtime capability into their own Ocelot Gateway, configure it
through BitWrite Control Plane, and safely publish/rollback its
configuration without modifying BitWrite's internal source code.**

That is the standard against which the implementation must be judged.
