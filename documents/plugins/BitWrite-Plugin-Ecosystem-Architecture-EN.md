# BitWrite Ocelot Console --- Plugin Ecosystem Architecture

**Document status:** Foundational architecture --- core decisions
approved; detailed technical design remains in progress\
**Product:** BitWrite Ocelot Console\
**Scope:** Plugin management, installation, configuration, publication,
loading, and execution in Ocelot Gateway\
**Date:** December 10, 2026

------------------------------------------------------------------------

## 1. Purpose and Scope

BitWrite Ocelot Console is a Control Plane for managing Ocelot Gateway
configuration and runtime capabilities. Its Plugin Ecosystem enables the
Gateway to be extended through independently developed packages without
requiring the Gateway Host to be rebuilt and re-released whenever a
Plugin is installed or updated.

This document defines the agreed conceptual model and foundational
architectural principles. It is intended to provide a shared baseline
for the design of APIs, data models, the Dashboard, Snapshots, the
Plugin Repository, and the Gateway Runtime.

Where a decision has not yet been finalized, this document explicitly
marks it as an open technical design item. Such items must not be
silently treated as approved implementation decisions.

### 1.1 Out of Scope

This architecture is not intended to:

-   Turn BitWrite into a generic management platform for multiple
    unrelated Gateway products.
-   Put BitWrite-specific metadata into the standard `ocelot.json` file.
-   Execute Plugins in a separate Sidecar or Agent process.
-   Provide a security sandbox for untrusted Plugin code.
-   Require in-process hot reload of Plugin code.
-   Make Capability the primary unit of Plugin installation, activation,
    or configuration in the product model or Dashboard.

------------------------------------------------------------------------

## 2. Foundational Architecture Principles

### 2.1 Plugin Is the Primary Architectural Unit

Plugin is the primary concept in the ecosystem and the independently
manageable unit exposed to users and developers. A developer creates and
publishes a Plugin as an independent package. A package may contain:

-   Runtime implementation
-   Plugin Manifest
-   Configuration Schema
-   Required dependencies
-   Additional resources and metadata needed for installation and
    execution

The product-level architecture must be centered on Plugin, not
Capability.

A Plugin implementation may contain multiple internal execution
components, such as Middleware, Handlers, and supporting services. These
components are implementation details owned by the Plugin; they are not
independently installable, activatable, configurable, or publishable
architectural units.

**Approved decision:** The architecture does not require an independent
Capability concept. Do not reintroduce Capability under another name
without a new, concrete architectural requirement and explicit review.

### 2.2 Plugin Independence from the Gateway Host

A Plugin must be an independent, installable package. Developers must be
able to implement Plugin-specific services, Middleware, and Handlers.

Installing or updating a Plugin must not require rebuilding the BitWrite
Gateway Host. The Gateway Runtime must provide a stable Plugin
SDK/contract and be able to load compatible packages during startup or
when applying a Snapshot.

### 2.3 In-Process Execution and Trust Model

Plugins execute inside the Gateway process and may access resources and
services explicitly made available by the Host. This model assumes
trusted Plugin code.

Assembly loading or `AssemblyLoadContext` does not, by itself, provide a
security sandbox. Therefore:

-   Plugins must be obtained from trusted sources.
-   Package identity and compatibility must be verified.
-   The SDK must define the boundaries of what a Plugin can access
    through the Host.
-   The platform must not represent execution of arbitrary or untrusted
    code as secure isolation.

### 2.4 Separation of Ocelot Configuration and Plugin-Specific Configuration

The generated `ocelot.json` must remain a valid configuration understood
by Ocelot.

Plugin-specific settings and Runtime metadata must not be inserted as
unknown BitWrite-specific fields into `ocelot.json`. They must be
represented separately in the data model and Snapshot content.

### 2.5 Consistent Runtime State Across Nodes of an Environment

All Gateway Nodes belonging to the same Environment must converge to the
Publication selected by the Environment CurrentVersion (the current
desired Release), with identical exact Package versions and Package
content, and the same effective Plugin configuration.

A Release is published once for the Environment; activation scope is not
restricted by a manually selected Node list. Gateway Nodes may be provisioned, restarted, or decommissioned independently.
A temporarily offline Node remains registered and must converge to the
Environment CurrentVersion after reconnect/reconciliation. Kubernetes-specific
Pod identity provisioning, replacement, and autoscaling are deferred.
CurrentVersion is not necessarily the chronologically latest Publication:
after Rollback it may reference an older historical Publication.

Plugin activation or version selection must not be independently
overridden per Node. Any Environment-specific differences must be
designed explicitly and must not become independent per-Node Plugin
overrides.

------------------------------------------------------------------------

## 3. Conceptual Model

The main concepts in the ecosystem are:

  -----------------------------------------------------------------------
  Concept                             Responsibility
  ----------------------------------- -----------------------------------
  Plugin Package                      An independently installable
                                      package containing executable code
                                      and required resources

  Plugin Manifest                     Identifies the Plugin, its version,
                                      compatibility, and dependency
                                      information

  Configuration Schema                Defines the structure and
                                      validation rules for Plugin
                                      settings

  Plugin Configuration                Configured values for a Plugin
                                      within its permitted scope

  Plugin Repository                   Stores and distributes published
                                      Plugin Package versions

  Installed Plugin                    A package made available for use in
                                      the managed environment

  Active Plugin                       An installed Plugin enabled by the
                                      effective configuration

  Snapshot                            An immutable description of the
                                      desired Gateway state for
                                      publication and execution

  Environment                         An isolated deployment scope with
                                      one authoritative CurrentVersion
                                      pointer to the selected Publication

  Publication                         Registration of one immutable
                                      Release for exactly one Snapshot in
                                      one Environment; at most one
                                      Publication per Snapshot per
                                      Environment

  Release                             One Snapshot's Ocelot
                                      configuration plus its exact
                                      Plugin Execution Plan

  Latest Publication                  The most recently created
                                      Publication in an Environment's
                                      history; not necessarily the
                                      Publication selected by
                                      CurrentVersion

  CurrentVersion                      Authoritative pointer to the
                                      Publication selected as the current
                                      desired Gateway state; may reference
                                      a historical Publication after
                                      Rollback

  Activation                          Per-Node retrieval, verification,
                                      and atomic application of a Release

  Gateway Runtime                     The environment responsible for
                                      loading, initializing, and
                                      executing Plugins in Gateway Nodes
  -----------------------------------------------------------------------

### 3.1 Installed vs. Active

Installation and activation are separate states:

-   **Installed:** The Plugin package is available and can be selected
    in configuration.
-   **Active:** The Plugin is enabled by the effective configuration and
    is expected to execute in the Runtime.

Installing a Plugin must not, by itself, execute it or change Gateway
behavior.

An installed but inactive Plugin:

-   Is available for selection in the Dashboard.
-   Can be activated through configuration later.
-   Must not be included in a Snapshot.
-   Must not be loaded or executed by the Gateway Runtime merely because
    it is installed.

**Definitive rule: Snapshots contain active Plugins only.**

------------------------------------------------------------------------

## 3.1 Control Plane Registration and Gateway Runtime State

Plugin metadata, Control Plane registration, configuration, and Gateway
Runtime observations are separate dimensions. They must not be collapsed
into one `Installed`, `Enabled`, or `Available` flag.

### Plugin metadata and catalog discovery

The Plugin Manifest describes the Plugin's stable identity, group, package
version, compatibility requirements, configuration schema, and descriptive
metadata. Discovering or reading a Manifest makes metadata available to the
Control Plane; it does not register the Plugin for management and does not
prove that any Gateway has its package.

### Control Plane registration

Registration is the Control Plane's explicit management record for a
stable Plugin identity and its validated metadata. Registration means that
the Plugin is known to the Control Plane and can participate in the
applicable management and configuration workflows.

Registration does **not** mean that a package has been downloaded, copied,
installed, loaded, initialized, or activated on any Gateway Node. The
Control Plane must not fabricate these facts from registration, Manifest
discovery, configuration, or Snapshot inclusion.

Plugin Activation remains the separately defined PE-04 configuration
decision. Do not introduce a competing Plugin-wide `Enabled` lifecycle
flag that duplicates or overrides the approved Activation hierarchy.

### Gateway-reported package and Runtime inventory

Package deployment and Runtime state are observations reported by each
Gateway Node. They are not Control Plane registration states and are not
inferred from desired configuration.

The inventory model must keep these facts distinguishable:

- **Package present:** the exact Plugin package/version is available to
  the Node.
- **Runtime registered:** the Gateway Runtime has recognized the package
  and its Plugin identity.
- **Initialized:** the Plugin completed its Runtime initialization.
- **Compatible:** the package satisfies the Node's Runtime/SDK and host
  compatibility requirements.
- **Healthy:** the Node currently reports the Plugin as operational.
- **Active:** the Plugin is part of the exact Release currently applied
  by that Node and its Runtime activation succeeded.

These are independent observations, not a mandatory linear state machine.
For example, a package may be present but incompatible, initialized but
unhealthy, or compatible but not active in the current Release. Active is
Release-specific and must be correlated with the exact Publication and
Snapshot identity; it must not be inferred from package presence.

### Per-Node evidence, freshness, and unknown state

Every inventory observation belongs to a specific Gateway Node and must
be associated with the Node's current reporting session/heartbeat so stale
or superseded reports cannot overwrite newer state. The model must retain
observation time/freshness and structured, secret-free diagnostics where
available.

No report, an expired heartbeat, or a stale report means **Unknown /
Stale**, not **Not installed**, **Unhealthy**, or **Inactive**. A negative
fact may be shown only when it is explicitly reported or reliably
established by the Gateway contract. The Control Plane must expose missing
or stale evidence rather than silently converting it into a positive or
negative deployment claim.

### Desired state versus observed state

The Control Plane owns Plugin registration and desired configuration.
The Environment Publication and immutable Snapshot define the desired
Release. Each Gateway Node owns the evidence for its observed package and
Runtime state and independently converges to the Environment's
`CurrentVersion`.

Gateway inventory is advisory operational observability. It must not
restrict Environment-wide Publication, act as a mandatory live preflight,
or change a successful Publication into Failed. Snapshot validation is
performed by the Control Plane before Publication; package and Runtime
compatibility are verified by each Gateway during activation.

The Control Plane must not expose package installation/deployment commands
unless a separately approved package-distribution mechanism actually
performs those operations. Registration and configuration APIs must be
named and documented according to what they do.

------------------------------------------------------------------------

## 4. Plugin Groups

Every Plugin belongs to exactly one of the following two groups. Group
membership is defined at the Plugin level and does not depend on any
internal component or capability the Plugin may contain.

### 4.1 Gateway Plugins

These Plugins are managed through the Environment-wide Gateway settings
and provide infrastructure-wide behavior shared by all Gateway Nodes in
the Environment.

Examples:

-   OpenTelemetry
-   ELK Logging
-   Keycloak Provider

Gateway Plugins are displayed and configured only in the Environment-wide
Gateway settings. The effective settings are shared by all Gateway Nodes
in that Environment. They are not displayed in Service or Route settings
and do not participate in Service/Route inheritance.

### 4.2 Service/Route Plugins

These Plugins provide behavior associated with Services and Routes.

Examples:

-   Rate Limiting
-   A custom Service/Route authentication provider that is not available
    through the Gateway's native ASP.NET Core/Ocelot authentication schemes

Standard JWT Bearer authentication is a native Gateway Host capability. The
Gateway registers the real `Bearer` scheme at startup, and a Route references
it through Ocelot's `AuthenticationProviderKey`. Standard JWT authentication
is not a Plugin and must not require Plugin registration or activation. A
Plugin is justified only when a deployment needs an additional/custom
authentication provider or behavior that is not supplied by the native
Gateway/Ocelot integration.

A Service/Route Plugin can be configured at the Service or Route level.
A Service groups Routes so that a shared Plugin configuration can be
applied to its member Routes.

### 4.3 Grouping Rules

-   Every Plugin belongs to exactly one group.
-   Group membership is defined at the Plugin level.
-   All internal components of a Plugin follow the group assigned to
    that Plugin.
-   A Plugin cannot simultaneously be a Gateway Plugin and a
    Service/Route Plugin.
-   Gateway Plugins do not participate in Service/Route inheritance.
-   Service/Route Plugins are available in both Service and Route
    settings.

------------------------------------------------------------------------

## 5. Plugin Activation and Configuration Scopes

This section defines the approved activation hierarchy for both Plugin
groups and the applicable Plugin configuration behavior. Activation
resolution and Configuration resolution are independent operations.

### 5.1 Activation Scope Hierarchy

The activation scopes are `Gateway`, `Service`, and `Route`. The applicable
hierarchy depends on the Plugin group:

- **Gateway Plugins:** `Gateway` only.
- **ServiceRoute Plugins:** `Gateway → Service → Route`.

`Gateway` is the root activation scope and represents the Environment-wide
desired Gateway state; it is not an individual Gateway Node identity. Every
independently provisioned Node has its own Gateway aggregate/GatewayId, but
all Nodes in the Environment consume the same desired Activation state.

The activation state at a scope is one of:

- `Inherit`: this scope makes no explicit activation decision and uses
the nearest applicable parent decision.
- `Enabled`: the Plugin is enabled at this scope.
- `Disabled`: the Plugin is disabled at this scope.

The nearest explicit state in the applicable hierarchy wins. At the root
`Gateway` scope there is no parent, so `Inherit` is invalid. If no
Gateway activation binding exists, the effective state is Disabled;
installation alone never activates a Plugin. A narrower Service or Route
scope can explicitly enable a Plugin disabled at an ancestor scope.

A Gateway Plugin may have activation bindings only at Gateway. A
ServiceRoute Plugin may have activation bindings at Gateway, Service, and
Route. Bindings at unsupported scopes are invalid.

**Terminology boundary:** `Gateway` is the BitWrite Plugin activation root.
It is not an individual Gateway Node identity and is not Ocelot's
`GlobalConfiguration` contribution target. Ocelot Global Configuration
remains a separate configuration concept, not an Activation scope.

### 5.2 Service and Route Relationship

A Service groups multiple Routes. An administrator can configure a
ServiceRoute Plugin once at the Service level so that its settings apply
to the Service's member Routes.

If the same Plugin has its own configuration at a Route level, the Route
configuration takes precedence.

### 5.3 Full Configuration Replacement

A Route-level override replaces the entire Service-level configuration
for that Plugin. It is not a field-by-field merge.

Example:

- A Service has a Rate Limiting Plugin configuration.
- Route 1 defines its own Rate Limiting configuration.
- Route 1 uses only its own configuration.
- Route 2, which has no Route-level configuration, inherits the Service
  configuration.

The configuration of one Plugin must not affect the configuration of
other Plugins.

### 5.4 Activation Is Independent of Configuration

Activation state and Configuration source are resolved independently.
A Route may explicitly enable a Plugin even when the Service has
explicitly disabled it. If the Route has no local Configuration, the
nearest applicable Service Configuration remains the selected source.

Saving a local Configuration while Activation is `Inherit` does not, by
itself, change the inherited activation state. Configuration is
validated when saved, even if the Plugin is currently inactive.

The activation hierarchy does not automatically create additional
Configuration scopes. Under the currently approved group rules:

- Gateway Plugin Configuration is maintained in the Environment-wide Gateway settings source and is shared by all Nodes.
- ServiceRoute Plugin Configuration is maintained at Service or Route
  scope; Route Configuration fully replaces Service Configuration.
- If neither applicable scope supplies Configuration, the Plugin's
  registered default configuration is used when present; otherwise the
  Configuration Schema default and `None`/`Optional`/`Required` rules
  apply.

**Plugin Default Configuration is a separate Control Plane concept, not an
additional execution scope.** Each registered Plugin may have one editable
default configuration document, independent of Activation and independent
of Gateway, Service, and Route bindings. It is owned by the Plugin
registration and is not included in Gateway settings.

The default document is stored separately from Service/Route binding
configuration. When a user adds a ServiceRoute Plugin to a Service or Route,
the Dashboard may use the Plugin default document to initialize the
binding editor. A user-saved binding configuration is independent and
takes precedence as a complete document; it is not merged with the Plugin
default. Route configuration continues to fully replace Service
configuration.

Plugin Default Configuration is validated against the registered
Package's configuration schema when saved. It is scoped to the current
registration incarnation and is deleted when that registration is
unregistered. A later registration starts without the previous default
configuration. This lifecycle does not change Plugin Activation or
Snapshot scope rules.

Any future expansion of ServiceRoute execution Configuration to Global or
Gateway settings requires a separate explicit decision; it must not be
inferred from the activation hierarchy.

### 5.5 Gateway Plugins

Gateway Plugins are configured only in the Environment-wide Gateway
settings source. Their Activation is defined only at the Gateway root and
is identical for all Nodes in the Environment; they never participate in
Service or Route inheritance.

------------------------------------------------------------------------

## 6. Plugin Package and Manifest

### 6.1 Conceptual Package Contents

A Plugin Package is an independent unit of publication and installation.
Its conceptual contents include:

-   Runtime assemblies and required executable files
-   Manifest
-   Configuration Schema
-   Plugin dependencies
-   Additional resources required at runtime

The final physical package format, file layout, naming conventions, and
exact Manifest contract remain open technical design items.

### 6.2 Manifest Information

The Manifest must provide enough information to identify at least:

-   Stable Plugin ID
-   Display name and description
-   Optional Control Plane icon identifier, expressed as a supported Lucide icon name
-   Plugin version
-   Plugin group: `Gateway` or `ServiceRoute`
-   Compatible Runtime/SDK versions
-   Runtime entry-point or loading information
-   Plugin dependencies, if any

Icon metadata is optional and presentation-only. It uses a lowercase kebab-case Lucide icon name; the Control Plane renders a default icon when omitted or unsupported. Arbitrary SVG, HTML, data URLs, and external image URLs are not accepted as Manifest icons.

Exact versioning rules, dependency semantics, compatibility policies,
and Manifest format must be finalized during Plugin SDK contract design.

### 6.3 Configuration Schema

Each Plugin must provide its own Configuration Schema so that the
Dashboard and Control Plane can:

-   Discover the structure of Plugin settings.
-   Validate user input.
-   Reject invalid configuration before Snapshot publication.
-   Manage Plugin settings independently of the Plugin's internal
    implementation.

The Schema format and the extent of its supported features remain open
technical design items.

------------------------------------------------------------------------

## 7. Plugin Repository and Package Lifecycle

### 7.1 Repository Responsibility

The Plugin Repository stores published versions of Plugin Packages and
is independent of Snapshots.

The Repository stores and distributes executable packages. Gateway Nodes
may retrieve required packages from the Repository or a package
distribution source and cache them locally.

### 7.2 Plugin Installation

Installation makes a Plugin version available for use in configuration.

Installation alone:

-   Does not activate the Plugin.
-   Does not include the Plugin in a Snapshot.
-   Does not execute the Plugin in the Gateway Runtime.
-   Does not change Gateway behavior.

### 7.3 Activation and Publication

After installation, a Plugin can be enabled in its permitted
configuration scope. Once validated and included in a published
Snapshot, its exact package becomes part of the desired Gateway Runtime
state.

**Publication is Environment-wide.** A Publication registers one
immutable Release for an Environment. A newly created Publication becomes
the Latest Publication and is normally selected as CurrentVersion.
Rollback may later select an older historical Publication as
CurrentVersion without creating a new Publication. A Snapshot can be
published at most once per Environment; a new Publication for the same
Snapshot requires a new Snapshot identity. Publication itself does not
activate any Gateway Node and does not wait for Nodes to be online. Every
Gateway Node in the Environment converges to the Publication referenced by
CurrentVersion independently through startup recovery, notification, and
periodic Reconciliation. See §9.11.

### 7.4 Package Removal / Uninstallation

A Package must not be removed if doing so would break existing
configuration or a Snapshot that must remain usable.

Package removal is not allowed while:

-   An existing Draft still references the Plugin or its package
    version.
-   The current effective configuration uses the Plugin and a
    replacement Snapshot has not yet been published.
-   Any retained Snapshot that remains available for rollback references
    that Package.

Conceptual removal process:

1.  Remove or deactivate the Plugin from current configuration.
2.  Publish a new Snapshot that no longer activates the Plugin.
3.  Check for remaining references in Drafts and retained Snapshots.
4.  Allow Package removal only after all valid references have been
    removed or have expired under the retention policy.

**Definitive rule:** A historical Snapshot retained for rollback
prevents deletion of the Package version it requires.

Snapshot retention and Package retention policies must be designed
together.

------------------------------------------------------------------------

## 8. Snapshot and Its Contents

### 8.1 Snapshot Responsibility

A Snapshot is an immutable description of the desired Gateway state for
publication. It specifies the standard Ocelot configuration and the
active Plugins that the Gateway is expected to execute after applying
it.

A Snapshot is not an inventory of every installed Plugin Package.

### 8.2 Plugin Information in a Snapshot

For every active Plugin, a Snapshot must record enough information to
reproduce the exact expected runtime state, including:

-   Plugin ID
-   Exact Plugin version
-   Package content hash
-   Effective Plugin configuration
-   Information required to validate compatibility and load the Plugin

The final serialization format and data model will be defined as part of
Snapshot Schema design.

### 8.3 Inactive Plugins Must Not Appear

An installed but inactive Plugin must not be recorded in a Snapshot,
either as an executable Plugin or merely as an installed package.

A Snapshot therefore contains only the Plugins that are expected to
execute in the Runtime.

### 8.4 Package Binaries Are Not Stored in Snapshots

Plugin DLLs or other Package binaries must not be embedded in a
Snapshot.

A Snapshot stores references to the exact package version and content.
The executable Package itself is stored in the Plugin Repository.

This separation ensures that:

-   Snapshots remain smaller and independent of executable binaries.
-   The Repository owns package storage and distribution.
-   A Snapshot identifies the exact Package content it requires.
-   Rollback can retrieve the same required Package again.

### 8.5 Package Hash and Exact Identity

A version number alone is not sufficient to identify the exact bytes of
a Package. A Snapshot must also record a content hash, for example
SHA-256.

A Gateway Node must verify the retrieved Package against the hash
recorded in the Snapshot before executing it.

### 8.6 Rollback

Rollback restores the Environment to the state described by a previous
Snapshot. It must target an existing, valid Publication for that Snapshot
and the same Environment. A Snapshot that has never been published to that
Environment is not an eligible rollback target, and rollback never creates
a Publication. Rollback changes the Environment `CurrentVersion` to
reference the selected historical Publication. It does not create a
duplicate Publication for a Snapshot that already has one in that
Environment, and it does not select individual Gateway Nodes. Each Node
activates the historical Release through the same convergence path as any
other Release. If rollback operation history is needed, it is recorded
independently from the immutable Publication record.

For rollback to succeed, all Packages required by that Snapshot must
remain retrievable from the Repository or another distribution source.
Snapshot retention and Package retention are therefore coupled.

------------------------------------------------------------------------

## 9. Gateway Runtime and Plugin Loading

### 9.1 Runtime Host Responsibilities

The Gateway Runtime must provide a Plugin Runtime Host responsible for:

-   Receiving the desired state from a Snapshot.
-   Retrieving required Plugin Packages.
-   Verifying Package identity and content hash.
-   Checking Plugin compatibility with the Runtime/SDK.
-   Loading assemblies and dependencies.
-   Registering Plugin services in the DI Container.
-   Composing Plugin Middleware or Handlers into the pipeline.
-   Providing effective Plugin configuration.
-   Managing startup failures and Plugin runtime status.

### 9.2 Plugin SDK Contract

The Plugin SDK must provide stable, controlled APIs through which
Plugins interact with the Gateway Host.

A Plugin must be able to register its required services and expose its
executable components through official Host contracts.

For example, a Plugin such as `log-elk` might:

-   Register an Elasticsearch Client.
-   Provide a dedicated logging service.
-   Contribute Middleware or a Handler that records request events.
-   Receive its own configuration.

This is a conceptual example only; it does not prescribe final interface
or builder signatures.

### 9.3 Loading and Pipeline Composition Time

Service registration and pipeline composition must occur during startup
or when applying a new Runtime state, not in the middle of processing an
active request.

Adding or changing a Plugin may require Runtime restart or
recomposition. Hot reload is not a requirement of this initial
architecture.

### 9.4 Host Boundaries

A Plugin must not be able to arbitrarily replace critical Host services
or take uncontrolled ownership of the Gateway lifecycle.

The SDK must define clear boundaries between extensible behavior and
Host-owned responsibilities.

### 9.5 Ocelot Multiplexing and Request Processing

Ocelot 20 includes parallel processing paths and Multiplexing behavior.
Any design for shared request context or request-scoped data must
account for `HttpContext` cloning, shared `RequestServices`, and
concurrent execution of branches.

A Request Context contract must not be added to the SDK without
demonstrating that it is safe under concurrent execution and parallel
branches.

The Request Context contract remains a separate technical design item.
Plugin execution composition and ordering follow the approved rules below.

### 9.6 Plugin Execution Components and Conditional Execution

A Plugin may expose multiple independent Middleware components, as well
as Handlers and supporting services. All such components remain internal
parts of their owning Plugin. The Plugin developer does not create
separate installable or activatable units for them.

The Plugin developer defines the order of the Middleware components
within that Plugin. The Runtime Host treats the Plugin's internal
composition as an opaque, Plugin-owned execution sequence; it does not
need to understand the Plugin's internal business logic.

Execution is group-aware:

- **Gateway Plugins** execute in the Gateway-wide scope according to the
  effective Gateway configuration.
- **ServiceRoute Plugins** are selected by the Runtime for the current
  request according to the effective Service/Route activation and
  configuration. A Plugin component must not execute for a request whose
  effective scope does not activate that Plugin.

The Runtime, not the Plugin implementation, is responsible for applying
activation scope and selecting the ServiceRoute Plugin components that
participate in processing a request. Plugin code must not need to inspect
Service/Route activation state or independently resolve the current
Route in order to decide whether it should run.

### 9.7 Cross-Plugin Ordering and Runtime Requirements

The order of different Plugins is managed in the BitWrite Control Plane
Dashboard by an administrator. Plugin developers do not need to know
which other Plugins are published or installed, and must not hard-code
other Plugin IDs or cross-Plugin ordering declarations in their code.

The developer may declare generic runtime requirements and contributions
in the Plugin Manifest:

- **Provides:** a named, documented runtime fact, context, or condition
  that the Plugin makes available.
- **Requires:** a named, documented runtime fact, context, or condition
  that must be available for the Plugin to execute correctly.

These declarations are metadata within the Plugin Manifest, not
independent Capability entities or independently managed components.
They describe requirements and contributions without identifying a
specific provider Plugin.

The Control Plane validates the administrator's selected Plugin order
against the declared requirements and contributions. Validation may
check that each requirement has an eligible provider among the active
Plugins and that the provider is ordered early enough for the consumer's
requirement. The Control Plane may also reject missing providers,
incompatible declarations, contradictory constraints, or cyclic
execution constraints.

The Manifest declarations are a contract, not proof of implementation
behavior. The Control Plane validates only the declared metadata and the
selected execution plan; it does not execute or inspect Plugin code and
cannot guarantee that a Plugin actually fulfills its declarations.

The Runtime executes the validated effective order published by the
Control Plane. It does not independently invent a different order at
request time. Gateway Plugin ordering and ServiceRoute Plugin ordering
are independent; no cross-group total order is implied. Their actual
pipeline placement remains constrained by the supported Ocelot Runtime
stages.

For Gateway Plugins, the administrator maintains one ordered list in
the Environment-wide Gateway settings source; all Nodes use the same order. For ServiceRoute Plugins, the Control Plane maintains
one shared administrator-defined ordered list, applied to every Route.
For a Route plan, the Control Plane filters that shared list to the
Plugins active for that Route while preserving the configured relative
order. The resulting Route plan is fully materialized; Runtime performs
no per-request sorting, inheritance, or configuration merging.

Order validation is strict and takes place before a valid plan can be
produced:

- Every active Plugin must appear exactly once in its applicable order.
  An active Plugin missing from that order is a validation error; Runtime
  must not silently append it or derive an order for it.
- Duplicate Plugin IDs in an order are validation errors, including
  duplicates of entries that are currently inactive.
- An order entry containing an unknown or unregistered Plugin ID is a
  validation error.
- A known but inactive Plugin may remain in the administrator-maintained
  order. It is filtered out of the effective plan and does not execute.
- The ServiceRoute order is filtered separately for every Route. Each
  Route plan preserves the relative order of its active Plugins.

Order must never be derived from Plugin ID, package installation order,
or catalog enumeration. A validation failure prevents production or
publication of a valid Execution Plan; no partially valid plan is
returned as successful.

`Provides` and `Requires` remain generic Manifest metadata constraints
used only to validate the administrator-selected order. They do not
create a Provider/Consumer graph, identify specific Plugin IDs, or
generate an execution order. For each required fact in an individual
Execution Plan, exactly one eligible active Plugin in that same plan
must declare the matching `Provides` fact. No eligible provider is a
missing-provider validation error. More than one eligible active
provider is an ambiguous-provider validation error. The unique provider
must appear before every active Plugin that requires that fact in the
applicable ordered list; otherwise validation fails. One provider may
satisfy the same fact for multiple requiring Plugins. Gateway and
ServiceRoute sections, and the individual Route plans, are validated
independently; a provider in another section or another Route plan does
not satisfy the requirement.

These checks validate only declared metadata and ordering. Manifest
claims remain contracts, not proof of implementation behavior; the
Control Plane does not execute or inspect Plugin code and cannot
guarantee that a Plugin actually fulfills its declarations.

### 9.8 Immutable Plugin Execution Plan

PE-04.06 (#845) produces one immutable, versioned Gateway-level
`PluginExecutionPlan`. The plan has two independent execution sections:

1. An ordered list of active Gateway Plugin entries.
2. A map keyed by the existing, unique `Route.Key`, whose value is an
   independent, fully materialized ServiceRoute Plugin plan for that
   Route. A Route with no active ServiceRoute Plugins has an empty plan.

The conceptual public contract belongs in `Gateway.Abstractions` and
must be immutable, including nested collections and Configuration
payloads. A C#-style illustration (names are illustrative, not a final
serialization schema) is:

```csharp
public sealed record PluginExecutionPlan(
    int ContractVersion,
    string GatewayDeploymentId,
    ImmutableArray<PluginExecutionEntry> GatewayPlugins,
    ImmutableDictionary<string, ServiceRoutePluginPlan> ServiceRoutePlans);

public sealed record ServiceRoutePluginPlan(
    string RouteKey,
    ImmutableArray<PluginExecutionEntry> Plugins);

public sealed record PluginExecutionEntry(
    PluginId PluginId,
    string PackageVersion,
    string ContentDigest,
    ImmutablePluginConfiguration Configuration);
```

`GatewayDeploymentId` is the normalized Environment identity. It identifies the
Environment-wide Gateway deployment shared by every Gateway aggregate/Node in
that Environment. It is not a Gateway Node identity, a PublicationId, or a
SnapshotId, and it does not create a shared logical Gateway aggregate. It is
required so the Execution Plan and Snapshot manifest correlate to the same
Environment-wide deployment namespace.

The contract must carry, at minimum, its contract version, the exact
Plugin identity and package version, a content-digest reference, and the
effective Configuration needed by Runtime. Any additional execution
metadata must be justified by Runtime consumption. A sealed valid plan
contains only active Plugins. Validation diagnostics and build failures
are returned separately; an invalid or partially valid plan must not be
published as a valid plan.

PE-04.06 owns activation resolution, effective Configuration
resolution, ordering validation, plan construction, and the public
Runtime contract. It does not own Snapshot serialization. PE-05.01
(#797) owns serializing the stable plan contract into the versioned
Snapshot format, including Plugin Lock/artifact representation,
canonical hashing, and distribution metadata. PE-05 must consume the
PE-04.06 contract and must not redefine its activation or ordering
semantics.

### 9.9 Route-aware Runtime Dispatch and Lifecycle Boundary

BitWrite `Route.Id` remains the internal Control Plane identity.
`Route.Key` is the user-defined, non-null, unique key across the single
Gateway deployment. Generated Ocelot `FileRoute.Key` must receive this
existing value directly; a replacement key must not be generated from
`Route.Id` or from path/method/host values.

After Ocelot has selected a downstream route, Runtime dispatch uses the
matched `DownstreamRoute.Key` to perform a bounded lookup in
`ServiceRoutePlans`. The existing PE-03.05 pipeline architecture remains
intact. Route identity is not available in the earlier
`PreErrorResponder` stage; the earliest usable existing Plugin hook is
after Ocelot's route-finder stage (currently the `PreAuthentication`
position in the verified Ocelot `20.0.0` pipeline). The integration must
not redesign PE-03.05 stages.

Ocelot Aggregate behavior must be covered by integration tests before
claiming branch-safe dispatch. Tests must prove that each Aggregate
branch exposes the correct branch-specific `DownstreamRoute.Key`, that
it selects only that Route's plan, and that no branch accidentally uses
another branch's plan. Ocelot's cloned `HttpContext`, branch-local
`Items`, and shared `RequestServices` must be considered. Do not use
shared mutable request state, static state, or an assumed copied
`HttpContext.Items` value to transfer Route identity between branches.
If the correct branch key cannot be established at the dispatch point,
ServiceRoute Plugin execution for that branch must fail closed rather
than execute a potentially incorrect plan. This behavior requires an
explicit integration test.

Plugin package lifecycle and request selection are separate:

- Installed means a package is available in the Plugin Repository /
  Control Plane and can be selected in configuration.
- Package availability on a Gateway Node is a distribution/inventory
  fact; it does not itself activate the Plugin.
- A Plugin is included in the plan only if it is active at Gateway scope
  or in at least one Route's effective ServiceRoute plan.
- A ServiceRoute Plugin included for one or more Routes is loaded and
  initialized as a process-level Plugin instance according to the
  Runtime lifecycle. Request dispatch selects it only for Routes whose
  plans contain it.
- A Plugin inactive in every applicable scope is absent from the plan
  and Snapshot and must not be loaded or executed merely because it is
  installed or cached.

The plan is built before request processing. Runtime request dispatch
performs only the Route.Key lookup and execution of the already ordered
entries; it does not rebuild plans, resolve activation, merge
Configuration, or construct dependency graphs per request. Snapshot
application, atomic plan replacement, Node acknowledgement, and rollback
remain PE-05 responsibilities.

------------------------------------------------------------------------

### 9.10 Gateway Release Activation and Request Gate

**Approved decision.** Every request processed by a Gateway Node uses one
consistent active release for its whole processing. The product achieves
this with a maintenance **Request Gate** in front of the Ocelot
pipeline, not with per-request Ocelot configuration selection. Ocelot's
configuration source and reload mechanism are not replaced.

A release is the immutable pair of:

- The standard Ocelot configuration generated from one Snapshot.
- The exact published Plugin Execution Plan of the same Snapshot.

The Request Gate governs request admission:

- During normal operation the Gate is open and requests flow to Ocelot.
- To activate a release, the Gate stops admitting new requests. Requests
  arriving during activation wait in a **bounded** queue.
- Requests already admitted under the old release finish normally. The
  Node waits until they have drained before changing any active state.
- The new Ocelot configuration is applied through the existing supported
  mechanism and the exact verified Plugin Execution Plan is applied to the
  Runtime while the Gate stays closed.
- The Gate opens only after both components are confirmed active for the
  same Snapshot identity.
- Requests admitted after that execute entirely under the new release.

No request may execute with Ocelot configuration from one Snapshot and a
Plugin Execution Plan from another.

**Bounded waiting.** Waiting is bounded in time and capacity:

- Queue capacity is bounded so an activation cannot consume unbounded
  memory.
- A waiting request has a defined timeout policy.
- A request that exceeds the waiting time or the available capacity
  receives an explicit failure response; requests are never silently
  dropped.
- Waiting is never unbounded. The exact defaults, configuration location,
  and failure response are implementation details to be decided against
  the existing Gateway architecture.

**Draining.** The Gate distinguishes requests admitted before activation,
requests arriving during activation, and requests admitted after
activation. No active Ocelot or Runtime state changes until every
previously admitted request has finished. Long-running requests,
streaming responses, and WebSocket connections need explicit lifecycle
handling: a normal HTTP drain is not assumed to cover WebSockets, and a
bounded drain policy for them is a required implementation concern or an
explicitly documented open detail.

**Activation sequence.** Retrieve and verify the complete artifact set
before closing the Gate whenever possible, so downloading and validating
does not interrupt traffic. Prepare the release without exposing it, then:
close the Gate, drain, apply Ocelot configuration, apply the exact plan,
confirm both correspond to the same Snapshot identity, record the new
active identity, open the Gate, and report the result with structured
diagnostics. The Gate must be closed before any active state is modified.

**Failure and Last Known-Good.** If activation fails after the Gate has
closed, requests are not admitted into a partially updated state: the
previous Ocelot configuration and the exact previous Plugin Execution
Plan are restored, both are confirmed to belong to the same previous
Snapshot, and the Gate reopens only after that consistent release is
confirmed active. If restoration itself fails, the Gate stays closed and
a critical recovery failure is reported with an operational recovery
path.

**Consistency is enforced by the Gate, not by a reference swap.**
Publishing an immutable release reference atomically proves only that
readers of that reference see a complete value. It does not prove that
Ocelot and Runtime request processing transition together. The Gate,
drain, and activation protocol is what protects the actual consumers.

**Shared artifact verification.** The Gateway Node must verify the same
authoritative Snapshot artifact format as the Control Plane, and the two
must not maintain divergent artifact interpretation and verification
implementations. The Gateway Node must not reference Control Plane
Application or Domain merely to reuse verification. One shared
implementation is required; its package location and ownership must be
approved before implementation. Candidate locations are a bounded,
host-neutral reader and release verifier in `Gateway.Abstractions` (which
already owns `PluginExecutionPlan` and `IRuntimePluginCatalog`), or a
dedicated shared Gateway release package. The persisted Snapshot schema
and the PE-04.06 plan contract do not change either way.

**Implemented Gateway policy (PE-05.05).** The Gate is installed
immediately before the Ocelot pipeline. Defaults are a queue capacity of
100 waiting requests, a 30-second wait timeout, and a 60-second drain
timeout (`Gateway:Activation:QueueCapacity`, `WaitTimeoutSeconds`,
`DrainTimeoutSeconds`). A request that finds the queue full, or that
waits past the timeout, receives HTTP 503 with `Retry-After: 1`; no
request is silently dropped. Long-running, streaming, and WebSocket
requests keep their lease for the whole connection and are never
terminated: if they prevent the drain within the drain timeout,
activation aborts, the Gate reopens, and the previous release is kept.

**Preserved Node role.** The Gateway Node continues to receive
publication notifications, retrieve the persisted Snapshot artifacts,
generate or update the standard Ocelot configuration file, and let
Ocelot reload it through its supported mechanism. The BitWrite Runtime
consumes the exact Plugin Execution Plan of the same active Snapshot.

**Plugin inventory.** Local Runtime inventory validates availability and
compatibility only. It never decides which Plugins execute: the published
plan is the sole authority, and no second plan builder is introduced.

### 9.11 Environment-wide Publication and Gateway Reconciliation

**Approved decision: Environment-wide Release.** A Publication registers
exactly one immutable Release for an Environment. A newly created
Publication becomes the Latest Publication: the most recently created
Publication in the Environment's history. `CurrentVersion` is the
authoritative pointer to the Publication selected as the current desired
Gateway state; after Rollback it may reference an older historical
Publication that is not the Latest Publication. A Release is the Ocelot
configuration and exact Plugin Execution Plan of one Snapshot. Every
Gateway Node in that Environment must converge to the Publication
referenced by `CurrentVersion`. Publication scope is the Environment, not
a manually selected Node set. `TargetGatewayIds` must not define or
restrict operational activation scope. Gateway Nodes are independently identified by GatewayId. A newly started
or reconnected Node retrieves and activates the PublicationId from the
Environment `CurrentVersion`. Kubernetes-specific provisioning and autoscaling
are deferred. Per-Node Release
selection and manual rollout targeting are not introduced.

**One Publication per Snapshot per Environment.** Snapshot identity is
Environment-scoped. For a given `(EnvironmentId, SnapshotId)`, at most one
Publication may ever exist. That association is permanent: the same
Snapshot cannot be published again in that Environment, and a second
Publication requires a new Snapshot identity. Uniqueness is enforced
atomically at the application/domain persistence boundary, including
concurrent publication attempts; a read-before-write or UI-only check is
insufficient. Publishing an equivalent Snapshot in a different Environment
is permitted because the uniqueness key includes the Environment. This
constraint does not introduce a separate Release identity.

**Uniqueness survives retention.** Deleting or expiring historical Snapshot
artifacts, Publication details, or rollback data must not allow the same
`(EnvironmentId, SnapshotId)` to be published again. The implementation must
retain sufficient durable uniqueness information—such as a retained
uniqueness record or an equivalent mechanism—even when other historical
data is removed under retention. Historical artifacts need not be retained
forever; the durable fact and any required identity data needed to enforce
and resolve uniqueness must survive. The architecture does not prescribe a
specific storage design for this uniqueness information.

**Rollback is not an exception to uniqueness.** Historical rollback must
target an existing, valid Publication for the same Environment and
Snapshot. A Snapshot that has never been published to that Environment is
not an eligible rollback target, and rollback never creates the first
Publication. It changes `CurrentVersion` to reference the selected
historical Publication and does not create a duplicate Publication.
Rollback operation history, if required, is recorded independently from
the immutable Publication record.

**Latest Publication is not CurrentVersion.** Latest Publication means the
most recently created Publication in the Environment's history.
`CurrentVersion` means the Publication currently selected as the desired
Gateway state. After Rollback, `CurrentVersion` may reference an older
Publication even though a newer Latest Publication still exists.
Reconciliation and every activation path follow `CurrentVersion`; none may
select the chronologically latest Publication.

**Publication and Activation are separate concerns.** `Published` means
the exact Publication record, immutable Release, and Environment-level
`CurrentVersion` reference have been durably registered. Activation is the
independent per-Node process that retrieves, verifies, and applies that
Release. An offline
Node or a failed activation does not change an already successful
Publication into Failed. Activation health and progress are observable
independently from Publication status. Publication completion does not
require every Gateway Node to be online or healthy.

**Convergence mechanisms.** A Gateway Node converges through three
complementary mechanisms:

1.  **Startup recovery:** read the authoritative Environment
    `CurrentVersion`, resolve its exact `PublicationId`, and load that
    Publication's Release. Do not choose the chronologically latest
    Publication.
2.  **Pub/Sub notification:** a low-latency wake-up that prompts a
    running Node to resolve the current Publication from
    `CurrentVersion`. The notification is a hint, not the durable source
    of truth.
3.  **Periodic Reconciliation:** a background process that compares the
    active Publication and Release with the Publication referenced by
    `CurrentVersion` and starts activation when they differ.

These rules are mandatory:

-   Startup recovery, Pub/Sub notification, and periodic Reconciliation
    must read the same exact `PublicationId` from `CurrentVersion`. None
    may infer Publication identity from Snapshot version alone or select
    the chronologically latest Publication.
-   A missed, delayed, duplicated, or reordered notification must not
    prevent eventual convergence.
-   A notification must not cause a Node to permanently apply an obsolete
    Release; a notification payload must never override the authoritative
    `CurrentVersion`, and Reconciliation converges to the Publication
    referenced by that pointer, even when it is a historical Publication.
-   Startup recovery, notification handling, and periodic Reconciliation
    use one shared, concurrency-safe activation path wherever practical.
-   Concurrent triggers must not cause overlapping or unsafe activations.
-   If the desired Release is already active, Reconciliation is a no-op.
-   If Redis is temporarily unavailable, the Node retains its last
    known-good active Release and retries later.
-   If activation fails, the Node retains the previous active Release,
    reports the failure, and retries according to the defined retry
    policy.
-   The Request Gate, drain, apply, acknowledge, and atomic-activation
    guarantees in §9.10 remain unchanged.
-   No second activation architecture or parallel activation pipeline is
    introduced.

**No blocking live inventory preflight.** Snapshot, package, and
configuration validation belongs to the Control Plane before Publication.
Actual runtime compatibility and activation validation belongs to each
Gateway during activation. Live Gateway inventory may be exposed as
advisory/observability information, but it is never a blocking Publication
phase and Publication does not wait for Nodes to be online.

**CurrentVersion identity and persistence.** The Environment
`CurrentVersion` pointer is authoritative state, not a temporary cache
entry. It must store a direct `PublicationId` reference and thereby
identify the exact Publication, not merely a Snapshot version. The
Publication record must preserve its `EnvironmentId` and `SnapshotId`
association. The permanent uniqueness invariant
`(EnvironmentId, SnapshotId) -> PublicationId` remains mandatory for
publication admission, but it is not the normal identity mechanism for
`CurrentVersion` and must not be required to recover the current
Publication during activation. Snapshot version must never be used as a
substitute for `SnapshotId` or `PublicationId` unless the actual domain
model explicitly guarantees equivalence; the current model does not. No
`ReleaseId` or additional identity indirection is introduced. The pointer
must not have a TTL or expiration. Its retention is independent of
historical Snapshot retention and rollback retention. The architecture
does not itself guarantee Redis durability or eviction behavior:
deployments must explicitly establish and document the persistence,
eviction, and backup/restore assumptions required to keep this pointer
available.

**Migration from version-only CurrentVersion.** The current
implementation stores only a bare Snapshot version, so PE-05.06 must
migrate `ocelot:runtime:current:{env}` to a direct `PublicationId`
reference. Migration must use authoritative records that associate the
legacy Environment and Snapshot identity with the intended Publication.
It must not equate Snapshot version with `SnapshotId` or `PublicationId`,
and it must not select the chronologically latest Publication as a guess.
If a unique valid Publication cannot be established, migration must fail
closed or require explicit operator resolution rather than permit
activation of ambiguous state. After migration, startup recovery, Pub/Sub
handling, and periodic Reconciliation read the same exact
`PublicationId` from `CurrentVersion`.

**Activation result reliability and correlation.** A Gateway activation
result must be processed reliably; reading or claiming a result must not
irreversibly lose it if a worker crashes before processing completes,
including results read in a batch. No result may be removed from durable
processing state until successful processing is complete. Processing
supports safe retry and is idempotent. Every result is correlated with the
exact Environment, Snapshot, Publication, and Gateway Node.
`PublicationId` must be propagated through or reliably resolved for every
activation path; Snapshot version alone is insufficient. The uniqueness
invariant prevents the same Snapshot from being published twice in one
Environment, but it does not turn Snapshot version into a Publication
identifier. Gateway activation status remains separate from Publication
status. The required delivery semantics come first; a specific mechanism
such as Redis Streams is not mandated unless implementation and
architecture constraints justify it.

**Current implementation note.** As of `f89da96`, Publication creation
only rejects a Pending Publication for the same Snapshot and scans the
global Publication index; it does not enforce one Publication per
`(Environment, Snapshot)` atomically, and persisted Publication records do
not include Environment or an explicit `SnapshotId`; they carry only
`SnapshotVersion`. `ocelot:runtime:current:{env}` is written with a 7-day
TTL and stores only a bare Snapshot version, so the version-only to
`PublicationId` migration above is required. The Pub/Sub payload
includes `PublicationId`, but the Node ignores it; activation results
carry Gateway ID and Snapshot version but no `PublicationId`, and are
trimmed before processing. A Gateway activation failure can mark the
Publication Failed. These behaviors conflict with this section and are
remaining work in Backlog PE-05.06; this document does not claim they are
implemented.

-----------------------------------------------------------------------

## 10. Overall Plugin Lifecycle

The conceptual Plugin lifecycle is:

1.  **Development:** A developer implements a Plugin using the SDK.
2.  **Package:** Runtime code, Manifest, Schema, and dependencies are
    packaged.
3.  **Publish:** The versioned Package is published to the Plugin
    Repository.
4.  **Install:** The selected version is made available in the BitWrite
    environment.
5.  **Configure:** An administrator configures the Plugin in its
    permitted scope.
6.  **Validate:** Schema, compatibility, and configuration rules are
    validated.
7.  **Snapshot:** The effective state and active Plugins only are
    recorded in a Snapshot.
8.  **Publish Snapshot:** The immutable Release is registered as a new
    Publication, which becomes the Environment's Latest Publication, and
    its `PublicationId` is selected in `CurrentVersion`.
9.  **Runtime Deployment:** Each Gateway Node in the Environment
    independently retrieves, verifies, loads, and initializes the exact
    required Packages for that Release through startup recovery,
    notification, and periodic Reconciliation.
10. **Rollback:** If necessary, `CurrentVersion` is changed to reference an
    existing, valid Publication for a previous Snapshot. An unpublished
    Snapshot is not an eligible target. No new or duplicate Publication is
    created. The selected Publication becomes current even if a newer
    Latest Publication exists, and every Gateway Node converges through
    the same activation path.

Publication and activation are separate: Publication completes when the
Release and `CurrentVersion` reference are durably registered; Gateway
Nodes converge independently. A later `CurrentVersion` change does not
alter immutable Publication history. Package installation and Snapshot
publication are also independent operations. Publishing a new Package
does not, by itself, activate it in the Gateway.

------------------------------------------------------------------------

## 11. End-to-End Example: `log-elk`

Assume a developer creates a Plugin with ID `log-elk` and version
`1.0.0`.

### 11.1 Development and Publication

The Package contains:

-   Runtime assemblies
-   A Manifest identifying the Plugin and version
-   A Configuration Schema for connection and logging settings
-   Required dependencies

The Package is published to the Plugin Repository.

### 11.2 Installation

An administrator installs version `1.0.0`.

At this point:

-   The Plugin is available for selection in the Dashboard.
-   It is not yet active.
-   No Gateway Runtime behavior changes.
-   The Plugin is not included in a Snapshot.

### 11.3 Activation

The administrator enables the Plugin in Gateway settings and provides
its configuration.

After validation, a new Publication is created and becomes the
Environment's Latest Publication, and its `PublicationId` is selected as
`CurrentVersion`. The Snapshot contains the Plugin ID, version `1.0.0`,
exact Package hash, and effective configuration. It does not contain the
DLL files.

### 11.4 Execution

Each Gateway Node in the Environment independently retrieves the Release,
gets the Package from the Repository or distribution source, verifies its
hash, and then loads and initializes the Plugin through the Runtime Host.

All Nodes belonging to the same Environment must run the same version and
hash.

### 11.5 Deactivation

If the administrator deactivates `log-elk`, the next Snapshot no longer
includes it in the active Plugin set.

After the new Snapshot is applied, the Plugin is no longer part of the
desired runtime state. Its Package may remain installed so that it can
be activated again later.

### 11.6 Package Removal

If the administrator wants to remove the Package, they must first ensure
that no Draft or current configuration depends on it and publish a new
Snapshot without the Plugin.

If a retained historical Snapshot available for rollback still
references version `1.0.0`, the Package must be retained. It can be
removed only after the retention period or policy no longer requires any
referencing Snapshot.

------------------------------------------------------------------------

## 12. Approved Architectural Decisions

The following decisions have been explicitly agreed and form the
baseline for subsequent design work.

  -----------------------------------------------------------------------
  Area                                Decision
  ----------------------------------- -----------------------------------
  Primary architectural unit          Plugin, not Capability

  Packaging                           Each Plugin is an independent,
                                      installable Package

  Package contents                    Runtime implementation, Manifest,
                                      Schema, and dependencies

  Code execution                      In-process in the Gateway, assuming
                                      trusted Plugin code

  Independent development             Installing/updating a Plugin must
                                      not require rebuilding the Gateway
                                      Host

  Plugin groups                       Each Plugin belongs to exactly one
                                      group: Gateway or ServiceRoute

  Gateway Plugin configuration        Environment-wide Gateway settings

  Service/Route Plugin configuration  Service or Route settings

  Gateway activation                  Gateway root; no explicit binding
                                      defaults to Disabled

  ServiceRoute activation hierarchy   `Gateway → Service → Route`;
                                      nearest explicit state wins

  ServiceRoute Configuration          Route inherits Service Configuration
                                      when no Route Configuration exists

  Route precedence                    Route Configuration fully replaces
                                      Service Configuration for the same
                                      Plugin

  Configuration independence          Configuration source is independent
                                      of activation state

  Validation                          Configuration is validated when
                                      saved, even if the Plugin is
                                      inactive

  Installation vs. activation         Installation alone does not
                                      activate or execute a Plugin

  Snapshot contents                   Active Plugins only

  Package binaries                    Stored in Repository, not inside
                                      Snapshot

  Package identity in Snapshot        Exact version plus Package content
                                      hash

  Node consistency                    All Nodes of a Gateway run
                                      identical active Plugin versions
                                      and package content

  Package removal                     Blocked while referenced by Drafts
                                      or retained Snapshots

  Rollback                            Targets an existing, valid
                                      Publication for the same Environment
                                      and Snapshot; requires retaining its
                                      referenced Packages

  Plugin internal components          Middleware, Handlers, and services
                                      are owned and composed internally by
                                      their Plugin; no independent
                                      Capability unit is required

  Internal Middleware order            Defined by the owning Plugin

  Cross-Plugin execution order         Independent ordered Gateway Plugin
                                      list and one shared ServiceRoute
                                      order maintained by Control Plane

  Execution Plan                       One immutable Gateway-level plan:
                                      ordered Gateway Plugins plus a
                                      Route.Key-keyed map of independent,
                                      fully materialized ServiceRoute plans

  Route identity                       Existing required and unique
                                      `Route.Key`; `Route.Id` remains the
                                      internal Control Plane identity

  Execution Plan contract              Immutable and versioned in
                                      `Gateway.Abstractions`; Snapshot
                                      serialization belongs to PE-05.01

  ServiceRoute execution               Runtime conditionally selects and
                                      executes Plugins for each request
                                      using effective Service/Route state

  Manifest runtime declarations       Generic `Provides` and `Requires`;
                                      no hard-coded dependency on another
                                      Plugin ID

  Execution validation                Control Plane validates declared
                                      metadata and selected order; it does
                                      not prove actual Plugin behavior

  Order-list validation               Every active Plugin appears exactly
                                      once; duplicate or unknown entries
                                      fail; known inactive entries are
                                      filtered from effective plans

  Provides / Requires cardinality     Exactly one eligible active provider
                                      per required fact in each individual
                                      plan; missing or ambiguous providers
                                      fail; provider precedes consumer

  Ocelot configuration                `ocelot.json` remains standard and
                                      free of BitWrite-specific Plugin
                                      metadata

  Request-level release consistency   One consistent active release per
                                      request, enforced by a Request Gate
                                      in front of the Ocelot pipeline;
                                      no per-request Ocelot Configuration
                                      selection

  Ocelot configuration source         Unchanged: the Node writes the
                                      standard Ocelot file and Ocelot
                                      reloads it through its supported
                                      mechanism

  Activation waiting policy           Bounded queue capacity and a defined
                                      timeout; excess requests receive an
                                      explicit failure, never a silent drop

  In-flight request draining          Active state changes only after
                                      previously admitted requests finish;
                                      WebSocket and streaming lifecycles
                                      require explicit handling

  Last Known-Good on failure          Restore the previous Ocelot
                                      configuration and the exact previous
                                      plan, confirm the same previous
                                      Snapshot, and reopen the Gate only
                                      then; failed restoration keeps the
                                      Gate closed

  Shared artifact verification        One implementation shared by
                                      Control Plane and Gateway Node; the
                                      Node does not reference Control Plane
                                      Application or Domain; the exact
                                      package location requires approval

  Gateway Plugin inventory            Validates local availability and
                                      compatibility only; never replaces
                                      the published plan as authority

  Snapshot publication uniqueness     At most one Publication per
                                      (Environment, Snapshot), enforced
                                      atomically at persistence and
                                      preserved across historical
                                      retention; a new Publication requires
                                      a new Snapshot

  Environment-wide publication        One immutable Release per
                                      Environment; every Gateway Node
                                      converges to the Publication
                                      referenced by CurrentVersion

  Latest vs. current Publication      Latest is the most recently created
                                      Publication; CurrentVersion is the
                                      selected desired Publication and may
                                      be historical after Rollback

  Publication vs. activation          Publication registers the exact
                                      Publication and CurrentVersion;
                                      each Node independently retrieves, verifies, and applies the shared desired Publication
                                      and does not fail a successful
                                      Publication

  Gateway convergence                 Startup recovery, Pub/Sub
                                      notification, and periodic
                                      Reconciliation resolve the same
                                      CurrentVersion PublicationId and
                                      share one safe activation path

  CurrentVersion persistence          Direct PublicationId reference with
                                      no TTL; it identifies the exact
                                      Publication, may reference a
                                      historical Publication, and is not
                                      resolved from version-only data

  Activation result correlation       Exact Environment, Snapshot,
                                      Publication, and Gateway; reliable,
                                      retryable, idempotent processing
                                      never relies on version alone

  Gateway inventory visibility        Advisory/observability only; never a
                                      blocking Publication prerequisite
  -----------------------------------------------------------------------

------------------------------------------------------------------------

## 13. Open Technical Design Topics

The following topics do not contradict the approved architecture, but
they have not yet been finalized. They must not be treated as approved
decisions without further review.

### 13.1 Plugin SDK Contract

-   Official Plugin interfaces and extension points.
-   Service registration contract.
-   Middleware and Handler contribution contract.
-   Plugin access to Host services and configuration.
-   SDK and Runtime version compatibility.

### 13.2 Package Format and Manifest

-   Final Package format.
-   File layout and Plugin entry point.
-   Exact Manifest schema.
-   Versioning policy.
-   Plugin dependency model and version conflict resolution.

### 13.3 Assembly Loading

-   Exact `AssemblyLoadContext` strategy.
-   Shared and conflicting dependency management.
-   Prevention of duplicate or incompatible assembly loading.
-   Unload behavior and its actual limitations in .NET.

### 13.4 Pipeline and Execution Ordering

The following high-level rules are approved: Plugin developers define
their own internal Middleware order; administrators select the order
between Plugins in the Control Plane Dashboard; the Control Plane
validates the selected order against generic Manifest `Provides` and
`Requires` declarations; and the Runtime applies the validated plan.
ServiceRoute Plugin selection is conditional on the effective
Service/Route state.

The following implementation details remain open for PE-04.06:

-   Exact Manifest schema and vocabulary for `Provides` and `Requires`,
    including the formal matching rules for a declared requirement and
    a declared fact. The cardinality and ordering policy is fixed below.
-   Stable diagnostic codes and diagnostic payload details for missing,
    ambiguous, duplicate, unknown, and out-of-order entries.
-   Final public C# type names and the immutable Configuration value
    representation in `Gateway.Abstractions`.
-   Ocelot Aggregate integration proof that each branch exposes its own
    correct `DownstreamRoute.Key` at the selected dispatch hook.

The following decisions are approved and must not be reopened as design
questions: Gateway and ServiceRoute plans are independent; Gateway
ordering is maintained in Gateway settings; one shared ServiceRoute
order is maintained at Control Plane level; every active Plugin must
appear exactly once in its applicable order; duplicate or unknown order
entries fail validation; known inactive entries are filtered out; each
required Manifest fact has exactly one eligible active provider in the
same individual Execution Plan, with missing or multiple providers
failing validation and the provider ordered before its consumer;
activation scopes are Gateway-only for Gateway Plugins and
`Gateway → Service → Route` for ServiceRoute Plugins; Route identity is the existing
`Route.Key`; and the immutable versioned plan contract is owned by
`Gateway.Abstractions`.

### 13.5 Snapshot Application

The immutable Plugin Execution Plan contract is defined by PE-04.06 in
`Gateway.Abstractions`. PE-05.01 owns its Snapshot serialization,
Snapshot schema/versioning, Plugin Lock and artifact representation,
canonical hashing, and distribution format. Snapshot work must consume
the stable plan contract rather than redefine its semantics.

-   Durable delivery, claim, retry, and idempotency for activation
    results, subject to §9.11.
-   Periodic Reconciliation interval, backoff, and jitter.
-   Behavior when the Repository is unavailable.
-   Package caching and retrieval.
-   Behavior when a Plugin fails to load.
-   Rollback policy and restoration of the last healthy state.
-   Whether applying changes requires a Runtime restart.
-   Request Gate queue capacity, waiting timeout, configuration location,
    and the failure response policy.
-   Bounded drain policy for WebSocket and other long-lived connections.
-   The shared artifact-verification package location and ownership
    (see §9.10).

### 13.6 Security and Trust

-   Trusted package source policy.
-   Package signing and signature verification.
-   Hash verification and package supply-chain integrity.
-   Plugin access controls for Host capabilities.
-   Auditing and logging of installation and publication operations.

### 13.7 Retention and Removal

-   Retention policy for historical Snapshots.
-   Retention policy for Package versions.
-   Removal of unused versions.
-   Detection of remaining references from Drafts and Snapshots.
-   Durable uniqueness information for `(EnvironmentId, SnapshotId)` that
    survives Snapshot-artifact, Publication-detail, and rollback-data
    retention; deleting historical data must not permit republishing the
    same Snapshot in the same Environment.
-   Operational assumptions for the non-expiring Environment
    `CurrentVersion` pointer, independent of historical Snapshot and
    Package retention.

### 13.8 Request Context and Plugin Coordination

If Plugins need shared information associated with an incoming request,
the Request Context contract must be designed separately. It must be
generic and independent of example use cases such as Consumer or Rate
Limiting, and it must account for Ocelot 20 parallel processing
behavior.

------------------------------------------------------------------------

## 14. How to Use This Document

This document is the reference for foundational Plugin Ecosystem
architecture decisions. Detailed technical design, data models, APIs,
UI, and implementation must remain consistent with its approved
principles.

Any change to an approved decision must be raised as an architectural
change and agreed upon before implementation.

Items listed under **Open Technical Design Topics** must be investigated
as separate design questions. Their presence does not authorize
implementation to choose an arbitrary solution.

**Final principle:** BitWrite manages Plugin as an independent unit of
development, packaging, installation, configuration, publication, and
execution. A Snapshot describes only the desired active runtime state,
while the Plugin Repository owns executable package storage and
distribution.


### Gateway aggregate and Node identity

- Every independently running/provisioned Ocelot Gateway Node is represented by its own Gateway Aggregate Root record in the Control Plane. Multiple Nodes in one Environment mean multiple Gateway aggregate records.
- Each record has a unique stable GatewayId, an explicit Environment, and a NodeName unique within that Environment. GatewayId identifies that individual Gateway aggregate/Node and is not shared by multiple Nodes.
- The same provisioned Node retains its GatewayId across process restarts. A newly provisioned/replacement Node receives a new GatewayId.
- SessionId and fencing token identify the current process session and change on restart/re-registration. They are not stable Node identity.
- There is no second stable GatewayNodeId/NodeId. Registration, session, heartbeat, fencing, and inventory are scoped directly by GatewayId.

### Environment-wide desired state and publication

- Gateway aggregate records are independent Node identities, not independent desired-configuration targets.
- All active Gateway Nodes in one Environment must have identical effective Ocelot configuration, Gateway Plugin Activation and Configuration, exact Plugin versions/content, and Plugin Execution Plan.
- No per-Node override of desired Ocelot settings, Plugin configuration, Activation, or Publication is permitted.
- Snapshot composition must use one deterministic Environment-wide desired state. It must not choose an arbitrary Gateway record or silently select one Node's settings. Conflicting persisted per-Gateway source values must fail closed until an explicitly defined Environment-level authority resolves them.
- Publication and CurrentVersion are Environment-wide. Every active Node retrieves, verifies, and applies the exact Publication selected by that Environment's CurrentVersion. An offline Node converges after reconnect/reconciliation.
- Publication does not wait for every Node to be online. Inventory remains advisory and must not gate Publication. After rollback, CurrentVersion may point to an older Publication; Nodes apply that exact current pointer, not the chronologically latest Publication.

### Node lifecycle and deferred provisioning

- Temporary unavailability does not mean deletion. Retain the Gateway record and allow the same Node to re-register with the same GatewayId and a new process SessionId/fencing token.
- Decommissioning is explicit: disable/fence future registration and activation before retirement. Deleting a record while its process may still be running is not valid decommissioning. Preserve historical identity/audit data according to retention.
- Kubernetes-specific automatic identity provisioning, Pod replacement identity assignment, and autoscaling are deferred. Do not introduce Kubernetes assumptions or implementation into PE-06.01.
