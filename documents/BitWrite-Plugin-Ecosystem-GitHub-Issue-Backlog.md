# BitWrite Ocelot Console --- Plugin Ecosystem GitHub Issue Backlog

> **Purpose:** Backlog-generation specification for the Plugin Ecosystem
> Architecture & Implementation Blueprint.\
> **Repository:** `bitwrite-dev/BitWrite-Ocelot-Console`\
> **Target branch:** `develop`\
> **Historical baseline recorded in architecture blueprint:** commit
> `c936c4334aa8b9277620374d5b34f0ac4ecca542` (source inspected for the
> Blueprint; not necessarily the current `develop` HEAD)\
> **Last recorded `develop` integration state:** commit `1e610e6` (PR
> #840 merge, 2026-12-07, completing PE-03.04; re-check before
> treating it as current)\
> **Previous audit source snapshot:** commit `5304d8e` (historical audit
> scope only; not a full audit of `149c930` or the current `develop`
> branch)\
> **Target framework / Ocelot target:** .NET 10 / Ocelot `20.x` (minimum
> `20.0.0`). The repository references Ocelot `20.0.0`, updated and
> verified by PE-03.02 (#786).\
> **Document role:** Tell an AI coding agent how to create a complete,
> dependency-aware GitHub issue backlog. It is not an instruction to
> start implementing the work.

------------------------------------------------------------------------

# 1. What this document is for

The Plugin Ecosystem Architecture & Implementation Blueprint describes
the target architecture and the product outcome.

This document translates that target into a **structured, phased,
actionable GitHub backlog**.

The AI agent receiving this document must:

1.  Read the companion architecture blueprint.
2.  Inspect the current `develop` branch before creating issues.
3.  Validate every proposed issue against the actual current source.
4.  Create GitHub Epic issues and implementation issues with clear
    scope, dependencies, acceptance criteria, and test expectations.
5.  Link issues to their parent Epics and add dependency references.
6.  Keep the work ordered so foundational contracts are completed before
    dependent implementation.
7.  Stop after creating and reporting the backlog.

**The agent must not start implementing code, modify project files,
create branches, or open pull requests as part of this task.**

The desired output is a well-structured GitHub backlog that can guide
implementation one issue at a time.

# 2. Source of truth and precedence

Use these sources in this order:

1.  **Current repository source on `develop`:** authoritative for what
    exists today.
2.  **Plugin Ecosystem Architecture & Implementation Blueprint:**
    authoritative for approved target direction and architectural
    constraints.
3.  **This backlog specification:** authoritative for the intended issue
    breakdown and sequencing.
4.  **Agent recommendations:** may refine issue boundaries, but must be
    identified as recommendations and must not silently change approved
    decisions.

The commit identifiers in this document are provenance, not claims
about the current `develop` HEAD. Re-inspect the branch before creating
issues or treating any recorded commit as current.

If the current repository has changed since the recorded baseline:

-   Re-check the relevant projects, types, APIs, tests, package
    versions, and workflows.
-   Do not create issues for work already completed.
-   Update issue scope to reflect the actual remaining gap.
-   If an issue is no longer needed, omit it and explain why in the
    final report.
-   If new work is required to meet the approved architecture, add a
    clearly justified issue under the appropriate Epic.
-   Do not treat a file name or class name as proof that a capability is
    fully implemented; inspect its behavior and tests.

If the architecture blueprint and current source appear inconsistent, do
not silently rewrite the target. Create a decision-required item or
report the conflict for product-owner clarification.

# 3. Approved constraints --- do not reopen as implementation choices

The following decisions are already approved:

-   Runtime Plugins execute **inside the Gateway process**.
-   Runtime Plugin packages are installed as NuGet dependencies and
    registered at compile time.
-   Runtime Plugin code changes require normal Gateway Build/Deploy;
    arbitrary DLL hot-loading is out of scope.
-   No mandatory Agent or Sidecar process.
-   Customers may keep their own Ocelot Gateway application; BitWrite
    provides an integration package/API.
-   The first release targets Ocelot `20.x` with minimum `20.0.0`.
    Ocelot `18.x` and `19.x` are unsupported; Ocelot `21.x+` is future
    scope. Compatibility with individual `20.x` releases must be verified
    through integration tests; numeric version comparison alone must not
    establish support. Do not build a multi-version compatibility
    framework, per-major package family, general version-adapter
    framework, multi-version emitter, complex version ranges, or
    future-version abstractions.
-   Support Configuration-only, Runtime-only, and Hybrid Plugins.
-   One Plugin may expose multiple independently identified
    Capabilities.
-   Control Plane and Gateway Runtime contracts and responsibilities
    must be separated.
-   `ocelot.json` remains standard Ocelot JSON and must not contain
    BitWrite-only metadata.
-   Runtime extension configuration and Plugin lock/provenance are
    stored separately and bound to the same immutable Snapshot.
-   Snapshot and Publication must validate target Gateway Runtime
    inventory and compatibility.
-   Public Plugin SDK contracts must not expose internal
    Domain/Application/Infrastructure types.
-   The legacy Plugin architecture is replaced directly. BitWrite
    Ocelot Console has no official release, so no backward
    compatibility, adapter, compatibility layer, or legacy data
    conversion is required. Legacy contracts, models, registrations,
    API/DTOs, UI, samples, and tests must be removed or rewritten.
-   Snapshot and Publication remain Plugin-aware. Only their dependency
    on legacy Plugin models and contracts is removed.
-   Do not introduce MediatR or abstractions named Mediator, Message,
    IRequest, or IRequestHandler.

Issues may refine implementation details, but must not reverse these
decisions.

Existing issue bodies #769, #786, and #815 may still describe the prior
Ocelot 18.0.0 target. They are not authoritative for this backlog until
they are separately updated; this document defines the Ocelot 20.x
target.

## 3.1 Deferred future scope

The following are not first-release tasks and must not be added to
current issues without separate product-owner approval:

-   Multi-version Ocelot compatibility framework.
-   Per-major Ocelot package families such as `Gateway.Ocelot.V20` or
    `Gateway.Ocelot.V25`.
-   General version-adapter framework for future Ocelot versions.
-   Multi-version feature emitter or configuration mapping for
    unsupported Ocelot versions.
-   Complex Ocelot version ranges and compatibility rules.
-   Tests, support, or compatibility claims for Ocelot `18.x`, `19.x`,
    `21.x+`, or unverified `20.x` releases.
-   Abstractions or infrastructure created solely for future-version
    support.

# 4. Backlog structure and conventions

## 4.1 Epic hierarchy

Create these parent Epic issues:

  -----------------------------------------------------------------------
  Epic key                Epic title              Priority
  ----------------------- ----------------------- -----------------------
  PE-EPIC-00              Plugin Ecosystem ---    P0
                          Baseline, Architecture  
                          Decisions & Delivery    
                          Plan                    

  PE-EPIC-01              Public Plugin SDK,      P0
                          Manifest & Capability   
                          Contracts               

  PE-EPIC-02              Configuration Plugin    P0
                          Pipeline & Validation   

  PE-EPIC-03              In-Process Gateway      P0
                          Runtime & Ocelot        
                          Integration             

  PE-EPIC-04              Hybrid Plugins,         P1
                          Capability Dependencies 
                          & Shared Request        
                          Context                 

  PE-EPIC-05              Plugin-Aware Snapshot,  P0
                          Publication & Runtime   
                          Activation              

  PE-EPIC-06              Plugin Lifecycle, API & P1
                          Dashboard Experience    

  PE-EPIC-07              Security,               P1
                          Compatibility,          
                          Documentation & Release 
                          Readiness               
  -----------------------------------------------------------------------

Each Epic must contain: - Goal and user/product outcome. - Scope and
explicit non-goals. - Child issue checklist with links. - Dependencies
on other Epics. - Epic-level Definition of Done. - Risks and unresolved
decisions.

## 4.2 Issue keys

The keys such as `PE-01.01` are planning identifiers only. They are not
GitHub issue numbers.

Use them in issue titles or the issue body so dependencies remain
understandable before GitHub assigns issue numbers.

Recommended title format:

`[PE-01.01] Define public Plugin manifest and capability descriptor contracts`

## 4.3 Labels

Create or reuse labels. Avoid creating duplicate labels with different
capitalization.

Suggested labels:

-   `area:plugin-sdk`
-   `area:plugin-configuration`
-   `area:gateway-runtime`
-   `area:snapshot-publication`
-   `area:dashboard`
-   `area:security`
-   `area:documentation`
-   `type:epic`
-   `type:architecture`
-   `type:feature`
-   `type:refactor`
-   `type:testing`
-   `type:documentation`
-   `priority:P0`
-   `priority:P1`
-   `priority:P2`
-   `blocked`
-   `needs-product-decision`

Use the repository's existing label vocabulary if it already has an
established convention.

## 4.4 Priority meaning

-   **P0:** Foundational or release-blocking. Must be completed before
    dependent work or first production-ready Plugin release.
-   **P1:** Required for a complete and supportable ecosystem, but may
    follow the foundational runtime and Snapshot path.
-   **P2:** Improvement that can be scheduled after the first complete
    end-to-end Plugin journey.

## 4.5 Issue quality requirements

Every implementation issue must include:

1.  **Context:** current behavior and why it is insufficient.
2.  **Goal:** one clear outcome.
3.  **Scope:** explicit included work.
4.  **Out of scope:** prevent accidental expansion.
5.  **Implementation notes:** relevant projects/files and contracts to
    inspect, not a rigid assumed file list.
6.  **Acceptance criteria:** observable, testable statements.
7.  **Testing requirements:** unit/integration/architecture/e2e tests as
    appropriate.
8.  **Dependencies:** planning keys and, after creation, GitHub issue
    links.
9.  **Documentation impact:** if any.
10. **Replacement/compatibility impact:** which legacy Plugin
    code/API/data is removed, and which public SDK or Ocelot
    compatibility surfaces remain relevant.

Avoid vague tasks such as "improve Plugin architecture", "implement
Runtime", or "fix Snapshot". Split them into deliverable outcomes.

# 5. Epic and issue specifications

------------------------------------------------------------------------

# EPIC PE-EPIC-00 --- Plugin Ecosystem: Baseline, Architecture Decisions & Delivery Plan

**Goal:** Confirm the implementation plan against the latest repository
and lock package boundaries, compatibility rules, and the direct
legacy-replacement strategy before foundational code changes begin.

**Depends on:** None.

## PE-00.01 --- Revalidate Plugin Ecosystem baseline against current develop

**Status:** Completed (issue #767). Source-backed baseline report: `documents/plugin-ecosystem-baseline-revalidation.md`.

**Type:** Architecture / Testing · **Priority:** P0

### Context

The architecture blueprint records a static review baseline. The
repository may have moved since the inspected archive.

### Scope

-   Inspect the current branch and commit.
-   Map all Plugin-related projects, contracts, loaders, registries, use
    cases, persistence, API endpoints, Dashboard components,
    Snapshot/Publication flow, Gateway startup, and tests.
-   Verify current target frameworks and package versions.
-   Record which findings from the architecture blueprint remain valid,
    are fixed, or have changed.
-   Identify any additional gaps required to meet the approved target.

### Acceptance criteria

-   A source-backed current-state report is attached to the issue.
-   Each major architecture finding is marked `confirmed`,
    `already fixed`, `changed`, or `not reproducible`.
-   Relevant paths and types are listed.
-   No implementation code is changed by this issue.
-   A revised implementation dependency map is available.

## PE-00.02 --- Define Plugin SDK package boundaries and dependency graph

**Status:** Completed (issue #768). ADR-0001 accepted: `documents/adr/0001-plugin-sdk-package-boundaries.md`.

**Type:** Architecture · **Priority:** P0

### Scope

-   Define the responsibility of Plugin Abstractions, Configuration
    contracts, Gateway Runtime Abstractions, Ocelot integration, and
    Management API SDK.
-   Define allowed project/package references.
-   Ensure public packages do not depend on product Domain, Application,
    Infrastructure, API, or Redis persistence.
-   Decide whether proposed abstractions should be separate NuGet
    packages or a smaller package set while preserving the boundaries.
-   Document package ownership and versioning.

### Acceptance criteria

-   A dependency diagram is approved.
-   A package responsibility matrix is documented.
-   No dependency cycle exists.
-   Public package dependency constraints are explicit.
-   Existing `BitWrite.OcelotConsole.SDK` Management API responsibility
    remains distinct from Plugin authoring contracts.

## PE-00.03 --- Verify Ocelot 20.x integration extension points and ordering constraints

**Status:** Completed for Ocelot `20.0.0` verification (2026-12-05).
15/15 proofs pass against the exact `20.0.0` package and source. ADR-0002
remains `Proposed`; PE-03.02 has since been completed (issue #786,
PR #838). Evidence is limited to
`20.0.0` and does not establish compatibility with any other `20.x`
release. Report:
`documents/pe-00.03-ocelot-20.0.0-verification-report.md`. The Control
Plane authentication defect and configuration-generation blockers are
recorded below as implementation work, not as fixed findings.

**Type:** Architecture / Spike · **Priority:** P0

### Scope

-   Verify the exact Ocelot 20.x APIs available to the current Gateway,
    starting with the minimum supported `20.0.0` package.
-   Evaluate supported middleware injection/override hooks.
-   Evaluate Authentication/Authorization integration.
-   Evaluate DelegatingHandler registration, selection, and ordering.
-   Determine which extension points can be supported as stable public
    contracts.
-   Record limitations and adapter boundaries.
-   Do not rely on the historical Ocelot 18.0.0 analysis or APIs from
    other Ocelot versions without fresh verification.

### Acceptance criteria

-   A version-specific technical decision record for Ocelot 20.x is
    produced.
-   Each supported extension point has a small executable proof or
    integration test against the exact verified 20.x package.
-   Unsupported or unsafe extension points are explicitly documented.
-   Middleware ordering constraints are documented.
-   The decision is based on the exact Ocelot 20.x package/source, not on
    18.0.0 evidence or assumptions.

### Ocelot 20.0.0 verification outcome (2026-12-05)

The runtime extension surface is feasible for the tested scenarios. The
15/15 proof suite covers API shape, explicit configuration, hook order,
built-in auth/authz with hand-authored configuration, delegating handlers,
`PreErrorResponder` short-circuiting, and the current Control Plane output.
The proof also reproduced defects in the current generated configuration.

| Finding | Classification | Owning task(s) | Required work |
| --- | --- | --- | --- |
| Missing `AuthenticationProviderKey`; nested `RouteClaimsRequirement`; protected route served without authentication. | **Failed — critical security defect** | PE-02.04, PE-03.06 | Emit a valid provider key and flat claim dictionary; include authorization in published Snapshot content; prove rejection and acceptance with generated/published configuration. |
| Rate-limit `Period: "Minute"` rejected at startup. | **Failed** | PE-02.04, PE-02.07, PE-03.02 | Emit `1s`/`1m`/`1h`/`1d`; add startup and request-level tests. |
| QoS `TimeoutValue` uses seconds, Ocelot interprets milliseconds. | **Failed** | PE-02.04, PE-03.02 | Convert units; test actual timeout with a delayed downstream. |
| `DownstreamHttpVersionPolicy` and `HttpHandlerOptions.PooledConnectionLifetime` are absent from the Ocelot `20.0.0` model. | **Failed / unsupported** | PE-02.04, PE-03.02, PE-07.04 | Stop emitting or reject explicitly; document as unsupported; do not claim effectiveness. |
| Control Plane still targets `V18_0`; `OcelotVersionCatalog` contains only `V18_0`. | **Failed / gap** | PE-02.04, PE-05.04, PE-05.06, PE-03.02, PE-07.04 | Align catalog, Settings selection, generation, Snapshot validation, publication preflight, and runtime compatibility. |
| Ocelot `20.0.0` ships only a `net7.0` asset; proof ran on `net10.0`. | **Risk identified** | PE-07.04, PE-03.02 | Record the Target Framework/release-policy decision; do not change TFMs in this task. |

Dependencies: PE-02.04 owns the Control Plane generation changes. PE-03.06
owns authentication/authorization registration and request-level proofs.
PE-03.02 owns the Ocelot package integration and startup/request-flow tests.
PE-05.04 and PE-05.06 own Snapshot validation and publication preflight.
PE-07.04 owns the compatibility matrix and Target Framework policy.

## PE-00.04 --- Define Plugin lifecycle, compatibility and direct-replacement decisions

**Status:** Completed (issue #770; ADR-0003 accepted 2026-12-04). Direct-replacement decisions recorded; implementation remains in owner issues. ADR-0002 remains Proposed; do not treat it as approved.

**Output:** `documents/adr/0003-plugin-lifecycle-compatibility-and-replacement.md` (Accepted 2026-12-04).

**Type:** Architecture · **Priority:** P0

### Scope

-   Separate Control Plane registration/configuration state from Gateway
    package deployment/activation state.
-   Define Plugin and Capability lifecycle terms.
-   Define compatibility dimensions: Plugin package, Manifest,
    Capability contract, SDK, BitWrite, .NET, Ocelot.
-   Define the direct-replacement inventory for legacy `IOcelotPlugin`,
    Redis records, Route bindings, API/DTOs, Dashboard behavior,
    samples, and tests.
-   State explicitly that no backward compatibility, adapter,
    compatibility layer, or legacy data conversion is required.
-   Define required vs optional capability semantics.

### Acceptance criteria

-   Lifecycle state diagrams are documented.
-   Compatibility policy is documented for the new architecture only.
-   Legacy-to-target replacement inventory and deletion plan are
    documented.
-   No adapter or compatibility layer is permitted for legacy Plugin
    contracts.
-   Required/optional behavior is unambiguous.
-   Any unresolved product decision is listed explicitly rather than
    assumed.

------------------------------------------------------------------------

# EPIC PE-EPIC-01 --- Public Plugin SDK, Manifest & Capability Contracts

**Goal:** Enable independent third-party Plugin development through
stable public NuGet contracts, without referencing internal BitWrite
projects.

**Depends on:** PE-EPIC-00.

## PE-01.01 --- Create public Plugin Abstractions package

**Status:** Completed (issue #771, PR #820, merge commit `66fd144`). Package has 84 initial tests and an external consumer sample.

**Type:** Feature / Refactor · **Priority:** P0

### Context

The current `IOcelotPlugin` contract is in the product Domain project.
Third-party Plugins therefore depend on an internal product assembly.

### Scope

-   Create the public package boundary agreed in PE-00.02.
-   Move or redesign stable public types without leaking Domain
    entities.
-   Define namespace, assembly identity, package metadata, XML
    documentation, and public API review policy.
-   Keep internal application/persistence models private.
-   Define semantic versioning expectations.

### Acceptance criteria

-   Public abstractions build as an independently packable NuGet
    package.
-   Public package has no reference to BitWrite internal
    Domain/Application/Infrastructure/API projects.
-   Public API documentation is generated.
-   An external sample project can reference the package without
    referencing the main repository projects.

## PE-01.02 --- Define versioned Plugin Manifest and metadata validation

**Status:** Completed (issue #772, PR #821, merge commit `4fc23e6`). Manifest validation suite reached 151 passing tests.

**Type:** Feature · **Priority:** P0

### Scope

Define and validate stable metadata including: - Stable Plugin ID. -
Name, description, publisher. - Semantic package version. - Manifest
schema version. - License/documentation/source metadata. - Package ID
and digest/provenance fields where applicable. - Supported BitWrite,
.NET, and Ocelot compatibility. - Capabilities and dependencies. -
Deprecation/retirement metadata.

### Acceptance criteria

-   Manifest schema is versioned.
-   Invalid/missing/duplicate identifiers are rejected with stable
    diagnostics.
-   Version strings are parsed and validated.
-   Unsupported Manifest versions are rejected.
-   Unit and contract tests cover valid and invalid manifests.

## PE-01.03 --- Define Capability descriptor and host/scope semantics

**Status:** Completed (issue #773, PR #822, merge commit `dba63e2`).

**Type:** Feature / Architecture · **Priority:** P0

### Scope

-   Define independently identified Capabilities.
-   Separate Plugin category from Capability type.
-   Define Host (`ControlPlane`, `GatewayRuntime`).
-   Define configuration scope (`Global`, `Gateway`, `Service`, `Route`)
    only where supported.
-   Define execution scope/lifetime separately.
-   Allow one Plugin to expose multiple capabilities.
-   Avoid conflating existing `PluginScope` and `CapabilityScope`.

### Acceptance criteria

-   A Plugin can declare multiple capabilities.
-   A Capability declares its host, contract version, supported scopes,
    and configuration requirements.
-   Unsupported scope/host combinations are rejected.
-   Tests cover Configuration-only, Runtime-only, and Hybrid
    declarations.

## PE-01.04 --- Define Configuration Plugin public contracts

**Status:** Completed (issue #774, PR #823, merge commit `b143582`). 74 contract tests passing.

**Type:** Feature · **Priority:** P0

### Scope

-   Define public Configuration Plugin contracts.
-   Define configuration context and contribution result.
-   Support validated configuration schema/default metadata.
-   Define supported contribution targets and scopes.
-   Keep Ocelot-specific output behind the appropriate adapter.
-   Define deterministic contribution and diagnostic behavior.

### Acceptance criteria

-   A third-party Configuration Plugin can implement the public
    contract.
-   Contract types do not expose internal Domain entities.
-   Configuration and contribution errors are represented explicitly.
-   Contract tests cover valid and invalid contribution results.

## PE-01.05 --- Define Gateway Runtime Plugin public contracts

**Status:** Completed (issue #775, PR #824, merge commit `ee6eaee`). 69 contract tests passing.

**Type:** Feature · **Priority:** P0

### Scope

-   Define Runtime Plugin registration and lifecycle contracts.
-   Define controlled Gateway extension context.
-   Define supported DI/service registration hooks.
-   Define middleware/handler/Authentication extension registration
    abstractions.
-   Define startup/shutdown and cancellation semantics.
-   Define diagnostics and health reporting contracts.
-   Avoid exposing unrestricted internal host objects.

### Acceptance criteria

-   Runtime Plugin can be authored against public packages only.
-   Runtime contract does not reference Control Plane Domain/Application
    types.
-   Lifetime and thread-safety expectations are documented.
-   Startup and shutdown behavior is testable.
-   No dynamic assembly-loading requirement is introduced.

## PE-01.06 --- Define capability dependency and ordering metadata

**Status:** Completed (issue #776, PR #825, merge commit `b8aba7d`). 197 Plugin Abstractions tests passing.

**Type:** Feature · **Priority:** P1

### Scope

-   Declare required and optional capability dependencies.
-   Declare provider/consumer relationships where needed.
-   Define deterministic ordering constraints.
-   Define duplicate, missing dependency, and cycle diagnostics.
-   Keep Plugin implementation references out of dependency
    declarations.

### Acceptance criteria

-   Capability dependencies are declarative and version-aware.
-   Missing required dependencies fail validation.
-   Cycles are detected and reported with a useful path.
-   Ordering is deterministic and covered by tests.

## PE-01.07 --- Package and publish public SDK artifacts

**Status:** Completed (issue #777; verified 2026-12-04). Public packages now produce `.nupkg` and `.snupkg` artifacts with README, XML documentation, and package validation; `eng/validate-public-packages.sh` validates contents and restores clean external samples, and the required .NET CI workflow runs it. The SDK package no longer references Domain. Workflow: `documents/plugin-sdk-packaging-and-prerelease-feed.md`.

**Type:** Build / Release · **Priority:** P1

### Scope

-   Configure NuGet package metadata and versioning.
-   Add pack validation.
-   Ensure symbols/XML docs are available according to repository
    conventions.
-   Add CI validation for public package build and pack.
-   Define prerelease package feed workflow.

### Acceptance criteria

-   Public packages can be packed in CI.
-   Package contents do not accidentally include internal
    source/artifacts.
-   Package references restore from a clean external sample.
-   Package version and compatibility metadata are consistent.

------------------------------------------------------------------------

# EPIC PE-EPIC-02 --- Configuration Plugin Pipeline & Validation

**Goal:** Make the Control Plane Configuration Plugin pipeline
extensible, deterministic, schema-validated, and safe against silent
omission.

**Depends on:** PE-EPIC-01.

## PE-02.01 --- Replace the legacy Domain Plugin pipeline with public Configuration Plugin contracts

**Type:** Refactor · **Priority:** P0

### Scope

-   Replace the existing Control Plane loader/catalog and configuration
    contribution path with the new public Configuration Plugin contracts.
-   Reimplement the Rate Limiting product behavior against the public
    contracts; do not preserve the legacy implementation.
-   Avoid exposing Domain types through the public SDK.
-   Remove the legacy `IOcelotPlugin` production path rather than
    adapting or deprecating it.
-   Split this issue if replacement and removal are too large for one
    focused PR.

### Acceptance criteria

-   Control Plane discovers and executes a Plugin using the new public
    contract.
-   Rate Limiting behavior is covered by new contract-based tests.
-   No third-party Plugin needs a Domain project reference.
-   Production no longer uses `IOcelotPlugin`,
    `Domain.Plugins.PluginManifest`, `PluginRouteContext`,
    `IPluginRegistry`, `PluginCatalog`, `PluginAssemblyLoader`, or
    `PluginLoadContext`.
-   No adapter or compatibility layer for the legacy contract exists.

## PE-02.02 --- Implement strict Manifest discovery and Plugin catalog validation

**Type:** Feature / Refactor · **Priority:** P0

### Scope

-   Validate Manifest and capability descriptors during discovery.
-   Reject duplicate Plugin and Capability IDs.
-   Report constructor/initialization/load failures rather than silently
    swallowing them.
-   Define deterministic discovery behavior based on the public Manifest.
-   Separate discovery/availability from persisted Control Plane
    registration state.
-   Remove the legacy `PluginCatalog`, `PluginAssemblyLoader`,
    `PluginLoadContext`, and `PluginsOptions` production path.
-   Do not treat the current top-level DLL scan as a complete package
    manager.

### Acceptance criteria

-   Invalid Plugins are not silently registered.
-   Duplicate identifiers produce actionable diagnostics.
-   Catalog output is deterministic.
-   Discovery status is visible to application services.
-   Legacy loader/catalog types have no production references.
-   Tests cover malformed manifests, load errors, duplicates, and
    unavailable dependencies.

## PE-02.03 --- Implement JSON Schema-based Plugin configuration validation

**Type:** Feature · **Priority:** P0

### Scope

-   Select and document a supported JSON Schema dialect/library.
-   Validate Plugin defaults, Plugin-wide configuration, and
    per-resource overrides.
-   Return structured field/path errors.
-   Validate schema itself.
-   Ensure schema and parser/implementation do not disagree.
-   Define behavior for unknown properties.

### Acceptance criteria

-   Invalid JSON and schema violations are rejected before Snapshot
    creation.
-   Validation errors identify Plugin, Capability, and configuration
    path.
-   Default configuration is validated.
-   Tests cover valid, invalid, missing, extra, and wrong-type
    properties.

## PE-02.04 --- Design extensible Configuration Contribution model

**Type:** Feature / Architecture · **Priority:** P0

**Status:** Updated by PE-00.03 (2026-12-05) with Ocelot `20.0.0`
configuration-generation blockers; implementation pending.

**Depends on:** PE-00.03.

### Scope

-   Replace the current single `RateLimitOptions` contribution slot with
    an extensible contribution model.
-   Define supported targets (Route, Service, Gateway/Global) only where
    verified and required.
-   Keep generated Ocelot JSON valid for the verified Ocelot 20.x
    target.
-   Define how Configuration Plugins contribute standard Ocelot
    settings.
-   Keep BitWrite-only Runtime extension configuration separate.
-   Align `OcelotVersionCatalog`, installation-wide Settings/version
    selection, and the `ConfigurationBuilder` baseline so the Control
    Plane can select and emit `20.0.0` configuration.
-   Emit `AuthenticationOptions.AuthenticationProviderKey` and a flat
    `RouteClaimsRequirement` dictionary; ensure the published Snapshot
    content carries authorization data.
-   Emit Ocelot duration formats for rate limits (`1s`, `1m`, `1h`,
    `1d`) and convert QoS timeout seconds to Ocelot milliseconds.
-   Treat `DownstreamHttpVersionPolicy` and
    `HttpHandlerOptions.PooledConnectionLifetime` as unsupported for the
    initial `20.0.0` target: stop emitting them or reject them
    explicitly. Do not claim they are effective.

### Acceptance criteria

-   More than one independent Configuration Plugin can contribute
    supported settings.
-   Contribution model does not require adding a new hard-coded property
    for every Plugin.
-   Unsupported targets are rejected.
-   Output is valid and canonical Ocelot 20.x JSON for the verified
    target.
-   Tests cover each supported contribution target.
-   `20.0.0` can be selected and emitted by the Control Plane.
-   A generated protected route rejects an unauthenticated request and
    accepts a valid authenticated request; claim requirements are
    enforced. Both success and failure cases are tested through the
    generated/published artifact path.
-   A generated rate-limited route starts successfully and enforces the
    configured limit; invalid period values remain rejected.
-   A generated QoS timeout is proven with a delayed downstream; the
    configured timeout is not shortened by a unit mismatch.
-   Unsupported properties are not silently emitted as effective
    configuration; the chosen behavior (omit or reject) is tested.
-   A successful configuration load is not accepted as evidence of
    authentication, rate-limit, or QoS behavior.

## PE-02.05 --- Define deterministic contribution merge and conflict policy

**Type:** Feature · **Priority:** P0

### Scope

-   Define precedence between native Route configuration, Plugin
    defaults, Plugin-wide configuration, and resource overrides.
-   Define conflicts when multiple Plugins write the same Ocelot field.
-   Define deterministic execution order.
-   Prevent accidental overwrite based on discovery order.
-   Emit conflict diagnostics.

### Acceptance criteria

-   Same inputs always produce the same output.
-   Conflicting contributions are handled by explicit rules.
-   Conflicts cannot be silently overwritten.
-   Precedence is documented and tested.

## PE-02.06 --- Enforce required/optional Capability binding resolution

**Type:** Bug / Feature · **Priority:** P0

### Context

Current configuration generation may silently skip a Plugin that is
missing, disabled, or absent from the in-memory catalog. The current
binding model is also plugin-ID based, while the target model binds
capabilities.

### Scope

-   Replace plugin-ID-based bindings with capability bindings.
-   Validate every Route/Service/Gateway binding against
    installed/available Plugin and Capability state.
-   Add required/optional semantics.
-   Reject missing or disabled required capabilities.
-   Allow optional omissions only when explicitly declared and surfaced
    as warnings.
-   Ensure API mapping cannot create an invalid binding unnoticed.

### Acceptance criteria

-   Required missing/disabled Capability causes validation failure.
-   Optional missing Capability produces an explicit warning.
-   No required configuration contribution is silently omitted.
-   No production path depends on legacy plugin-ID bindings.
-   Tests cover missing, disabled, unknown, and optional capability
    bindings.

## PE-02.07 --- Replace Rate Limiting sample with a contract-compliant Configuration Plugin

**Type:** Refactor / Testing · **Priority:** P1

### Scope

-   Rewrite the sample directly against public SDK contracts; do not
    carry the legacy implementation forward.
-   Resolve mismatch between advertised schema and fields actually
    consumed.
-   Decide whether current sample is Configuration-only (native Ocelot
    Rate Limiting) or also needs a Runtime capability for Consumer-aware
    behavior.
-   Do not claim Consumer-aware partitioning until Runtime support
    exists.
-   Remove the legacy sample project and its Domain reference, or replace
    it in place with a public-SDK sample.
-   Add sample documentation.

### Acceptance criteria

-   Sample references only public Plugin SDK packages.
-   No `IOcelotPlugin`, Domain, or legacy sample code remains.
-   Every schema field is implemented or removed.
-   Valid sample configuration generates expected Ocelot 20.x JSON for
    the verified target.
-   The sample emits Ocelot duration formats (`1s`, `1m`, `1h`, `1d`),
    not names such as `Minute`.
-   A generated sample route starts successfully in Ocelot `20.0.0` and
    enforces the configured request limit.
-   Invalid settings produce validation errors.
-   Sample category/capabilities accurately describe delivered behavior.

## PE-02.08 --- Final Legacy Cleanup & Architecture Enforcement

**Type:** Refactor / Architecture Enforcement · **Priority:** P0

**Depends on:** PE-02.01, PE-02.02, PE-02.06, PE-02.07, PE-03.07,
PE-05.01, PE-05.03, PE-05.04, PE-05.05, PE-05.06, PE-05.07, PE-05.08,
PE-06.01, PE-06.02, PE-06.03, PE-06.05, PE-06.07.

### Scope

-   Perform a final repository-wide review for any legacy Plugin
    architecture residue that remains after the owner issues are
    complete.
-   Remove only leftover references or implementation that the owner
    issues did not remove. Do not reimplement, replace, or re-specify
    work owned by those issues.
-   Verify that no unintended dependency remains on legacy Plugin
    contracts, models, loader, catalog, API, DTOs, Dashboard,
    persistence, Snapshot/Publication, or samples.
-   Add or complete architecture tests that fail if legacy Plugin
    contracts, models, registrations, loader/catalog, API/DTO fields,
    Dashboard states, persistence records, sample code, or compatibility
    shims return.
-   Review final implementation against the Blueprint and the
    direct-replacement policy, and record the evidence.
-   If an owner issue is incomplete, block this issue and report the gap
    to that owner instead of taking over its scope.

### Out of scope

-   Replacing the legacy Configuration Plugin pipeline (PE-02.01).
-   Replacing legacy discovery, loader, or catalog behavior (PE-02.02).
-   Rewriting the Rate Limiting sample (PE-02.07).
-   Implementing Plugin-aware Snapshot or Publication behavior
    (PE-05.x).
-   Replacing Plugin Domain/Persistence, API/commands, Dashboard catalog,
    Route Wizard binding, or Plugin records/bindings (PE-06.x).
-   Redesigning the approved architecture or adding new capabilities.
-   Adding backward compatibility, an adapter, or a compatibility layer.

### Acceptance criteria

-   Every dependency issue listed above is complete before this issue
    starts.
-   A repository-wide review finds no unintended legacy Plugin reference
    in production, tests, samples, Dashboard, API/DTOs, persistence,
    Snapshot/Publication, or public packages.
-   No adapter, compatibility layer, shim, or legacy data conversion
    exists.
-   Snapshot and Publication remain Plugin-aware and use only the new
    Plugin model and contracts.
-   Architecture tests enforce the absence of legacy Plugin artifacts
    and prevent them from returning.
-   The final build and relevant test suites pass.
-   The final compliance review against the Blueprint is recorded; any
    remaining owner-scoped work is reported back to its owning issue,
    not absorbed into PE-02.08.

------------------------------------------------------------------------

# EPIC PE-EPIC-03 --- In-Process Gateway Runtime & Ocelot Integration

**Goal:** Allow third-party Runtime Plugins to execute inside
customer-owned Ocelot Gateway processes through compile-time NuGet
registration and supported Ocelot 20.x extension points.

**Depends on:** PE-EPIC-00 and PE-EPIC-01. PE-00.03 must be completed
first.

**Status (2026-12-07):** PE-03.01 (#785), PE-03.02 (#786, PR #838),
PE-03.03 (#787, PR #839, commit `149c930`), and PE-03.04 (#788, PR
#840, commit `1e610e6`) are completed; PE-03.05–PE-03.07 remain open.

## PE-03.01 --- Create Gateway Runtime Abstractions package

**Status:** Completed (issue #785; verified 2026-12-04). `BitWrite.OcelotConsole.Gateway.Abstractions` packs as `1.0.0-preview.1` with only a `Plugin.Abstractions` dependency; 69 contract/boundary tests pass and the package contains XML documentation. ADR-0002 remains Proposed; PE-03.02 and PE-03.03 have since been completed (PR #838, PR #839).

**Type:** Feature · **Priority:** P0

### Scope

-   Implement the approved Runtime Plugin contracts.
-   Define Gateway identity/environment/configuration abstractions.
-   Define lifecycle, diagnostics, and capability metadata.
-   Define controlled service registration context.
-   Keep contracts independent of Control Plane internals.

### Acceptance criteria

-   Package builds independently.
-   Public types do not reference Control Plane
    Domain/Application/Infrastructure.
-   XML docs define lifecycle and lifetimes.
-   A minimal Runtime Plugin can compile using only public packages.

## PE-03.02 --- Create Ocelot 20.x Gateway Integration package

**Type:** Feature · **Priority:** P0

**Status:** Completed (issue #786; PR #838, merge commit `edc5ab6`,
2026-12-06). `BitWrite.OcelotConsole.Gateway.Ocelot` delivers
`AddBitWriteGateway` with explicit-`IConfiguration` Ocelot `20.0.0`
integration and startup validation of unsupported properties; the
Gateway node now references Ocelot `20.0.0` and the `Gateway.Ocelot`
project. Prerequisites from PE-00.03 are recorded in
`documents/pe-00.03-ocelot-20.0.0-verification-report.md`. Evidence is
limited to `20.0.0`.

**Depends on:** PE-EPIC-00, PE-EPIC-01, PE-00.03, PE-02.04. PE-03.06
depends on this task for custom authentication/authorization registration and
its request-level proofs.

### Scope

-   Implement a version-specific adapter for the verified Ocelot 20.x
    target, starting with minimum `20.0.0`.
-   Use only the surface verified against the exact `20.0.0` package and
    source. Do not infer compatibility with other `20.x` releases.
-   Provide supported integration/registration API for customer Gateway
    projects.
-   Preserve customer ownership of Program.cs, DI, and middleware
    pipeline.
-   Keep Ocelot-specific types isolated from generic Runtime
    abstractions where possible.
-   Use the single `Gateway.Ocelot` package. Do not create
    `Gateway.Ocelot.V20`/`Gateway.Ocelot.V25` package families or a
    general version-adapter framework.
-   Use explicit `IConfiguration` with `services.AddOcelot(config)`. Do
    not use `ConfigurationBuilder.AddOcelot(folder, env)` or resolve
    files from the current working directory.
-   Validate unsupported Ocelot 20.0.0 configuration properties at
    startup. Ocelot silently ignores these by default.
-   Treat `DownstreamHttpVersionPolicy` and
    `HttpHandlerOptions.PooledConnectionLifetime` as unsupported for the
    initial `20.0.0` target.

### Acceptance criteria

-   A sample customer Gateway can integrate BitWrite without replacing
    its host.
-   Integration is verified against the exact supported Ocelot 20.x
    package, starting with `20.0.0`.
-   Unsupported Ocelot versions fail with clear compatibility
    diagnostics.
-   Only tested Ocelot `20.x` releases are accepted; `18.x` and `19.x`
    are unsupported, and `21.x+` remains future scope and is not
    advertised or tested as supported.
-   Integration tests verify actual startup and request flow.
-   Integration tests use generated/published configuration, not only
    hand-written Ocelot JSON.
-   Base Gateway startup succeeds with generated Ocelot configuration;
    HTTP request flow through the gateway is verified. A successful
    configuration load alone is not accepted.
-   A rate-limited route starts and enforces the limit; an invalid period
    fails startup validation.
-   A QoS timeout is verified with a delayed downstream; the configured
    timeout is not shortened by a unit mismatch.
-   Unsupported properties are rejected or documented as unsupported and
    are not claimed as effective.
-   The Target Framework risk is recorded; no TFM or package change is
    made without the release-policy decision.

## PE-03.03 --- Implement compile-time Runtime Plugin registration and catalog

**Type:** Feature · **Priority:** P0

**Status:** Completed (issue #787; PR #839, merge commit `149c930`,
2026-12-06). Evidence: Gateway.Abstractions.Tests 91 passed,
Gateway.Ocelot.Tests 31 passed, Plugin.Abstractions.Tests 197 passed;
full suite 1,525 passed with 9 known baseline failures
(`FreshInstallWalkthroughTests`).

### Scope

-   Register Runtime Plugin implementations through DI/explicit
    compile-time registration.
-   Build a deterministic Runtime Plugin/Capability catalog.
-   Validate duplicate IDs, versions, dependencies, and registrations.
-   Do not load arbitrary Plugin DLLs dynamically.
-   Define how package metadata/digests are exposed to inventory.

### Acceptance criteria

-   A NuGet-referenced Runtime Plugin is discovered through explicit
    registration.
-   No runtime DLL directory scanning is required.
-   Duplicate and invalid registrations fail clearly.
-   Runtime catalog is deterministic and testable.

### Implemented contracts and behavior (delivered by PR #839)

-   `AddBitWritePlugin<TPlugin>()`
    (`BitWrite.OcelotConsole.Gateway.Ocelot`,
    `RuntimePluginServiceCollectionExtensions`) registers a Runtime
    Plugin implementation explicitly through DI
    (`AddSingleton<IRuntimePlugin, TPlugin>()`). It installs the shared
    `IRuntimePluginCatalog` factory idempotently, so any ordering
    relative to `AddBitWriteGateway` is safe; the catalog singleton is
    resolved after registrations complete.
-   `IRuntimePluginCatalog` (Gateway.Abstractions) exposes read-only
    `Manifests`, `TryGetManifest`, and `TryGetCapability`; the
    `RuntimePluginCatalog` implementation adds `Packages` and
    `TryGetPackage`.
-   Deterministic ordering: manifests and packages are ordered by
    Plugin ID (ordinal); capability lookups key on Capability ID;
    registration order does not affect results.
-   Validation at catalog construction: manifest metadata via
    `PluginManifestValidator`, capability composition via
    `CapabilityDependencyValidator`, duplicate Plugin IDs, cross-plugin
    Capability ID uniqueness, manifest/implementation capability
    matching, and required plugin dependency availability with SemVer
    minimum-version checks. Failures throw
    `RuntimePluginRegistrationException` carrying every
    `PluginDiagnostic` (six additive codes in `PluginDiagnosticCodes`:
    `plugin.id.duplicate`, `plugin.runtime.registration.invalid`,
    `plugin.manifest.dependency.missing`,
    `plugin.manifest.dependency.version.mismatch`,
    `plugin.runtime.capability.undeclared`,
    `plugin.runtime.capability.implementation.missing`).
-   `RuntimePluginPackageInfo` is an immutable projection of the
    author-declared `PackageId` and `PackageDigest` copied from the
    Manifest at catalog construction. It performs no signature,
    authenticity, or integrity verification; it carries declared
    package metadata toward PE-03.07 inventory reporting.
-   Manifests are deep-snapshotted at catalog construction and copied on
    read, so later mutation of plugin-owned manifest instances cannot
    change catalog views.
-   No DLL directory scanning or assembly discovery anywhere in the
    registration path; discovery is the explicit compile-time
    registrations only.

## PE-03.04 --- Implement Gateway Extension Context and Plugin lifecycle

**Type:** Feature · **Priority:** P0

**Status:** Completed (issue #788; PR #840, merge commit `1e610e6`,
2026-12-07). Evidence: Gateway.Abstractions.Tests 121 passed,
Gateway.Ocelot.Tests 44 passed, Plugin.Abstractions.Tests 197 passed;
full suite 1,568 passed with 9 known baseline failures
(`FreshInstallWalkthroughTests`).

### Scope

-   Provide controlled extension context.
-   Support service registration and startup/shutdown hooks.
-   Define singleton/scoped/transient lifetimes.
-   Pass cancellation and application lifetime.
-   Expose diagnostics without leaking internal infrastructure or
    secrets.

### Acceptance criteria

-   Plugin lifecycle executes in documented order.
-   Cancellation and shutdown are honored.
-   DI lifetimes behave correctly.
-   Plugin exceptions produce structured diagnostics.
-   Internal secrets/connections are not exposed by default.

### Implemented contracts and behavior (delivered by PR #840)

-   Three-phase Runtime Plugin lifecycle (`RuntimePluginLifecycle`,
    Gateway.Abstractions): `ConfigureAsync` runs every registered
    Gateway Runtime Capability's registration hook; `StartAsync` runs
    Capabilities implementing `IRuntimeLifecycle`; `StopAsync` stops
    started Capabilities in reverse activation order.
-   Deterministic ordering: manifests by ordinal Plugin ID, Capabilities
    topologically ordered (Kahn's algorithm) by declared
    `CapabilityOrdering` (`After`/`Before`) and required (non-optional)
    Plugin dependencies, with ordinal Capability ID tie-breaks; ordering
    cycles are rejected with a `CapabilityCompositionCycle` diagnostic.
-   Reverse-order rollback on startup failure: already-started
    Capabilities are stopped (with `CancellationToken.None`) before the
    aggregated `RuntimePluginRegistrationException` is thrown; the
    lifecycle then enters a terminal state.
-   Lifecycle state management and idempotency: repeated Configure,
    Start, and Stop calls are documented no-ops; a failed or stopped
    lifecycle rejects further phase calls with `InvalidOperationException`;
    Stop before Start is a genuine no-op that does not prevent a later
    Start.
-   Structured lifecycle diagnostics: five additive
    `PluginDiagnosticCodes` (`plugin.runtime.service.duplicate`,
    `plugin.runtime.service.invalid`, `plugin.lifecycle.configure.failed`,
    `plugin.lifecycle.start.failed`, `plugin.lifecycle.stop.failed`);
    plugin exception messages are reported as type + message only (no
    stack traces) and aggregated into
    `RuntimePluginRegistrationException`.
-   Thread-safe Runtime registries: `RuntimeServiceRegistry` (rejects
    duplicate service types with structured diagnostics),
    `RuntimeExtensionRegistry` (buffers extension registrations; duplicate
    detection/ordering/Route selection remain the composition phase,
    PE-03.05), and `RuntimeDiagnostics` (lock-guarded snapshot reads).
-   `IHostedService` integration: `RuntimePluginLifecycleHost`
    (Gateway.Ocelot) runs Configure+Start on host startup and Stop on
    graceful shutdown; `TryAddRuntimePluginLifecycle` installs all
    lifecycle services idempotently from both `AddBitWriteGateway` and
    `AddBitWritePlugin`.
-   Controlled contexts and lifetimes:
    `RuntimeCapabilityRegistrationContext`/`RuntimeLifecycleContext`
    expose only the controlled registries, catalog, configuration, and
    Gateway identity; `RuntimeServiceRegistryHostExtensions.ApplyTo`
    translates accepted descriptors to host registrations with
    Singleton/Scoped/Transient lifetimes, instance, and factory shapes.

**Delivered vs. planned:** the above is PE-03.04 scope only. Middleware
pipeline composition — consuming `RuntimeExtensionRegistry` entries to
build the Ocelot pipeline with deterministic stage placement, conflict
detection, and startup validation — remains PE-03.05 (#789) and is not
part of this implementation.

## PE-03.05 --- Implement supported middleware pipeline composition

**Type:** Feature · **Priority:** P0

### Scope

-   Implement only verified Ocelot 20.x pipeline extension points.
-   Define explicit placement and ordering.
-   Prevent arbitrary injection into unsupported/private pipeline
    stages.
-   Ensure integration does not accidentally bypass Ocelot behavior.
-   Add startup validation for invalid pipeline composition.

### Acceptance criteria

-   A Runtime Plugin middleware executes at its declared supported
    stage.
-   Ordering is deterministic.
-   Invalid/unsupported stage declarations fail at startup.
-   Integration tests verify request behavior and Ocelot pipeline
    continuity.

## PE-03.06 --- Implement Authentication, Authorization and DelegatingHandler extension registration

**Type:** Feature · **Priority:** P1

**Status:** Completed / Merged (PR #842, 2026-12-07).

**Depends on:** PE-00.03, PE-03.02, PE-02.04.

### Scope

-   Define supported Authentication scheme/handler registration.
-   Define supported Authorization integration points.
-   Define Ocelot DelegatingHandler registration and route/global
    selection.
-   Define duplicate scheme/handler names and ordering conflicts.
-   Keep standard JWT/Ocelot configuration use cases from requiring
    unnecessary custom Plugins.
-   Ensure generated/published route configuration carries a valid
    `AuthenticationProviderKey` and a flat `RouteClaimsRequirement`
    dictionary.
-   Add request-level tests for both successful and unsuccessful
    authentication/authorization. A configuration that merely loads is
    not sufficient.

### Acceptance criteria

-   Sample Authentication Runtime capability can be registered and
    tested.
-   DelegatingHandler can be selected deterministically for intended
    routes.
-   Conflicts produce actionable errors.
-   Ocelot 20.x integration tests cover supported paths.
-   Documentation distinguishes native configuration from custom Runtime
    behavior.
-   Protected routes reject requests without valid authentication.
-   Valid authenticated requests are accepted.
-   Claim requirements are enforced correctly; a valid identity with the
    wrong claim is rejected.
-   Tests prove both successful and unsuccessful authorization scenarios
    through the generated/published configuration path.
-   A successful configuration load alone is not accepted as evidence
    that authentication or authorization is enforced.

## PE-03.07 --- Implement Runtime inventory and Gateway capability reporting

**Type:** Feature · **Priority:** P0

**Status:** Completed — Stages 1–7 implemented and verified (2026-12-07).
Existing Gateway registration and heartbeat wire behavior remains
compatible through additive, versioned fields. No compatibility or
migration is provided for the legacy Plugin inventory data model.

**Depends on:** PE-00.03, PE-03.02, PE-03.03, PE-03.04, PE-03.05, PE-03.06.

### Scope

-   Extend Gateway heartbeat/reporting to include installed Plugin
    packages, capabilities, versions and digest where available.
-   Report compatibility and initialization status without blocking
    Gateway startup.
-   Keep actual deployment state sourced from Gateway reports. Installed
    is Unknown unless the host supplies an authoritative installation fact.
-   Replace the obsolete RuntimeInstance.Capabilities Gateway inventory
    chain; no legacy Plugin inventory compatibility or adapter.

### Acceptance criteria

-   Control Plane can query inventory per Gateway.
-   Inventory distinguishes Installed, Registered, Initialized,
    InitializationFailed, MissingImplementation, Health and
    Compatibility as independent dimensions.
-   Missing/failed capability is visible from authoritative diagnostics;
    absence from a partial report is never Missing or Uninstalled.
-   One active Runtime Session per registration under a server-side lease;
    acquisition cannot replace a valid lease; every new startup obtains a
    distinct SessionId and fencing token; stale-session reports are rejected.
-   An explicit per-registration ProtocolMode distinguishes Legacy from
    SessionAware. Existing and newly created registrations begin in Legacy
    mode; the first successful Session acquisition changes the registration
    to SessionAware. ProtocolMode is monotonic for an existing registration:
    credential rotation and revocation invalidate the active Session but
    MUST NOT revert the registration to Legacy. A SessionAware registration
    cannot accept legacy heartbeats merely because its Session or credential
    was revoked; returning to Legacy requires deletion and recreation of the
    Gateway registration. Legacy heartbeats are rejected in SessionAware
    mode without changing status, heartbeat timestamp, lease or inventory.
-   Bootstrap secret is generated by the deployment owner with at least
    32 cryptographically random bytes (Base64URL); the CP stores only an
    HMAC-SHA256 fingerprint with a server-held pepper. Rotation and
    revocation atomically invalidate the active session.
-   Session-level rejection changes no Gateway state. A valid session with
    duplicate/out-of-order or structurally invalid inventory still yields
    an accepted heartbeat and lease renewal; inventory state changes only
    for accepted reports, and rejected attempts are recorded.
-   Last-complete inventory is preserved across Partial/Failed reports.
-   Existing Gateway registration/heartbeat payloads remain accepted in
    Legacy mode; legacy Plugin inventory fields have no production refs.

### Implementation stages

1.  **Lifecycle snapshot and inventory foundation** — Gateway.Abstractions.
    Read-only per-Capability lifecycle snapshot with NotApplicable for
    capabilities without IRuntimeLifecycle; expose package metadata through
    the catalog abstraction; immutable inventory contracts with independent
    state dimensions. Complete when facts are readable through DI and unit
    tests pass.
2.  **Gateway inventory collection** — Gateway.Ocelot and nodes. Collect
    Registered facts; Installed=Unknown; evaluate supported compatibility
    dimensions; on-demand bounded health after initialization; correlate
    diagnostics; Complete/Partial/Failed outcome; client nonce generation.
    Depends on stage 1. Complete when a real catalog produces a truthful
    snapshot and collection failures remain observable.
3.  **Session/lease persistence, protocol mode and versioned heartbeat** —
    Gateway hash fields including ProtocolMode; atomic acquisition,
    rotation, revocation and nonce Lua; bootstrap-secret registration and
    revocation endpoints under perm:gateways.manage; session acquisition
    endpoint with X-Gateway-Bootstrap-Secret; additive heartbeat DTOs in
    Api, three nodes and SDK. Heartbeat is the only lease renewal; no
    separate renew or Gateway takeover endpoint. A registration enters
    SessionAware mode on first successful acquisition; rotation and
    revocation invalidate the session without reverting the mode. Depends
    on stages 1-2. Complete when real-Redis tests prove one active lease,
    409 for acquisition during a valid lease, Legacy and SessionAware
    heartbeat behavior, and credential rotation/revocation invalidation.
4.  **Control Plane inventory persistence and fencing** — Application,
    Domain, Infrastructure. Atomic Redis transaction with independent
    session/protocol validation and inventory acceptance; sequence and
    ReportId; last-complete, last-accepted and last-attempt storage.
    Depends on stage 3. Complete when the three-outcome acceptance matrix
    is verified and state survives Control Plane restart.
5.  **Runtime inventory query API** — Api, Application, SDK, dashboard.
    Extend per-Gateway runtime detail and list summary with collection
    outcome, timestamps, freshness and ProtocolMode. Depends on stage 4.
    Complete when last-known-good data is never presented as fresh.
6.  **Limited legacy replacement** — Domain, Application, Api, Runtime,
    tests, dashboard. Remove RuntimeInstance.Capabilities and its verified
    obsolete chain only. Depends on stage 5. Complete when no production
    references remain and Plugin management, route capability binding and
    Snapshot/Publication contributions are unchanged.
7.  **End-to-end and regression verification** — all affected test
    projects. Real Gateway registration/session/heartbeat, Legacy-to-
    SessionAware transition with mixed-version nodes, credential rotation
    and revocation, nonce concurrency, health outcomes, restart/crash/
    delayed acquisition, persistence and query APIs. Depends on stages
    1-6. Complete when every acceptance criterion has passing test evidence.

### First-release limitations

-   Restart while the previous lease is valid waits for lease expiry
    (bounded, two minutes); no Gateway-accessible takeover.
-   A first acquisition request arriving after lease expiry cannot be
    ordered against newer process starts; reports from previous sessions
    remain fenced, so no stale report can overwrite current state.
-   An old node sharing a registration already in SessionAware mode is an
    unsupported mixed state; deploy new nodes before activating sessions.
-   Redis Cluster is not supported by the atomic protocol in this release.
-   Bootstrap secret and SessionId/SessionToken are per-Gateway/per-session
    bearer credentials, not per-process identities.

### Explicit exclusions

-   No legacy Plugin adapter, compatibility layer or inventory migration.
-   No assembly/filesystem scanning, package-feed access or dynamic Plugin
    discovery.
-   No periodic health polling, new health status values, separate renew
    endpoint, Gateway takeover endpoint or Gateway IAM redesign.
-   No changes to Plugin management, route capability binding,
    Snapshot/Publication contributions, ADR-0002 status, or unrelated
    backlog entries.

### Completion record

Stages 1–7 are complete. The implementation covers the read-only lifecycle
snapshot and inventory contracts; Gateway-side inventory collection with
on-demand bounded health; server-side lease, nonce, protocol-mode and
bootstrap-secret handling; additive session-aware heartbeat reporting;
atomic Redis inventory acceptance; per-Gateway query APIs, SDK models and
dashboard visibility; and removal of the obsolete RuntimeInstance.Capabilities
chain.

Final verification (2026-12-07):

-   Full solution build: 0 errors.
-   Full .NET test suite: every project passed. API.Tests reported 186
    passed and 9 failed; all nine are the known pre-existing
    FreshInstallWalkthroughTests baseline. No other failures.
-   Dashboard suite: 505 tests passed across 35 files. Production build
    succeeded; lint passed with pre-existing warnings only.
-   `dotnet format --verify-no-changes` and `git diff --check`: clean.

Known limitations are those listed above: bounded restart delay for a
valid lease, no Gateway takeover, delayed-first-acquisition ordering not
guaranteed after lease expiry, unsupported mixed-version nodes on a
SessionAware registration, Redis Cluster out of scope, and per-Gateway
bearer credentials rather than per-process identities. No follow-up work is
required for PE-03.07 acceptance.

------------------------------------------------------------------------

# EPIC PE-EPIC-04 --- Hybrid Plugins, Capability Dependencies & Shared Request Context

**Goal:** Prove that independent Plugin capabilities can cooperate
through public contracts, without direct implementation coupling.

**Depends on:** PE-01.03, PE-01.06, PE-03.01, PE-03.03, PE-03.05.

## PE-04.01 --- Implement capability dependency graph and deterministic composition

**Type:** Feature / Testing · **Priority:** P1

### Scope

-   Resolve required/optional capability dependencies.
-   Resolve provider/consumer relationships.
-   Apply before/after ordering constraints.
-   Detect cycles, missing providers, and version conflicts.
-   Produce a diagnostic composition plan.

### Acceptance criteria

-   Composition order is deterministic.
-   Missing required providers fail startup or validation as
    appropriate.
-   Cycles include a useful dependency path.
-   Optional dependencies are handled according to declared policy.
-   Unit and integration tests cover dependency graphs.

## PE-04.02 --- Define request-scoped shared context/feature contracts

**Type:** Feature · **Priority:** P1

### Scope

-   Define typed request-scoped context/feature mechanism.
-   Ensure one capability can publish data and another can consume it.
-   Define immutability and lifecycle.
-   Prevent cross-request leakage.
-   Define stable identifiers/versioning for shared context contracts.

### Acceptance criteria

-   Context is isolated per HTTP request.
-   Published data is strongly typed and versioned.
-   Consumers can declare required context dependencies.
-   No static mutable shared state is used.
-   Concurrency and isolation tests pass.

## PE-04.03 --- Implement Consumer Resolution Runtime Plugin sample

**Type:** Feature / Sample · **Priority:** P1

### Scope

-   Implement a Runtime capability that extracts and validates Consumer
    identity from explicitly configured request claims/headers/token
    sources.
-   Publish a typed Consumer context for downstream Runtime
    capabilities.
-   Define invalid/missing identity behavior.
-   Avoid embedding Rate Limiting logic in Consumer resolution.

### Acceptance criteria

-   Consumer capability can run in sample Gateway.
-   Valid identity produces typed request context.
-   Invalid/missing identity follows explicit policy.
-   No request context leaks between concurrent requests.
-   Sample uses public Runtime SDK only.

## PE-04.04 --- Implement Rate Limiting Runtime capability consuming Consumer context

**Type:** Feature / Sample · **Priority:** P1

### Scope

-   Implement custom Consumer-aware partitioning/policy as a separate
    capability.
-   Consume the public Consumer context contract.
-   Do not parse JWT/header identity itself.
-   Define behavior when Consumer context is unavailable.
-   Keep native Ocelot Rate Limiting path distinct where it is
    sufficient.

### Acceptance criteria

-   Rate Limiting capability consumes Consumer context through public
    contract.
-   It does not reference Consumer Plugin implementation.
-   Partitioning tests prove different Consumers are isolated.
-   Missing context behavior is explicit and tested.
-   Sample demonstrates independent capability composition.

## PE-04.05 --- Add complete Hybrid and multi-capability Plugin sample

**Type:** Sample / Documentation · **Priority:** P1

### Scope

-   Provide at least one package exposing multiple capabilities across
    Control Plane and Gateway Runtime.
-   Demonstrate Configuration-only, Runtime-only, and Hybrid authoring
    patterns.
-   Demonstrate capability dependencies without direct Plugin
    implementation references.

### Acceptance criteria

-   Sample builds independently.
-   Multiple capabilities are discovered and validated.
-   Control Plane and Gateway Runtime use their respective contracts.
-   Developer guide explains the sample end-to-end.

------------------------------------------------------------------------

# EPIC PE-EPIC-05 --- Plugin-Aware Snapshot, Publication & Runtime Activation

**Goal:** Treat Ocelot configuration and Plugin Runtime requirements as
one immutable, verifiable release unit.

**Depends on:** PE-01.02, PE-01.03, PE-02.03, PE-02.06, PE-03.07. Some
design work may proceed earlier, but implementation must honor these
contracts.

## PE-05.01 --- Define immutable multi-artifact Snapshot format

**Type:** Architecture / Feature · **Priority:** P0

### Scope

Define a Snapshot containing: - Standard `ocelot.json`. -
`bitwrite.extensions.json` for Runtime extension configuration. -
`manifest.json` for Plugin/capability lock, compatibility, digests, and
artifact hashes.

Define format versioning, canonicalization, and serialization. No
backward compatibility with the legacy Snapshot content model is
required.

### Acceptance criteria

-   Artifact format is documented and versioned.
-   `ocelot.json` contains no BitWrite-only metadata.
-   Runtime configuration is separate.
-   Manifest locks exact Plugin/capability versions and compatibility
    data.
-   Format supports deterministic hashing.
-   No legacy Plugin-as-internal-configuration fields remain.

## PE-05.02 --- Introduce unified pending-change tracking for Plugin state

**Type:** Feature / Refactor · **Priority:** P0

### Context

Current Snapshot eligibility checks Route, Service, and Global
Configuration draft flags but does not account for Plugin-only changes.

### Scope

-   Track changes affecting Plugin
    registration/configuration/enablement/version/bindings.
-   Ensure Plugin-only changes make a Snapshot eligible.
-   Prefer a coherent revision/change-set model over unrelated ad hoc
    flags.
-   Ensure Snapshot captures a consistent revision.
-   Preserve pending changes after failed Snapshot creation.

### Acceptance criteria

-   Plugin-only configuration change can produce a Snapshot.
-   Plugin enable/disable and binding changes are captured.
-   Concurrent changes are not incorrectly marked captured.
-   Failed Snapshot leaves pending changes intact.
-   Tests cover all Plugin change categories.

## PE-05.03 --- Implement Plugin-aware Snapshot composition and lock generation

**Type:** Feature · **Priority:** P0

### Scope

-   Generate `bitwrite.extensions.json`.
-   Generate Plugin/capability lock metadata.
-   Record exact versions, capability versions, required/optional state,
    dependencies, compatibility, and digests.
-   Include effective configuration and secret references only.
-   Canonicalize and hash all artifact parts.

### Acceptance criteria

-   Snapshot includes all required artifacts.
-   Plugin versions are extracted from actual generated artifact, not
    assumed JSON fields.
-   Hash covers all artifact parts.
-   Snapshot is immutable and reproducible.
-   No raw secret appears in artifacts or logs.
-   Lock metadata is generated from the public Manifest/Capability
    model, not from legacy Plugin records or `PluginConfigurations`
    heuristics.
-   No legacy Plugin model is required to interpret the Snapshot.

## PE-05.04 --- Implement complete Plugin-aware Snapshot validation

**Type:** Feature / Testing · **Priority:** P0

**Status:** Updated by PE-00.03 (2026-12-05) with Ocelot `20.0.0`
compatibility checks; implementation pending.

**Depends on:** PE-00.03, PE-02.04.

### Scope

Validate:

-   Plugin and Capability references.
-   Enabled/available state.
-   Configuration schemas.
-   Required/optional semantics.
-   Dependency graph and cycles.
-   Supported scopes.
-   Ocelot 20.x output compatibility for the verified target.
-   Runtime extension configuration.
-   Compatibility and lock completeness.
-   The selected Ocelot version and the emitted configuration shape.
-   Authentication provider keys, flat claim requirements, rate-limit
    periods, QoS timeout units, and unsupported properties.
-   Publication content used by the Gateway, not only the in-memory
    builder output.

### Acceptance criteria

-   Invalid or incomplete Snapshot cannot be sealed.
-   Required capabilities cannot be silently omitted.
-   Diagnostics identify Plugin, Capability, and failing configuration
    path.
-   `PluginManifestValidator` and `CapabilityDependencyValidator` are
    invoked by the production validation path.
-   No legacy Plugin contract or legacy capability model is used for
    validation.
-   Tests cover missing, disabled, invalid, incompatible, and
    conflicting capabilities.
-   A Snapshot targeting Ocelot `20.0.0` is rejected when its generated
    configuration contains an unsupported property, an invalid rate-limit
    period, a non-millisecond QoS timeout, a missing authentication
    provider key, or a non-flat claim requirement.
-   Validation tests use the published Snapshot content path, not only
    builder output.
-   Unsupported Ocelot versions fail with clear diagnostics; no other
    `20.x` release is accepted without verification.

## PE-05.05 --- Implement Gateway artifact retrieval, verification and atomic activation

**Type:** Feature · **Priority:** P0

### Scope

-   Extend Gateway delivery to retrieve all artifacts for one Snapshot.
-   Verify artifact hashes and format versions.
-   Validate local Runtime inventory.
-   Validate extension configuration against installed capabilities.
-   Activate Ocelot and Runtime configuration as one consistent release.
-   Preserve last known-good state on failure.
-   Replace the legacy `Runtime/Adapters/RuntimeAdapter.cs` snapshot
    application path; do not retain a legacy Snapshot or Plugin
    compatibility path.

### Acceptance criteria

-   Gateway never activates a partial artifact set.
-   Hash mismatch prevents activation.
-   Missing required Runtime capability prevents activation.
-   Failed activation retains the previous active release.
-   Gateway reports active Snapshot and failure diagnostics.
-   Integration tests cover success and failure paths.
-   No legacy Plugin adapter, compatibility layer, or legacy Snapshot
    content interpretation is introduced.

## PE-05.06 --- Implement Publication preflight against target Gateway inventories

**Type:** Feature · **Priority:** P0

**Status:** Updated by PE-00.03 (2026-12-05) with Ocelot `20.0.0`
compatibility checks; implementation pending.

**Depends on:** PE-00.03, PE-02.04, PE-05.04.

### Scope

-   Query target Gateway inventory before publication.
-   Check Plugin/capability versions, package digests, Ocelot/.NET
    compatibility, and extension format.
-   Check the target Gateway's Ocelot version against the Snapshot's
    selected version; only verified releases are compatible.
-   Check the Target Framework/runtime policy for the Ocelot package
    asset in use.
-   Define behavior for multiple nodes with different inventories.
-   Reject required incompatibility or report an explicit partial
    outcome according to approved publication semantics.

### Acceptance criteria

-   Publication cannot report full success when a required target
    Gateway cannot activate.
-   Preflight results identify affected Gateway and missing/incompatible
    capability.
-   Multi-node inventory differences are tested.
-   Existing publication tests are rewritten for Plugin-aware behavior;
    no legacy Plugin compatibility path is retained.
-   A target Gateway running an unverified Ocelot version fails
    preflight with a clear diagnostic.
-   A Snapshot whose generated configuration contains unsupported
    properties or invalid authentication/rate-limit/QoS output is
    rejected before publication.
-   The Target Framework compatibility decision is surfaced in preflight
    or the release checklist; it is not silently assumed.

## PE-05.07 --- Make rollback restore exact Plugin lock and Runtime configuration

**Type:** Feature / Testing · **Priority:** P1

### Scope

-   Ensure old Snapshots retain exact Plugin configuration and lock.
-   Rollback republishes the immutable historical artifacts.
-   Do not resolve old configuration against the latest Plugin version.
-   Verify Gateway inventory before rollback activation.

### Acceptance criteria

-   Rollback restores exact historical Ocelot and extension
    configuration.
-   Plugin versions/digests match the historical lock.
-   Incompatible rollback is rejected with clear diagnostics.
-   Rollback never reinterprets historical artifacts through the legacy
    Plugin model.
-   Tests cover rollback after Plugin upgrade/configuration change.

## PE-05.08 --- Add Snapshot and Publication integration test matrix for Plugins

**Type:** Testing · **Priority:** P0

### Scope

Cover: - Plugin-only pending changes. - Runtime lock generation. -
Missing/incompatible Gateway capability. - Hash mismatch. - Atomic
activation. - Last known-good behavior. - Multi-node publication. -
Rollback. - Existing non-Plugin Snapshot/Publication regression.

### Acceptance criteria

-   Automated integration tests cover the above cases.
-   Existing Snapshot/Publication tests are rewritten for the new
    Plugin-aware architecture; no legacy Plugin compatibility test is
    retained.
-   Test results are recorded in CI.

------------------------------------------------------------------------

# EPIC PE-EPIC-06 --- Plugin Lifecycle, API & Dashboard Experience

**Goal:** Make Plugin registration, configuration, Gateway deployment,
and active Runtime status distinct and understandable to operators.

**Depends on:** PE-01, PE-02, PE-03. Runtime inventory and Snapshot
validation are prerequisites for full Gateway status UI.

## PE-06.01 --- Separate Control Plane registration from Gateway package deployment state

**Type:** Refactor · **Priority:** P1

### Scope

-   Replace the legacy Plugin Aggregate and Redis persistence with the
    new Plugin/Capability model.
-   Separate Manifest/metadata, Control Plane registration,
    configuration, Capability state, and Gateway-reported
    deployment/inventory.
-   Do not store assumed Gateway deployment state without Gateway
    evidence.
-   Remove `PluginCapability`, legacy `PluginScope`/`CapabilityScope`
    conflation, and legacy `IOcelotPlugin` metadata.
-   Define lifecycle transitions and invariants.

### Acceptance criteria

-   Domain model distinguishes Control Plane availability from Gateway
    deployment.
-   Redis model replacement is documented; no legacy data conversion is
    required.
-   State transitions are explicit and tested.
-   No legacy Plugin record model remains in production code.
-   Development Redis data may be cleared or replaced.

## PE-06.02 --- Correct Plugin management API lifecycle semantics

**Type:** Feature / Refactor · **Priority:** P1

### Scope

-   Redesign Install, Enable, Disable, Upgrade, Uninstall endpoints and
    commands around the new lifecycle.
-   Rename or redefine operations to reflect actual behavior.
-   Do not imply that Control Plane registration installs a NuGet
    package into Gateway.
-   Remove legacy API/DTO fields and command dependencies on
    `IPluginRegistry`/`IOcelotPlugin`.
-   Do not preserve legacy Plugin API compatibility.
-   Return explicit validation and lifecycle diagnostics.

### Acceptance criteria

-   API terminology matches actual behavior.
-   Upgrade cannot merely change a version string without reconciling
    actual metadata/state.
-   Uninstall semantics are explicit.
-   API tests cover lifecycle transitions and invalid transitions.
-   No API or command uses the legacy Plugin registry or contract.
-   Replacement notes are available; no deprecation compatibility layer
    is required.

## PE-06.03 --- Redesign Plugin catalog UI around Plugin and Capability state

**Type:** Feature · **Priority:** P1

### Scope

Display: - Plugin identity, publisher, version, documentation. - Plugin
categories and individual capabilities. - Host and compatibility. -
Dependencies. - Control Plane registration state. - Runtime
adoption/health per Gateway. - Validation and diagnostic status. -
Required by Draft/Published configuration indicators.

### Acceptance criteria

-   UI no longer uses one ambiguous Installed state.
-   Control Plane and Gateway states are visibly distinct.
-   Capability details are discoverable.
-   Missing/incompatible Runtime packages are clearly shown.
-   UI consumes actual API data rather than inferred local state.
-   Legacy "Installed Plugin" and plugin-ID capability assumptions are
    removed.

## PE-06.04 --- Implement schema-driven Plugin configuration editor

**Type:** Feature · **Priority:** P1

### Scope

-   Use validated Manifest schemas.
-   Generate forms where supported.
-   Keep advanced JSON editor fallback.
-   Show field-level validation.
-   Explain defaults and configuration precedence.
-   Support Plugin-wide and resource-level overrides only where
    declared.
-   Use secret references rather than raw secret values.

### Acceptance criteria

-   Invalid configuration cannot be saved as valid.
-   Schema validation feedback is visible.
-   Effective configuration can be previewed.
-   Unsupported schema constructs fall back safely.
-   Tests cover editor validation and serialization.

## PE-06.05 --- Update Route Wizard for capability binding and Runtime availability

**Type:** Feature · **Priority:** P1

### Scope

-   Show only capabilities applicable to Route scope.
-   Distinguish Configuration and Runtime effects.
-   Show required/optional state.
-   Show target Gateway availability.
-   Explain configuration inheritance and override precedence.
-   Prevent silent binding of unavailable capabilities.

### Acceptance criteria

-   Invalid capability binding is blocked or explicitly marked invalid.
-   Runtime availability is visible.
-   Configuration preview matches Snapshot builder output.
-   No legacy plugin-ID binding or compatibility state remains in the
    wizard.
-   Route Wizard tests cover missing and unsupported capabilities.

## PE-06.06 --- Add Gateway Plugin inventory and activation status views

**Type:** Feature · **Priority:** P1

### Scope

-   Show each Gateway's reported Plugin packages/capabilities.
-   Show installed, registered, initialized, healthy, and active
    distinctions.
-   Show active Snapshot version and failed activation diagnostics.
-   Link status to Publication history.

### Acceptance criteria

-   Status comes from Gateway reports.
-   Stale or missing heartbeat is visible.
-   Plugin activation failures are actionable.
-   Multi-node status is clear.

## PE-06.07 --- Replace existing Plugin records and Route bindings

**Type:** Refactor / Testing · **Priority:** P1

### Scope

-   Replace current Redis Plugin records and Route bindings with the new
    lifecycle/capability model.
-   Do not preserve legacy IDs, configuration, or bindings for
    compatibility.
-   Remove legacy `IOcelotPlugin` metadata and `PluginCapability` data
    from the model.
-   Clear or replace development Redis data where needed.
-   Document any manual reset required for development environments.

### Acceptance criteria

-   No legacy Plugin record or Route binding model remains.
-   No legacy data conversion or compatibility layer is required.
-   New tests use only the new lifecycle/capability model.
-   Legacy Plugin metadata is not accepted by the new API.
-   Development data reset procedure is documented.

------------------------------------------------------------------------

# EPIC PE-EPIC-07 --- Security, Compatibility, Documentation & Release Readiness

**Goal:** Make the ecosystem safe to operate and practical for
third-party developers to adopt.

**Depends on:** PE-01, PE-03, PE-04, PE-05, PE-06.

## PE-07.01 --- Define Plugin trust, signing and provenance policy

**Type:** Security / Architecture · **Priority:** P1

### Scope

-   Define trusted package feeds and publisher policy.
-   Define package digest verification.
-   Evaluate NuGet package signing and signature validation.
-   Record package provenance.
-   Define audit events for registration, deployment, and activation.
-   Document that in-process Plugins are trusted code and not sandboxed.

### Acceptance criteria

-   Threat model is documented.
-   Trust policy is explicit.
-   Package digest is verified where supported.
-   Untrusted package behavior is defined.
-   No claim is made that AssemblyLoadContext is a sandbox.

## PE-07.02 --- Add Plugin security boundaries and secret-reference policy

**Type:** Security · **Priority:** P1

### Scope

-   Review what the Plugin context exposes.
-   Prevent default access to Redis/database/signing credentials and
    internal infrastructure.
-   Define approved secret provider references.
-   Ensure secrets are not stored in Manifest, extension configuration,
    Snapshot, logs, or diagnostics.
-   Define request/runtime failure and cancellation policies.

### Acceptance criteria

-   Public Runtime context exposes only documented services.
-   Secret references are used instead of raw secrets.
-   Security tests verify redaction and isolation.
-   Threat model risks have mitigations or accepted-risk statements.

## PE-07.03 --- Implement structured Plugin diagnostics and audit trail

**Type:** Feature · **Priority:** P1

### Scope

-   Define stable error codes.
-   Include Plugin ID, package version, Capability ID, host, lifecycle
    stage, Snapshot, Gateway, and correlation ID as relevant.
-   Add audit records for lifecycle/configuration/publication events.
-   Avoid secret leakage and noisy duplicate logging.

### Acceptance criteria

-   Failures are diagnosable across Control Plane and Gateway.
-   Error codes are stable and documented.
-   Audit trail identifies who changed/published Plugin configuration.
-   Secret redaction tests pass.

## PE-07.04 --- Publish Plugin and Ocelot compatibility matrix

**Type:** Documentation / Architecture · **Priority:** P1

**Status:** Updated by PE-00.03 (2026-12-05); Ocelot `20.0.0` is the only
verified release. The Target Framework decision remains open.

**Depends on:** PE-00.03, PE-02.04, PE-03.02.

### Scope

-   Document compatibility dimensions.
-   Define support policy for .NET, Ocelot, BitWrite, SDK, Manifest, and
    Capability contract versions.
-   The first-release matrix contains .NET 10 and Ocelot `20.x` with
    minimum `20.0.0`, limited to releases verified by integration tests.
-   Record Ocelot `18.x`, `19.x`, and `21.x+` as unsupported/future
    scope as applicable. Do not define or implement a future-version
    adapter, per-major package family, or multi-version framework in
    this release.
-   Record Ocelot `20.0.0` as the only currently verified release. Do
    not generalize the `20.0.0` proof to other `20.x` releases.
-   Record the `net7.0` package asset versus `net10.0` runtime decision
    as an open compatibility and release-policy decision. Do not change
    Target Frameworks in this task.

### Acceptance criteria

-   Compatibility matrix is published.
-   Unsupported combinations fail clearly.
-   CI tests the declared supported matrix.
-   No unsupported Ocelot version is advertised as compatible.
-   The first-release matrix does not advertise or test Ocelot `18.x`,
    `19.x`, `21.x+`, or unverified `20.x` releases as supported.
-   The matrix states that only Ocelot `20.0.0` has been verified and
    lists the known configuration-generation limitations.
-   The Target Framework decision and its rationale are recorded; no TFM
    change is implied by the matrix update.

## PE-07.05 --- Write third-party Plugin developer documentation

**Type:** Documentation · **Priority:** P1

### Scope

Document: - Getting started. - Choosing Configuration, Runtime, or
Hybrid model. - Creating Manifest and capabilities. - Implementing
configuration schema and validation. - Implementing Gateway Runtime
capability. - NuGet packaging and publishing. - Integrating with
customer-owned Ocelot Gateway. - Testing, diagnostics, compatibility,
security, and versioning. - Snapshot/Publication lifecycle and operator
responsibilities.

### Acceptance criteria

-   An external .NET developer can follow the guide without access to
    internal BitWrite source.
-   All code samples compile.
-   Package names and APIs match released SDK.
-   Removal/replacement guide for the legacy Plugin contract is included;
    it must not present an adapter or compatibility path.

## PE-07.06 --- Provide complete sample Plugin projects

**Type:** Sample / Documentation · **Priority:** P1

### Scope

Provide independently buildable samples for: - Configuration-only. -
Runtime-only. - Hybrid. - Multiple capabilities. - Consumer provider and
Rate Limiting consumer. - Standard JWT configuration without unnecessary
custom Plugin code.

### Acceptance criteria

-   Samples reference only public packages.
-   Samples build in CI.
-   Each sample has README and configuration examples.
-   At least one sample runs in a customer-owned Ocelot Gateway.

## PE-07.07 --- Add end-to-end third-party Plugin adoption test

**Type:** Testing · **Priority:** P1

### Scope

Automate the external developer journey: 1. Build a Plugin package
outside internal product projects. 2. Add it to a sample customer
Gateway. 3. Register BitWrite integration. 4. Start Gateway and report
inventory. 5. Configure/bind Plugin in Control Plane. 6. Validate and
create Snapshot. 7. Publish and activate on Gateway. 8. Send a request
and prove Plugin execution. 9. Publish a configuration update. 10.
Reject an incompatible package/version. 11. Roll back and prove
historical behavior is restored.

### Acceptance criteria

-   Full journey runs in automated integration/e2e tests.
-   No internal project reference is used by the third-party sample.
-   Failure and rollback paths are tested.
-   CI provides a reproducible result.

## PE-07.08 --- Add CI quality gates and NuGet release workflow

**Type:** Build / Release · **Priority:** P1

### Scope

-   Build public SDK packages.
-   Run unit, contract, architecture, integration, and sample tests.
-   Pack and validate NuGet artifacts.
-   Validate package dependencies and API compatibility.
-   Define prerelease/stable release workflow.
-   Publish docs with package version alignment.

### Acceptance criteria

-   CI blocks release on failing required tests.
-   Public packages can be restored by a clean external sample.
-   Package artifacts and symbols are generated according to policy.
-   Release notes and compatibility matrix are updated with each
    release.

------------------------------------------------------------------------

# 6. Dependency and implementation order

The agent must create dependency links between GitHub issues where
supported. If GitHub Projects or issue dependency features are
unavailable, add explicit `Depends on` links in issue bodies.

Recommended order:

``` text
PE-EPIC-00
   |
   v
PE-EPIC-01
   |
   +--------------------+
   |                    |
   v                    v
PE-EPIC-02          PE-EPIC-03
   |                    |
   |                    v
   |                PE-EPIC-04
   |                    |
   +---------+----------+
             |
             v
         PE-EPIC-05
             |
             v
         PE-EPIC-06
             |
             v
         PE-EPIC-07
```

Important sequencing details:

-   PE-00.03 must precede implementation of Ocelot-specific Runtime
    integration.
-   PE-00.04 must define the direct-replacement inventory and deletion
    policy before legacy removal begins.
-   PE-01.01 through PE-01.05 must establish public contract boundaries
    before dependent implementation.
-   PE-02.01 must replace the legacy Control Plane path before PE-02.08
    performs final cleanup.
-   PE-02.08 is a cross-epic final gate despite living under PE-EPIC-02.
    It must run only after all of its owner issues complete:
    PE-02.01, PE-02.02, PE-02.06, PE-02.07, PE-03.07, PE-05.01,
    PE-05.03, PE-05.04, PE-05.05, PE-05.06, PE-05.07, PE-05.08,
    PE-06.01, PE-06.02, PE-06.03, PE-06.05, and PE-06.07.
-   PE-02.08 must not absorb incomplete work from an owner issue. If any
    owner issue is unfinished, stop PE-02.08 and return the gap to that
    issue.
-   PE-02.03 and PE-02.06 are prerequisites for reliable Plugin-aware
    Snapshot validation.
-   PE-03.07 (Gateway inventory) is required before full Publication
    preflight.
-   PE-04.02 is required before Consumer and Rate Limiting capabilities
    can cooperate safely.
-   PE-05.01 through PE-05.06 form the core release-integrity path.
-   Dashboard status work must consume actual Gateway inventory and
    activation data, not invented client-side states.
-   Security and documentation may begin earlier where useful, but
    release readiness depends on the implemented contracts.

The agent may parallelize independent tasks, but must preserve these
dependency constraints.

# 7. Cross-cutting engineering constraints to include in relevant issues

-   Maintain the existing DDD/Clean Architecture direction.
-   No MediatR.
-   No `Mediator`, `Message`, `IRequest`, or `IRequestHandler`
    abstractions.
-   No public SDK dependency on internal product projects.
-   No arbitrary dynamic Runtime DLL loading.
-   No mandatory Sidecar/Agent.
-   No BitWrite metadata in `ocelot.json`.
-   No silent omission of required Plugins or capabilities.
-   No raw secrets in configuration, artifacts, or logs.
-   Use cancellation tokens for asynchronous APIs.
-   Do not use `.Result` or `.Wait()` in async paths.
-   Deterministic output, composition, ordering, and hashing.
-   Direct-replacement rule: remove legacy Plugin contracts, models,
    registrations, API/DTOs, UI, samples, and tests. Do not add an
    adapter, compatibility layer, or legacy data conversion.
-   Snapshot and Publication remain Plugin-aware; only their dependency
    on legacy Plugin models is removed.
-   Verify Ocelot 20.x APIs before use; do not treat 18.0.0 evidence as
    20.x compatibility proof.
-   Tests must run against the exact supported package versions.
-   In-process Plugins are trusted code, not sandboxed code.

# 8. Required GitHub issue creation procedure

The AI agent must follow this exact workflow.

## Step 1 --- Inspect repository and GitHub state

-   Confirm repository and target branch.
-   Confirm current commit.
-   Inspect existing open/closed Plugin-related issues.
-   Inspect existing labels, milestones, Projects, and issue templates.
-   Search for duplicate or overlapping issues.
-   Do not create duplicates.

## Step 2 --- Reconcile proposed issues with current source

For each planning key: - Verify whether the task is still needed. -
Verify relevant code and tests. - Adjust scope to actual remaining
work. - Mark already-completed work as unnecessary and explain in final
report. - Add missing tasks only when required to achieve the approved
architecture.

## Step 3 --- Create Epics first

Create PE-EPIC-00 through PE-EPIC-07 (or omit an Epic only if current
repository state proves all of its scope is complete).

Each Epic must include child issue checklist and Definition of Done.

## Step 4 --- Create implementation issues

Create issues in dependency order. Use planning keys in titles. Add: -
Epic parent reference. - Labels. - Priority. - Dependencies. -
Acceptance criteria. - Test expectations. - Relevant source paths. -
Scope and out-of-scope.

Do not create a single giant issue for an entire phase. Keep issues
independently reviewable and preferably deliverable in one focused PR.
If an issue is still too large, split it while preserving a clear
parent/child relationship.

## Step 5 --- Link and organize

-   Link every implementation issue to its Epic.
-   Add dependency references.
-   Add issues to the relevant GitHub Project if one exists.
-   Use existing milestones if appropriate; do not invent release dates.
-   Do not assign people unless the product owner asks.

## Step 6 --- Review backlog quality

Before finishing, verify: - Every Epic has its intended child issues. -
No issue has an unresolved or circular dependency. - No two issues have
materially overlapping scope. - Every implementation issue has testable
acceptance criteria. - P0 work is ordered correctly. - No issue
instructs the agent to reverse an approved architecture decision. - No
issue requires backward compatibility, an adapter, or a compatibility
layer for the legacy Plugin architecture. - No implementation has been
started.

## Step 7 --- Report only

Return: - Links to all created Epics. - Links to created implementation
issues. - Count by Epic and priority. - Issues omitted because already
completed. - Any new issues added after source inspection. - Any
unresolved decisions requiring product-owner input. - Recommended first
issue to start after the backlog is approved.

**Stop after the report. Do not start the first implementation issue.**

------------------------------------------------------------------------

# 9. Copy/paste instruction for the AI coding agent

Use the following prompt together with this file and the companion
architecture blueprint:

> Read
> `BitWrite-Plugin-Ecosystem-Architecture-and-Implementation-Blueprint.md`
> and `BitWrite-Plugin-Ecosystem-GitHub-Issue-Backlog.md` completely.
>
> Your task is to create the GitHub issue backlog required to deliver
> the approved BitWrite Plugin Ecosystem architecture.
>
> Do not implement anything. Do not modify source files. Do not create a
> branch or pull request.
>
> First inspect the current `develop` branch and existing GitHub issues,
> labels, milestones, and Projects. Reconcile every planning item in the
> backlog specification with the actual current code. Do not create
> duplicate or already-completed issues.
>
> Create the Epic issues first, then create the implementation issues in
> dependency order. Each issue must have a clear goal, current-code
> context, bounded scope, out-of-scope notes, relevant source paths,
> acceptance criteria, test expectations, replacement impact, and
> dependencies. Link child issues to their Epics and dependencies to one
> another.
>
> Preserve all approved architecture decisions: in-process Gateway
> Runtime, NuGet compile-time Plugin registration, no mandatory
> Agent/Sidecar, customer-owned Ocelot Gateway integration,
> Configuration/Runtime/Hybrid categories, multi-capability Plugins,
> separate Control Plane and Gateway contracts, and Plugin-aware
> immutable Snapshot/Publication.
>
> Apply the direct-replacement policy: the legacy Plugin architecture
> has no released compatibility surface. Remove or rewrite its
> contracts, models, registrations, API/DTOs, UI, samples, and tests.
> Do not create adapters, compatibility layers, or legacy data
> conversion. Snapshot/Publication remain Plugin-aware and must be
> implemented against the new model.
>
> Treat the architecture blueprint as the target and the current
> repository as the evidence for current state. If the code has changed,
> adapt issue scope based on actual evidence. If a material
> architectural conflict or product decision remains unresolved, do not
> guess; create a clearly labelled decision issue or ask me.
>
> Keep issues small enough for focused implementation and review. Split
> oversized issues where necessary, but retain the planning key and
> dependency structure. Use existing repository labels and project
> conventions where possible.
>
> After creating and linking the backlog, review it for duplicates,
> missing dependencies, circular dependencies, vague acceptance
> criteria, and incorrect sequencing.
>
> Finally, report all Epic and issue links, counts by priority, omitted
> completed items, additional items introduced after source inspection,
> and unresolved decisions.
>
> **Stop after creating the backlog and reporting it. Wait for my
> approval before implementing any issue.**

------------------------------------------------------------------------

# 10. Backlog completion criteria

The backlog-generation task is complete when:

-   [ ] All eight Epic areas are represented or explicitly proven
    complete.
-   [ ] Every required implementation workstream has one or more
    actionable issues.
-   [ ] Every issue has acceptance criteria and test expectations.
-   [ ] Dependencies are linked and acyclic.
-   [ ] Duplicate and already-completed work has been excluded.
-   [ ] Issues reflect current source rather than blindly copying the
    old baseline.
-   [ ] The approved architecture has not been silently changed.
-   [ ] No issue requires backward compatibility, an adapter, or a
    compatibility layer for the legacy Plugin architecture.
-   [ ] Legacy removal/rewrite is explicitly owned by an issue.
-   [ ] Snapshot and Publication remain Plugin-aware with no dependency
    on legacy Plugin models.
-   [ ] The backlog is ordered for incremental delivery.
-   [ ] No code has been modified and no implementation has started.
-   [ ] The product owner has a clear first issue to approve and start.

**The deliverable of this task is the GitHub backlog itself --- not
code.**
