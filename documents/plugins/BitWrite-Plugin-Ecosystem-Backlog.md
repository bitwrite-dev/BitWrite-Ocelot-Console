# BitWrite Ocelot Console — Plugin Ecosystem Backlog

| Field | Value |
|---|---|
| Document type | Canonical product and engineering backlog |
| Version | 2.3 |
| Status | Plugin-first planning baseline; current repository and GitHub state must be reconciled before execution |
| Last consolidated | 2026-12-10 |
| Product | BitWrite Ocelot Console |
| Repository | `bitwrite-dev/BitWrite-Ocelot-Console` |
| Companion authority | `documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-EN.md` (Persian companion: `BitWrite-Plugin-Ecosystem-Architecture-FA.md`) |
| Scope | Plugin identity, SDK, configuration and runtime composition, Gateway integration, activation, Snapshot/Publication, Plugin lifecycle, security, samples, and release readiness |

---

## 1. Purpose and relationship to the Architecture

This document is the single planning authority for delivery of the BitWrite Plugin Ecosystem. It translates the architecture contract into Epics, bounded deliverables, dependencies, and testable acceptance criteria.

The companion Architecture document defines **what the product and Plugin platform must be**. This Backlog defines **what remains to be delivered and in what order**. The Architecture takes precedence for product behavior and technical constraints. Repository source/tests establish the implementation facts; current GitHub issue state establishes issue workflow status. Neither a stale status in this file nor a completed-looking type name is proof that work is complete.

This is a planning document. It does not itself authorize implementation, branch creation, GitHub issue mutation, deletion of repository files, or staging/committing work.

## 2. Scope boundaries

**Architecture rule:** Plugin is the only independently managed, configured, activated, validated, snapshotted, and executed unit. Middleware, handlers, services, clients, and other implementation parts belong to their Plugin and are not separate product entities. The Plugin-first model is the sole target architecture. Historical implementation cleanup is addressed only by the explicit source-stabilization issue PE-00.05.

Included:

- Public Plugin SDK and package boundaries.
- Plugin Manifest and Plugin contracts.
- Control Plane Plugin registration, configuration, schema validation, and Ocelot contribution.
- Gateway Runtime registration, lifecycle, middleware, authentication/authorization integration, handlers, and inventory.
- Plugin-level lifecycle, composition, and execution ordering.
- Scope-aware Plugin activation and optional typed Incoming Request Context.
- Plugin-aware Snapshot, Publication, release activation, and rollback.
- Plugin API/Dashboard lifecycle, security, documentation, samples, and release readiness.

Excluded from this backlog:

- User Management, Roles, Permission Catalog, endpoint permission mapping, MFA, and general IAM work. Those have separate architecture/backlog authorities.
- General product work unrelated to the Plugin Ecosystem.
- Ocelot 18.x/19.x support, Ocelot 21.x+ support, generic multi-major Ocelot adapters, and unsupported-version compatibility frameworks.
- Arbitrary Runtime DLL loading, Gateway directory scanning, mandatory Agent/Sidecar, or in-process Plugin sandboxing.

## 3. Status and evidence rules

Use these labels in this document and in GitHub issue reconciliation:

| Status | Meaning |
|---|---|
| **Completed** | Merged/integrated and supported by implementation/test evidence. |
| **Architecture completed** | A decision is accepted; the implementation owned by subsequent issues may remain incomplete. |
| **In progress** | An implementation is underway but is not merged/accepted. |
| **Blocked** | Cannot safely proceed until a named prerequisite or Product Owner decision is resolved. |
| **Planned** | Required work with no verified completion evidence in the supplied materials. |
| **Unverified** | Existing source/GitHub state must be inspected before assigning a definitive status or implementing. |
| **Deferred** | Explicitly outside the current delivery target unless separately approved. |
| **Proposed new item** | A planning item introduced by this consolidation; it has no asserted GitHub issue number or existing issue record. |

### 3.1 Current evidence baseline

The latest known integration state supplied for this consolidation is:

- PE-02.04 completed through PR #837.
- PE-03.02 through PE-03.07 completed through PRs #838–#843.
- PE-04.01 completed historically through PR #844; its Plugin-first reconciliation was handled by PE-00.05.
- PE-00.05 (#847) was merged through squash PR #848 at `6299aa85ebbd78d249e181fee8f1f480ec1092c8`. The latest reported check had `develop` synchronized with `origin/develop` and a clean worktree.
- PE-05.01–PE-05.05 are completed and merged on `develop`; the latest relevant merge is PE-05.05 through PR #857 at `f89da96`.
- The former `pe-04-02` worktree was reconciled under #847. Its preservation backup/stash remains historical protection, not an authority for restoring deleted documents or superseded architecture files.
- The Product Owner has manually placed the three current authority documents in `documents/plugins/`: `BitWrite-Plugin-Ecosystem-Architecture-EN.md`, `BitWrite-Plugin-Ecosystem-Architecture-FA.md`, and `BitWrite-Plugin-Ecosystem-Backlog.md`. These three files supersede the earlier Plugin document set.

This Backlog revision was prepared against `develop` at `f89da96` with a clean worktree. Revalidate branch/HEAD and worktree before implementation. Treat all current staged, unstaged, untracked, and newly added files as protected. Never restore deleted documents from backup/stash, and never clean, reset, overwrite, or delete user work as a shortcut.

### 3.2 Source priority

1. Current repository source and automated tests — implementation truth.
2. `documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-EN.md` — approved target and architectural constraints; `BitWrite-Plugin-Ecosystem-Architecture-FA.md` is its Persian companion.
3. Current GitHub issue/PR state — workflow state and actual issue identifiers.
4. This Backlog — planning keys, target scope, dependencies, and acceptance criteria.
5. Agent/model recommendations — recommendations only; may not silently change approved decisions.

If source contradicts the Architecture, report the gap; do not silently rewrite the target. If GitHub issue text is stale, reconcile it only when explicitly authorized.

## 4. Global engineering constraints

Every task must preserve the following:

1. Runtime Plugins execute in-process in the customer's Gateway.
2. Runtime Plugin packages must be independently installable without rebuilding the Gateway Host, and the Runtime must resolve compatible packages from an explicitly trusted installation/distribution source at startup or Snapshot application, as required by the Architecture. Do not implement arbitrary dynamic DLL loading, assembly-directory scanning, or an ad-hoc loader. The trusted package-resolution, verification, and distribution mechanism must be explicitly owned and delivered by the PE-05/package workstream; compile-time `AddBitWritePlugin<TPlugin>()` registration alone does not satisfy the independent-installation requirement.
3. No mandatory Agent or Sidecar process.
4. Control Plane registration is not Gateway package installation or deployment.
5. Plugin is the sole distribution and independent lifecycle identity. Plugin-owned Middleware, Handlers, Services, and other components are internal implementation details, not independently managed product entities.
6. All registration, configuration, activation, composition, diagnostics, Snapshot locking, and inventory identify the Plugin by its stable Plugin ID and exact package version/hash.
7. Configuration-only, Runtime-only, and Hybrid Plugins are supported.
8. Public authoring packages do not depend on product Domain, Application, Infrastructure, API, Redis, or private persistence models.
9. `Gateway.Abstractions` and `Plugin.Abstractions` remain host-neutral/BCL-only; ASP.NET Core and Ocelot adaptation belongs in `Gateway.Ocelot`.
10. `ocelot.json` contains standard Ocelot configuration only. BitWrite Runtime metadata is stored separately.
11. Required behavior is never silently omitted. Optional omissions are explicit and diagnosed.
12. Ordering is not functional dependency. Lifecycle ordering, Runtime request ordering, and Activation Plan selection are distinct concerns.
13. Plugins do not reference one another's concrete implementation assemblies. Optional cooperation occurs through public contracts.
14. Runtime Context values are request-local; no shared static mutable request state.
15. No raw secrets in Manifest, Runtime extension configuration, Snapshot artifacts, logs, or diagnostics. Use approved secret references.
16. In-process Plugin code is trusted code, not sandboxed code.
17. No MediatR or custom `Mediator`, `Message`, `IRequest`, or `IRequestHandler` abstractions.
18. Do not introduce backward compatibility, adapters, shims, or data conversion for the unreleased legacy Plugin implementation. Replace it directly.
19. Snapshot and Publication remain Plugin-aware; only their dependency on legacy Plugin models is removed.
20. Ocelot support claims are limited to exact package releases covered by integration verification. Ocelot `20.0.0` is verified; that proof does not establish support for every `20.x` release.

## 5. Epic overview and dependency map

| Epic | Name | Priority | Status / next outcome |
|---|---|---:|---|
| PE-EPIC-00 | Baseline, Architecture Decisions & Delivery Plan | P0 | Architecture/baseline tasks completed; keep as historical foundation. |
| PE-EPIC-01 | Public Plugin SDK, Manifest & Plugin Contracts | P0 | Completed through PE-01.07. |
| PE-EPIC-02 | Configuration Plugin Pipeline & Validation | P0 | PE-02.04 completed; remaining implementation status must be source-revalidated. |
| PE-EPIC-03 | In-Process Gateway Runtime & Ocelot Integration | P0 | Completed through PE-03.07. |
| PE-EPIC-04 | Plugin Composition, Scope-aware Activation & Optional Incoming Request Context | P0/P1 | Architecture decisions closed; PE-00.05 (#847) completed Plugin-first reconciliation; PE-04.06 (#845) Execution Plan implementation remains planned; PE-04.07 (#846) is deferred/optional. |
| PE-EPIC-05 | Plugin-aware Snapshot, Publication & Gateway Release Activation | P0 | PE-05.01–PE-05.07 completed; PE-05.08 integration-test matrix in progress (#804). |
| PE-EPIC-06 | Plugin Lifecycle, API & Dashboard Experience | P1 | Planned/unverified; must consume actual Plugin and Gateway state. |
| PE-EPIC-07 | Security, Compatibility, Documentation & Release Readiness | P1 | Planned/unverified; release gate for the ecosystem. |
| PE-EPIC-08 | Independent Plugin Package Installation & Runtime Loading | P0 | Newly scoped from the approved Version 1 package contract; delivers installation without Gateway Host rebuild. |

### 5.1 Dependency flow

```mermaid
flowchart TD
  E00[PE-EPIC-00: Baseline and decisions] --> E01[PE-EPIC-01: Public SDK and contracts]
  E01 --> E02[PE-EPIC-02: Configuration pipeline]
  E00 --> E03[PE-EPIC-03: Gateway Runtime]
  E01 --> E03
  E03 --> E04[PE-EPIC-04: Runtime composition and request context]
  E02 --> E05[PE-EPIC-05: Snapshot and Publication]
  E03 --> E05
  E04 --> E05
  E05 --> E06[PE-EPIC-06: API and Dashboard]
  E02 --> E06
  E03 --> E06
  E01 --> E07[PE-EPIC-07: Security and release]
  E04 --> E07
  E05 --> E07
  E06 --> E07
```

This is a dependency map, not a strict prohibition on parallel work. Independent design, security, documentation, and test scaffolding may proceed earlier when they do not assume unresolved behavior.

---

# EPIC PE-EPIC-00 — Plugin Ecosystem Baseline, Architecture Decisions & Delivery Plan

**Goal:** Establish evidence-based product constraints, public package boundaries, Ocelot integration feasibility, and direct-replacement policy.

**Epic status:** Completed as foundational architecture work. Later implementation issues own delivery of the decisions.

## PE-00.01 — Revalidate Plugin Ecosystem baseline against current develop

- **GitHub:** #767
- **Status:** Completed (baseline report supplied; historical source snapshot only).
- **Type / Priority:** Architecture & Testing / P0
- **Deliverable:** Source-backed inventory of the legacy Plugin path, current packages, tests, and implementation gaps.

**Acceptance criteria:**

- Current branch/commit and relevant projects/types/tests are recorded.
- Findings distinguish confirmed, already fixed, changed, and not reproducible.
- Baseline limitations and implementation dependencies are explicit.
- No source implementation change is part of the task.

**Revalidation note:** The supplied report is historical and must not be used as evidence for current implementation status.

## PE-00.02 — Define Plugin SDK package boundaries and dependency graph

- **GitHub:** #768
- **Status:** Architecture completed; ADR-0001 accepted.
- **Type / Priority:** Architecture / P0
- **Deliverable:** Five-package responsibility and dependency model.

**Acceptance criteria:**

- Public Plugin authoring contracts are independent of internal product projects.
- `Plugin.Abstractions`, `Plugin.Configuration`, `Gateway.Abstractions`, `Gateway.Ocelot`, and Management API `SDK` have explicit boundaries.
- Allowed dependency edges and forbidden references are documented and testable.
- Management API SDK is not conflated with Plugin authoring SDK.

## PE-00.03 — Verify Ocelot 20.0.0 integration extension points and ordering constraints

- **GitHub:** #769
- **Status:** Verification completed for exact Ocelot `20.0.0` only; 15/15 proof tests recorded.
- **Type / Priority:** Architecture Spike / P0
- **Deliverable:** Version-specific evidence incorporated into the Architecture.

**Acceptance criteria:**

- Exact package and source version are recorded.
- Supported pre-hooks, Authentication/Authorization integration, DelegatingHandler behavior, and relevant ordering constraints are verified.
- Unsupported/unsafe extension surfaces are explicit.
- Evidence is not generalized to all Ocelot `20.x` releases.
- Generated configuration behavior is tested, not merely deserialization/startup.

## PE-00.04 — Define Plugin lifecycle, compatibility and direct-replacement decisions

- **GitHub:** #770
- **Status:** Architecture completed; ADR-0003 accepted.
- **Type / Priority:** Architecture / P0
- **Deliverable:** Independent lifecycle dimensions, compatibility dimensions, required/optional semantics, and direct-replacement policy.

**Acceptance criteria:**

- Control Plane registration and Gateway deployment/activation are separate.
- Package, Manifest, SDK, BitWrite, .NET, and Ocelot compatibility are separately represented.
- Legacy Plugin path is directly replaced; no adapter, backward compatibility, or legacy data conversion.
- Owner tasks identify which old models/API/UI/persistence/samples/tests must be removed or rewritten.


## PE-00.05 — Stabilize the repository for the Plugin-first architecture and reconcile the active PE-04.02 branch

- **GitHub:** #847.
- **Status:** Completed through squash PR #848; retain as the source-stabilization prerequisite and do not repeat its implementation. Do not begin downstream PE-04 or Plugin-aware Snapshot implementation until this task is completed or its remaining scope is explicitly split and approved.
- **Type / Priority:** Refactor / Architecture Enforcement / P0
- **Historical input branch:** `pe-04-02`; its worktree was reconciled under PE-00.05 (#847) and this is not an instruction to resume work on that branch.

**Goal:** Bring the existing source tree to a coherent, buildable, testable baseline that implements the approved Plugin-first architecture. This is a repository stabilization and reconciliation task, not permission to discard the current branch work or perform an uncontrolled rewrite.

**Mandatory initial inspection:**

1. Record the exact base and HEAD commits and inspect the complete diff of `pe-04-02` against its base.
2. Inspect `git status`, staged changes, unstaged changes, untracked files, added files, renamed files, and deleted files.
3. Classify every changed/new file as: retain as-is, adapt to Plugin-first, move to its owning issue, obsolete and propose removal, or unrelated/user-owned work to preserve.
4. Identify which files existed before the current PE-04.02 work and which were introduced by it. Do not infer ownership from filenames alone.
5. Inspect the merged PE-04.01 implementation and all consumers before changing any public contract, persistence model, Runtime catalog, lifecycle tracking, API/DTO, UI, Snapshot, or test.

**Scope:**

- Remove the independent Capability abstraction from supported product and runtime architecture: no independently managed Capability entity, ID, catalog, descriptor, dependency graph, lifecycle, activation, configuration, persistence, API, UI, or Snapshot lock.
- Replace supported identity and composition paths with stable Plugin identity. A Plugin owns its internal Middleware, Handlers, Services, clients, and other components; those parts are not independently installed, activated, configured, or published.
- Retain only Plugin-level registration, lifecycle, validation, compatibility, execution order, and activation behavior required by the Architecture. Preserve useful deterministic ordering, rollback, diagnostics, and tests by expressing them at Plugin level where applicable.
- Keep Manifest `Provides` / `Requires` as optional descriptive Plugin metadata only; do not turn these declarations into a separate Capability model or a general Provider/Consumer graph.
- Reconcile the current `pe-04-02` branch implementation and every added/modified file with the approved architecture. Reuse valid work, adapt incompatible work, and identify obsolete experiments explicitly.
- Reconcile the merged PE-04.01 code and any PE-04.02 request-context experiment with the same target.
- Update affected packages, public contracts, internal models, DI registration, persistence, APIs/DTOs, Dashboard, Snapshot composition, Gateway Runtime, samples, tests, and architecture enforcement checks.
- Preserve the existing working Draft → Snapshot → Publish lifecycle and standard `ocelot.json` behavior. Plugin metadata remains separate from standard Ocelot JSON.
- Do not redesign completed PE-03.05 Ocelot pipeline stages without a separately demonstrated blocker and approval.
- Do not add compatibility adapters, legacy data conversion, aliases, or parallel old/new models.

**Safety constraints:**

- Do not run destructive cleanup (`git reset`, `git clean`, force checkout, mass deletion, or equivalent) against the current branch/worktree.
- Do not discard, overwrite, stage, or commit unrelated/pre-existing user changes.
- Do not delete a changed or untracked file until its origin, ownership, consumers, and replacement/removal rationale are documented.
- If unrelated work cannot be safely separated, stop and report the exact files and required Product Owner decision.
- Work on the current feature branch; do not implement on `develop`.

**Acceptance criteria:**

- A file-by-file reconciliation report accounts for every staged, unstaged, added, untracked, renamed, and deleted item present at task start.
- The current `pe-04-02` work is either integrated into the Plugin-first implementation, moved to a clearly identified follow-up issue, or retained untouched with an explicit reason. No user-owned work is silently lost.
- No supported public or runtime path exposes or requires an independently managed Capability abstraction. Any remaining textual occurrence is limited to migration/removal tests or historical notes that explicitly describe obsolete code.
- Plugin identity is used consistently across registration, lifecycle, execution ordering, activation, diagnostics, inventory, API, persistence, and Snapshot artifacts.
- Plugin internal components remain owned by the Plugin and are not independently addressable by Control Plane users.
- No legacy compatibility adapter, shim, data conversion, or dual-model path is introduced.
- Existing Draft → Snapshot → Publish behavior remains green; Ocelot JSON remains standard Ocelot configuration.
- All affected projects build and relevant unit, integration, architecture, and package-consumer tests pass.
- The resulting branch has a clean, explainable diff relative to its base; only changes owned by this issue are included.
- A final report lists completed changes, preserved files, removed obsolete code, deferred work, test evidence, and any remaining blockers.

**Dependencies:** Approved Plugin Ecosystem Architecture; current PE-04.02 branch/worktree inspection. This completed issue is the source-stabilization prerequisite for PE-04.06 and Plugin-aware PE-05 implementation.

---

# EPIC PE-EPIC-01 — Public Plugin SDK, Manifest & Plugin Contracts

**Goal:** Provide stable, independently consumable public contracts for Plugin authors.

**Epic status:** Completed through PE-01.07 based on supplied PR history. Revalidate package contents and current release workflow before stable publication.

## PE-01.01 — Create public Plugin Abstractions package

- **GitHub:** #771; PR #820
- **Status:** Completed.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Public Plugin identity/Manifest abstractions build as a separate package; package has no product Domain reference; clean external consumer and contract tests pass.

## PE-01.02 — Define versioned Plugin Manifest and metadata validation

- **GitHub:** #772; PR #821
- **Status:** Completed.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Manifest schema/versioning and metadata validation are public, deterministic, and covered by malformed/duplicate/compatibility tests.

## PE-01.03 — Historical descriptor and host/scope contract (superseded)

- **Historical GitHub:** #773; PR #822.
- **Historical status:** Merged under the previous architecture.
- **Current status:** Superseded by the Plugin-only architecture; no further implementation or extension is authorized under this item.

The former independently managed descriptor is not part of the target model. Any remaining source dependency is handled by PE-00.05. Plugin group (`Gateway` or `ServiceRoute`), activation scope, configuration target, and execution placement are Plugin-level concerns.

## PE-01.04 — Define Configuration Plugin public contracts

- **GitHub:** #774; PR #823
- **Status:** Completed.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Configuration contracts define invocation context, schema/default metadata, contribution result, diagnostics, and cancellation without depending on product internals.

## PE-01.05 — Define Gateway Runtime Plugin public contracts

- **GitHub:** #775; PR #824
- **Status:** Completed.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Runtime contracts define registration, lifecycle, diagnostics, Gateway abstractions, and extension registration while keeping ASP.NET Core/Ocelot types outside `Gateway.Abstractions`.

## PE-01.06 — Historical dependency and ordering metadata (superseded)

- **Historical GitHub:** #776; PR #825.
- **Historical status:** Merged under the previous architecture.
- **Current status:** Superseded. Do not preserve an independent dependency graph or independently managed ordering metadata. Plugin-level execution order and optional Manifest `Provides` / `Requires` declarations are governed by the current Architecture and PE-04 work. Any legacy source cleanup belongs to PE-00.05.

## PE-01.07 — Package and publish public SDK artifacts

- **GitHub:** #777
- **Status:** Preview package workflow implemented; stable-release gate remains separate.
- **Type / Priority:** Build / Release / P0
- **Acceptance criteria:** `Plugin.Abstractions`, `Plugin.Configuration`, and `Gateway.Abstractions` pack with README/XML docs/symbols; clean external samples restore/build; CI validates package content; preview versions are immutable.

**Version-source note:** the three Plugin authoring packages share `BitWritePluginSdkVersion`; Management API SDK is independently versioned. `Gateway.Ocelot` is outside the authoring preview set. Do not assume one versioning rule for every package.

---

# EPIC PE-EPIC-02 — Configuration Plugin Pipeline & Validation

**Goal:** Replace the legacy configuration-only Plugin path with a deterministic, schema-validated, multi-Plugin contribution pipeline.

**Epic status:** PE-02.04 completed; remaining issue completion must be verified against current source and GitHub before implementation.

## PE-02.01 — Replace legacy Domain Plugin pipeline with public Configuration Plugin contracts

- **Status:** Unverified — implementation state must be reconciled with current source.
- **Type / Priority:** Refactor / P0

**Scope:** Replace production `IOcelotPlugin`/Domain models/loader invocation with public Configuration Plugin contracts; retain no compatibility adapter; move Rate Limiting configuration behavior to the public contract or its owning sample task.

**Acceptance criteria:**

- Control Plane discovers and invokes Configuration Plugins through public packages.
- No third-party Plugin requires Domain/Application/Infrastructure references.
- Legacy `IOcelotPlugin`, `PluginRouteContext`, `IPluginRegistry`, legacy catalog/loader types have no production references.
- Invalid/unavailable Plugin behavior produces structured diagnostics.
- Contract tests and a Control Plane integration test exercise a public package.

## PE-02.02 — Implement strict Manifest discovery and Plugin catalog validation

- **Status:** Unverified — source revalidation required.
- **Type / Priority:** Feature / P0

**Scope:** Validate Plugin Manifest metadata, duplicate Plugin IDs, implementation/Manifest consistency, discovery failures, and deterministic Plugin catalog results. Discovery/availability must remain distinct from persisted Control Plane registration.

**Acceptance criteria:**

- Invalid or duplicate metadata prevents registration and is diagnosable.
- Catalog output is deterministic and keyed by stable Plugin ID.
- Discovery errors are structured; failures are not swallowed.
- Directory scanning is not represented as a package manager or Gateway Runtime installer.

## PE-02.03 — Implement JSON Schema-based Plugin configuration validation

- **Status:** Contract decision documented; implementation status unverified.
- **Type / Priority:** Feature / P0

**Scope:** Implement JSON Schema draft 2020-12 validation using the documented `JsonSchema.Net` 9.7.1/System.Text.Json approach unless a current verified implementation has superseded it. Validate schema metadata, defaults, Plugin-wide configuration, resource overrides, and effective configuration.

**Acceptance criteria:**

- Malformed/unsupported dialects and invalid schemas are rejected.
- Missing configuration obeys `None`/`Optional`/`Required`; supplied configuration is always validated.
- Unknown-property behavior follows schema semantics.
- Remote references are not fetched; schemas are self-contained.
- Diagnostics contain stable codes, Plugin ID when known, and JSON Pointer path without secret values.

## PE-02.04 — Implement extensible Configuration Contribution model

- **Integration:** PR #837 (PE-02.04).
- **Status:** Completed (PR #837; Ocelot 20 configuration generation changes integrated).
- **Type / Priority:** Feature / P0

**Acceptance criteria:**

- Multiple independent Configuration Plugins can contribute supported logical keys.
- Contribution payload is Plugin-specific data, not an arbitrary Ocelot JSON path.
- Output is standard Ocelot `20.0.0` JSON only; BitWrite Runtime data is separate.
- Authentication provider key/claim requirements, rate-limit duration syntax, QoS timeout units, and unsupported properties follow the verified Ocelot model.
- Unsupported targets/keys are rejected rather than silently ignored.
- Generated/published artifacts prove actual Authentication, Authorization, Rate Limiting, and QoS behavior.

## PE-02.05 — Define deterministic contribution merge and conflict policy

- **Status:** Architecture rule consolidated; implementation status unverified.
- **Type / Priority:** Feature / P0

**Scope:** Implement precedence, replacement/merge behavior, stable ordering, and conflict diagnostics for multiple contributions targeting the same Ocelot field.

**Acceptance criteria:**

- Identical values can be accepted deterministically.
- Conflicting scalar/array/object writes follow the explicit Architecture policy.
- No discovery-order or dictionary-order last-writer-wins behavior exists.
- Effective output is deterministic and tested.

## PE-02.06 — Enforce required/optional Plugin binding resolution

- **Status:** Unverified — source revalidation required.
- **Type / Priority:** Feature / P0

**Scope:** Resolve all resource bindings by stable Plugin ID. Validate Plugin registration/enabled state, allowed target/group, required/optional reference semantics where explicitly supported, and configuration validity. Keep Plugin activation separate from configuration requirement.

**Acceptance criteria:**

- Unknown references are errors even when optional.
- Missing/disabled required Plugin references fail validation.
- Missing/disabled optional Plugin references produce explicit warnings and observable omission state.
- Invalid configuration always fails validation.
- No production path requires an obsolete secondary identity.

## PE-02.07 — Replace Rate Limiting sample with a contract-compliant Configuration Plugin

- **Status:** Unverified — source revalidation required.
- **Type / Priority:** Sample / P1

**Scope:** Rebuild the sample against public packages; ensure its schema matches consumed fields; identify precisely which behavior is native Ocelot Configuration versus custom Runtime behavior.

**Acceptance criteria:**

- Sample references only public packages.
- No legacy IOcelotPlugin/Domain dependency remains.
- Schema and parser behavior match.
- Generated Ocelot `20.0.0` configuration behaves as documented.
- Consumer-aware partitioning is not claimed unless a separate Plugin Runtime component provides it.

## PE-02.08 — Final legacy Plugin cleanup and architecture enforcement

- **Status:** Planned; execute only after all owning issues are complete.
- **Type / Priority:** Refactor / P0

**Dependencies:** PE-02.01, PE-02.02, PE-02.06, PE-02.07, PE-03.07, PE-05.01, PE-05.03–PE-05.08, PE-06.01–PE-06.03, PE-06.05, PE-06.07.

**Scope:** Repository-wide final sweep for residual legacy contracts, models, registrations, persistence, API/DTOs, UI, samples, Snapshot logic, and tests. Remove only unowned residuals; return unfinished owner work to its original issue.

**Acceptance criteria:**

- No production references to legacy Plugin contracts/models/loader/registry remain.
- No legacy Plugin schema is interpreted by the new model.
- Architecture tests prevent forbidden references and compatibility adapters.
- Legacy data conversion is not introduced; development reset instructions are explicit.

---

# EPIC PE-EPIC-03 — In-Process Gateway Runtime & Ocelot Integration

**Goal:** Run Plugin-owned Runtime components inside customer-owned Ocelot Gateways using supported, tested extension points.

**Epic status:** Completed through PE-03.07 according to supplied PR history. Preserve this as the Gateway Runtime foundation; do not reopen completed stages without new evidence.

## PE-03.01 — Create Gateway Runtime Abstractions package

- **GitHub:** #785
- **Status:** Completed.
- **Type / Priority:** Package / P0
- **Acceptance criteria:** `Gateway.Abstractions` is a public package depending only on `Plugin.Abstractions` plus BCL; clean package and external consumer tests pass.

## PE-03.02 — Create Ocelot 20.0.0 Gateway Integration package

- **GitHub:** #786; PR #838
- **Status:** Completed.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** `Gateway.Ocelot` integrates with exact Ocelot `20.0.0`, registers Gateway Runtime services, exposes supported hooks, and provides a customer-owned Gateway sample. Do not generalize to unverified Ocelot versions.

## PE-03.03 — Implement compile-time Runtime Plugin registration and catalog

- **GitHub:** #787; PR #839
- **Status:** Completed.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Runtime Plugins are registered through generic compile-time APIs; catalog identity uses stable Plugin identity; no dynamic assembly scan/load exists; catalog metadata is immutable and diagnostics are structured.

## PE-03.04 — Implement Gateway Extension Context and Plugin lifecycle

- **GitHub:** #788; PR #840
- **Status:** Completed.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Configure/Start/Stop lifecycle, extension registration, service registry, failure/rollback, and lifecycle diagnostics work in the Gateway host.

## PE-03.05 — Implement supported middleware pipeline composition

- **GitHub:** #789; PR #841
- **Status:** Completed / merged.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Supported Ocelot pre-hook stages compose deterministically; Host-owned prefix semantics work; no private Ocelot pipeline replacement is used.

## PE-03.06 — Implement Authentication, Authorization and DelegatingHandler extension registration

- **GitHub:** #790; PR #842
- **Status:** Completed / merged.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Supported authentication scheme and handler registration is deterministic and validated; generated/published config and request tests prove allow/deny and claim enforcement.

## PE-03.07 — Implement Runtime inventory and Gateway Plugin reporting

- **GitHub:** #791; PR #843
- **Status:** Completed / merged.
- **Type / Priority:** Feature / P0
- **Acceptance criteria:** Gateway-reported package/Plugin inventory, lifecycle/health/compatibility states, session-aware heartbeat and fencing are implemented; actual deployment facts come from Gateway, not Control Plane inference; no legacy inventory compatibility model is retained.

**Epic-level regression requirements:**

- PE-03 lifecycle and Ocelot integration behavior remain stable when PE-04 adds scope-aware activation.
- The completed PE-03.05 pipeline stages are not redesigned as part of PE-04 unless a demonstrated Ocelot 20.0.0 constraint requires a separately approved change.

---

# EPIC PE-EPIC-04 — Plugin Composition, Scope-aware Activation & Optional Incoming Request Context

**Goal:** Compose and execute independently managed Plugins in the Gateway Runtime, apply the approved Gateway / Service / Route activation model, and provide a generic request-scoped context only if concrete Plugin cooperation requires it.

**Architecture authority:** The latest Plugin Ecosystem Architecture is authoritative. Plugin is the only independently managed unit. Middleware, Handlers, services, and other executable components are internal to their owning Plugin.

**Status:** Architecture direction is closed. PE-04 implementation backlog must be reconciled to the Plugin-only model before dependent implementation proceeds.

## PE-04.01 — Historical Runtime composition implementation (superseded)

- **GitHub:** #792; PR #844
- **Historical status:** Merged / completed against the then-current design.
- **Current architectural status:** Requires reconciliation; its merge does not approve or preserve the former secondary abstraction as a product or runtime concept.

The merged implementation introduced a composite Plugin-plus-secondary identifier and dependency validation alongside Plugin lifecycle composition. These are historical implementation facts only; the secondary identity and dependency model are not part of the target architecture.

**Required follow-up:** PE-00.05 owns repository-wide source stabilization, including inspection of the merged PE-04.01 source and current `pe-04-02` branch. Preserve useful deterministic ordering, validation, lifecycle safety, diagnostics, and tests by expressing them at Plugin level where applicable. Do not delete or rewrite code based only on naming; establish actual usage and impact first.

## PE-04.02 — Close Plugin Runtime composition and activation architecture decisions

- **GitHub:** #793 (existing issue; reconcile its body and status when GitHub updates are authorized).
- **Status:** Architecture decisions closed by the current Architecture document; no new Provider/Consumer graph is required.
- **Type / Priority:** Architecture / P0

**Final decisions:**

1. Plugin is the only independent unit of installation, configuration, activation, validation, Snapshot inclusion, and execution.
2. Gateway Plugins are configured in Gateway settings and use the `Global → Gateway` activation hierarchy; they do not participate in Service/Route inheritance.
3. ServiceRoute Plugins can be configured at Service or Route scope and use the `Global → Gateway → Service → Route` activation hierarchy. At each non-root scope, `Inherit`, `Enabled`, or `Disabled` applies; the nearest explicit state wins.
4. For the same Plugin, Route configuration fully replaces Service configuration. Configuration source and activation state remain independent; configuration is validated when saved even if the Plugin is disabled.
5. Plugin developers define ordering among their own internal Middleware/components. Administrators define cross-Plugin order in the Dashboard. The Control Plane validates declared Manifest `Provides` / `Requires` metadata and the selected order; Runtime executes the published plan.
6. `Provides` / `Requires` are descriptive Plugin Manifest metadata, not separately managed entities and not a mandate for a general dependency graph. They must not refer to specific Plugin IDs.
7. Optional Incoming Request Context is a separate, generic design concern. It is not a prerequisite for Plugin composition and must not be designed around Consumer or Rate Limiting examples.
8. The existing PE-03.05 Ocelot pipeline stages remain intact; this work must use supported integration points and must not redesign completed pipeline stages without new evidence and approval.

**Acceptance criteria:**

- Architecture document records the decisions above without contradictory open decisions.
- PE-04 child work is expressed entirely in Plugin-level terms.
- No downstream issue assumes an independently managed secondary abstraction entity or a general Provider/Consumer dependency graph.
- Request Context is explicitly optional and independently scoped.

## PE-04.06 — Implement Plugin-level effective activation plans and request dispatch

- **GitHub:** #845.
- **Status:** Implementation complete through Tasks 1–7 on branch `feature/pe-04-06-plugin-execution-plan` (uncommitted; ready for PR preparation). Architecture decisions approved; PE-00.05 (#847) and PE-04.02 (#793) completed; the mandatory Aggregate feasibility gate passed. Remaining items are PE-05.01/PE-05.02 and package-distribution integration dependencies, not PE-04.06 scope.
- **Type / Priority:** Feature / P0
- **Delivery model:** One parent GitHub issue (#845), decomposed into the seven ordered implementation tasks below. Do not create seven new GitHub issues unless separately authorized. Each task is a reviewable implementation increment; later tasks must not begin until the preceding task's acceptance criteria are reviewed and accepted.

**Goal:** Produce one immutable Gateway-level Plugin Execution Plan and use it to execute only the Plugins activated for the effective scope of each request, while keeping Gateway Plugins deployment-wide.

**Product Owner-approved architecture decisions (final):**

1. One immutable Gateway-level plan contains an ordered Gateway Plugin list and a `Route.Key`-keyed map of independent, fully materialized ServiceRoute Plugin plans.
2. Gateway and ServiceRoute are independent execution sections.
3. Gateway Plugin ordering and ServiceRoute Plugin ordering are independent; no cross-group total order is implied.
4. Gateway Plugin activation hierarchy: `Global → Gateway`.
5. ServiceRoute Plugin activation hierarchy: `Global → Gateway → Service → Route`.
6. One administrator-defined ServiceRoute order is maintained at Control Plane level and applied to every Route's active subset.
7. Runtime Route identity uses the existing required, non-null, unique `Route.Key`. `Route.Id` remains the internal BitWrite identity; Ocelot `FileRoute.Key` receives the existing Route.Key directly.
8. Activation and Configuration are resolved independently. Route Configuration fully replaces Service Configuration; no field-level merge. Configuration is validated when saved even if inactive.
9. Manifest `Provides` / `Requires` are generic metadata constraints for validating administrator order only; no Provider/Consumer graph or Plugin-ID-specific dependency system.
10. The immutable, versioned public Execution Plan contract is defined in `Gateway.Abstractions`.
11. For every required Manifest fact in an individual Execution Plan, exactly one eligible active Plugin in that same plan must declare the matching `Provides`. Missing or multiple eligible providers fail validation; the unique provider must be ordered before each Plugin that requires the fact. One provider may satisfy multiple requiring Plugins.
12. Every active Plugin must occur exactly once in its applicable execution order. An active Plugin missing from the order, a duplicate Plugin ID, or an unknown/unregistered Plugin ID fails validation. Known inactive Plugins may remain in the maintained order but are filtered from effective plans.
13. Keep three concerns distinct: Plugin reference availability (`Required`), Activation (`Inherit` / `Enabled` / `Disabled`), and Configuration requirement (`None` / `Optional` / `Required`). `Required` does not force Activation to `Enabled`.
14. Only active Plugins are included in the Execution Plan. An installed but inactive Plugin is not configured, started, loaded for execution, snapshotted, or executed merely because it is installed or cached.
15. Preserve the existing lifecycle `Configuration Changes → Draft → Snapshot → Publication → Gateway Nodes`. PE-04.06 does not redesign Snapshot or Publication.

**Scope:**

- Define scope-aware activation bindings and effective activation resolution for both Plugin groups. Reject unsupported group/scope combinations. Global is a BitWrite activation scope, not Ocelot's `GlobalConfiguration` contribution target.
- Keep permitted Configuration locations consistent with the Architecture: Gateway Plugin Configuration in Gateway settings; ServiceRoute Plugin Configuration at Service or Route. Do not infer new Configuration scopes from activation scopes.
- Resolve effective Configuration independently from activation, including full Route-over-Service replacement and existing schema/default/`None`/`Optional`/`Required` rules. A present empty object (`{}`) is distinct from absent Configuration.
- Define independent administrator ordering: Gateway Plugin order in Gateway settings; one shared ServiceRoute order in Control Plane settings. Filter the shared order to each Route's active Plugin set while preserving relative order.
- Validate generic `Provides` / `Requires` constraints using the approved strict policy: for each required fact in each individual Execution Plan, exactly one eligible active provider must exist in that same plan and must be ordered before every requiring Plugin. No provider or multiple eligible providers is a validation error. One provider may satisfy multiple requiring Plugins. No cross-section or cross-Route provider satisfies a requirement in another independent plan.
- Enforce strict order-list validation: every active Plugin appears exactly once in its applicable list; an active Plugin missing from the list, a duplicate Plugin ID, or an unknown/unregistered Plugin ID fails validation. Known inactive entries may remain and are filtered from the effective plan. Never derive order from Plugin ID, package installation order, or catalog enumeration.
- Preserve reference availability semantics separately from Activation: unknown Plugin IDs remain errors even for optional references; a known but unavailable optional reference may be omitted with a warning; a known Plugin that is merely Disabled is not “missing”; an active Plugin whose exact implementation/artifact cannot be resolved or verified fails closed even if its reference was optional.
- Enforce the existing `Route.Key` invariant in Domain, API, Application, and persistence paths: required, non-empty, and unique across the single Gateway deployment. Keep the existing Method/Path/Host conflict signature separate. Enforce uniqueness atomically in persistence; a read-before-write check alone is insufficient.
- Define the immutable, versioned public plan contract in `Gateway.Abstractions`, including ordered Gateway entries and Route.Key-keyed ServiceRoute plans. Each entry identifies Plugin ID, exact package version, verified package content-digest reference, and effective Configuration. Reuse the existing immutable `RuntimeConfiguration` representation where suitable.
- Build and validate the plan in the Control Plane before request processing. The plan builder consumes one immutable configuration capture; it must not independently read mutable repositories multiple times. Keep validation diagnostics outside the sealed valid plan and never emit a partial valid plan.
- PE-05.02 owns unified pending-change tracking and the atomic/consistent configuration-revision capture mechanism. PE-04.06 defines its required input contract and consumes the immutable capture; it must not create a parallel Snapshot revision or pending-change system.
- Use existing `Route.Key` directly in generated Ocelot configuration and dispatch by matched `DownstreamRoute.Key` after Ocelot route selection. Preserve the completed PE-03.05 pipeline stages.
- Make Runtime contributions Plugin-owner-aware. Cross-Plugin execution order comes from the Execution Plan; existing component `Order` becomes intra-Plugin order. Initialize each Plugin in the union of active plan entries once per Gateway process, while selecting ServiceRoute contributions only for Routes whose plans include that Plugin.
- Prove Ocelot 20.0.0 Aggregate branch behavior before implementing the full dispatcher. Do not assume branch-local `HttpContext.Items` are copied; do not use shared `RequestServices`, `AsyncLocal`, static state, or mutable shared request state to transfer Route identity.
- Keep process-level Plugin loading/initialization distinct from per-request Route plan selection. A ServiceRoute Plugin active for one or more Routes is initialized once at process level but selected only for Routes whose plans include it.
- Do not implement Snapshot serialization, Plugin Lock, artifact schema, canonical hashing, Node application/acknowledgement, atomic release activation, or rollback; those belong to PE-05.
- Do not pull the full Dashboard UI from PE-06.05 (#809) into this issue; expose only the minimum backend API/DTO support needed by the approved plan model.

**Ordered implementation tasks and acceptance criteria:**

### Task 1 — Aggregate Dispatch Feasibility Proof (mandatory first gate)

**Projects:** `Gateway.Ocelot`, `Gateway.Ocelot.Tests` (and test utilities as required).

- Add a minimal integration spike against the exact Ocelot package `20.0.0`, with an Aggregate route containing at least two branches and distinct `FileRoute.Key` values.
- Prove that each branch's selected post-multiplexing hook sees its own singular `DownstreamRoute.Key` and selects only the matching Route plan.
- Prove no branch invokes another branch's ServiceRoute Plugin chain, including under concurrent branch execution.
- Treat `HttpContext.Items` as branch-local; do not rely on pre-multiplexing Item-copy behavior. Do not use shared `RequestServices` as the Route identity/configuration channel.
- Prove a missing/empty branch key fails closed.

**Acceptance / stop condition:** All branch identity, isolation, concurrency, and fail-closed assertions pass. If any assertion cannot be proven, stop PE-04.06 Runtime implementation, document the exact Ocelot behavior and evidence, and return for design revision. Do not proceed to the full dispatcher and do not introduce PE-04.07 Incoming Request Context as a workaround.

### Task 2 — Enforce the Route.Key Invariant

**Projects:** Domain, Application, API, Infrastructure, and their tests.

- Make `Route.Key` required and non-empty across aggregate construction, reconstitution, mutation, update/replacement, and API DTO paths.
- Enforce uniqueness across the Gateway deployment using an atomic persistence-level uniqueness claim/index. Preserve the separate Method/Path/Host conflict identity.
- Preserve the existing propagation path: `Route.Key → RouteConfigurationMapper.FriendlyKey → FileRoute.Key → DownstreamRoute.Key`.
- Do not generate a replacement key from `Route.Id`, path, method, or host.

**Acceptance:** Tests cover null/blank values through every entry point, duplicate create, duplicate rename, concurrent duplicate create/update, delete/reclaim behavior, repository round-trip, conflict-signature independence, and exact Ocelot `FileRoute.Key` mapping.

### Task 3 — Implement the Plugin Activation Model

**Projects:** Domain, Application, Infrastructure, API backend, and tests.

- Add Activation values `Inherit`, `Enabled`, and `Disabled` and persistence for the approved scopes.
- Implement `Global → Gateway` for Gateway Plugins and `Global → Gateway → Service → Route` for ServiceRoute Plugins.
- No explicit Global activation resolves to Disabled; `Inherit` at Global is invalid; nearest explicit value wins.
- Add ServiceRoute Plugin bindings to Service and retain Route bindings. Reject Gateway Plugin use at Service/Route and other unsupported group/scope combinations.
- Preserve `PluginBinding.Required` as reference-availability semantics; do not conflate it with Activation or ConfigurationRequirement. Replace legacy Plugin `IsEnabled` as the competing Activation source.
- Persist the two independent administrator order lists in their approved owners (Gateway order in Gateway settings and shared ServiceRoute order in Control Plane settings); execution validation is completed in Task 5.

**Acceptance:** Both hierarchies, absent Global default Disabled, root Inherit rejection, nearest-explicit behavior, Route re-enable after Service disable, Gateway Plugin exclusion from Service/Route, and independent Required/Optional behavior are tested.

### Task 4 — Implement Effective Configuration Resolution

**Projects:** Application, Infrastructure, Plugin.Configuration, API backend, and tests.

- Gateway Plugin Configuration is stored/resolved only in Gateway settings.
- ServiceRoute Configuration is stored at Service and Route scopes. A present Route Configuration fully replaces Service Configuration; no field merge. If Route Configuration is absent, use Service Configuration; schema default is the final fallback.
- Distinguish absence/null from a present empty object (`{}`).
- Validate saved Configuration regardless of Activation state; do not skip schema validation because a Plugin is inactive or omitted from the active plan.
- Apply `ConfigurationRequirement`: `Unspecified` is invalid; `None`, `Optional`, and `Required` retain their approved semantics. Keep Configuration requirement distinct from reference `Required`.
- Remove the legacy Plugin-wide Configuration fallback for ServiceRoute resolution.

**Acceptance:** Tests cover Gateway-only Configuration, Route override, Service fallback, explicit `{}` replacement, schema default, no field merge, all ConfigurationRequirement values, inactive Configuration validation, and schema-unavailable diagnostics.

### Task 5 — Plugin Ordering and Manifest Validation

**Projects:** Domain/Application and tests.

- Validate Gateway order and the one shared ServiceRoute order independently.
- Every active Plugin appears exactly once in its applicable order. Missing active, duplicate, unknown/unregistered, and wrong-group entries fail validation. Known inactive entries may remain and are filtered while preserving relative order.
- Apply the shared ServiceRoute order to each Route's active subset; never create per-Route admin order or implicit fallback ordering.
- Validate `Provides` / `Requires` within each individual plan, with exactly one eligible active provider per required fact and provider-before-consumer ordering. Package `Dependencies` remain a separate lifecycle/package concern.

**Acceptance:** Positive and negative cases cover missing/duplicate/unknown/wrong-group entries, inactive filtering, stable relative order, independent groups, zero/one/multiple providers, provider before/after consumer, cross-Route and cross-group non-satisfaction, self-provider rejection, and one provider satisfying multiple consumers. No automatic append, sorting fallback, or inferred dependency graph is allowed.

### Task 6 — Define and Build the Immutable Plugin Execution Plan

**Projects:** `Gateway.Abstractions`, Application, and tests.

- Define the immutable, versioned `PluginExecutionPlan` public contract in `Gateway.Abstractions`: ordered Gateway Plugin entries and a complete `Route.Key`-keyed ServiceRoute plan map. Empty Route plans are valid and distinct from missing Route entries.
- Each entry carries stable Plugin ID, exact package version, verified package content-digest reference, and immutable effective Configuration. Reuse existing `RuntimeConfiguration` where appropriate; deep immutability includes nested collections and JSON values.
- Add the acyclic Application reference to `Gateway.Abstractions` required by the plan builder. Keep Gateway.Abstractions host-neutral and free of Domain/Application/Infrastructure/Ocelot dependencies.
- Build from one immutable configuration capture supplied through the PE-05.02-owned capture contract. The plan builder must not read mutable repositories independently or invent a parallel revision system. If PE-05.02's capture contract is not available, define the required interface/contract boundary and mark integration blocked; do not claim consistent-revision Snapshot integration is complete.
- Validate complete Route coverage, duplicate Route keys, deterministic output, package identity/digest evidence, and no-partial-plan behavior. A Manifest-declared digest alone is not a verified package digest.
- Return diagnostics separately from a valid plan.

**Acceptance:** Contract tests prove versioning, deep immutability, structural/deterministic equality, complete Route map coverage, valid empty plans, duplicate-key rejection, exact Plugin/package identity, verified digest requirement, effective Configuration isolation, and rejection of partial/invalid plans. Revision tests use the PE-05.02 immutable capture contract and prove one-revision input; capture-provider implementation remains owned by PE-05.02.

### Task 7 — Plugin-owned Runtime and Route-aware Dispatch

**Projects:** Runtime, `Gateway.Abstractions`, `Gateway.Ocelot`, their tests, and minimal API/DTO support in the owning backend projects.

- Tag Runtime middleware, handlers, authentication schemes, and Plugin-owned service contributions with their owning Plugin ID. Ensure registrations cannot leak across Plugin owners.
- Interpret existing component `Order` as intra-Plugin order. Cross-Plugin order is exclusively supplied by the applicable Execution Plan.
- Compute active process-level Plugin set as `GatewayPlugins ∪ Union(ServiceRoutePlans[*].Plugins)`. Configure/start each active Plugin once; do not configure/start inactive Plugins absent from every plan.
- Pre-compose Gateway chains per stage and Route chains per `(Route.Key, Stage)` from the immutable plan and owner-tagged registrations. Per-Route effective Configuration must be isolated and supplied at chain construction; no shared mutable per-request configuration.
- At `PreAuthentication`, read the branch-local `DownstreamRoute.Key`, select the exact Route plan, and cache only an immutable selection reference in that branch's `HttpContext.Items`. Later route-aware hooks reuse that branch-local selection. `PreErrorResponder` remains Gateway-only. Preserve PE-03.05 stages and test the documented Gateway-chain/Route-chain composition rule wherever both run at the same stage.
- Missing key, missing plan, unsupported plan version, missing active implementation, unverified/mismatched package artifact, and other inconsistent states fail closed with structured, secret-free diagnostics. A valid empty Route plan continues without a Route Plugin chain; it is not equivalent to a missing plan.
- Add only the backend API/DTO operations required to persist and validate Activation, bindings, Configuration, and order, plus plan validation/preview if required by existing API conventions. Full Dashboard UI remains PE-06.05 (#809).

**Acceptance:** Tests cover Plugin ownership, active-union lifecycle exactly once, inactive Plugin exclusion, per-Route Configuration isolation, pre-composed stage chains, branch-specific dispatch, empty versus missing plan behavior, fail-closed diagnostics, actual Aggregate error propagation, PE-03.05 stage preservation, PE-03.06 authentication/handler regression, and end-to-end Control Plane configuration-to-plan behavior.

**Cross-issue prerequisites and ownership boundaries:**

- **PE-05.02:** Owns unified pending-change/Draft tracking and atomic consistent configuration-revision capture. #845 consumes its immutable capture contract; it does not implement a second revision system. Plugin-only changes must participate in the PE-05.02 pending-change model.
- **PE-05.01 (#797):** Depends on the stable plan contract from #845. It owns Snapshot schema/versioning and serialization, Plugin Lock/artifact representation, canonicalization/hashing, and distribution format. It must not re-resolve activation, Configuration precedence, Route mapping, or ordering.
- **Package installation/runtime loading prerequisite:** Architecture §2.2 requires Plugin installation/update without Gateway Host rebuild and trusted package loading at startup or Snapshot application. The inspected `AddBitWritePlugin<TPlugin>()` compile-time catalog alone does not satisfy this. #845 must not solve it with arbitrary DLL scanning or an ad-hoc loader. The responsible PE-05/package-distribution issue must define and provide the trusted exact-version/artifact-resolution and verified-digest contract. Until that contract is available, active entries that cannot be resolved/verified fail closed and end-to-end independent package installation remains an explicit integration prerequisite, not a completed #845 claim.
- **PE-04.07 (#846):** Deferred and optional. It is not a prerequisite for #845 or #797 and must not be used as an Aggregate-dispatch workaround.
- **PE-06.05 (#809):** Owns the full Dashboard editing experience. #845 adds backend support only.

**Acceptance criteria for PE-04.06 as a whole:**

- All approved decisions and validation rules above are implemented without contradictory open Product Owner questions.
- Aggregate feasibility is proven in Task 1 before full Runtime dispatcher work begins.
- Multiple Routes in one Gateway deployment can have different effective ServiceRoute Plugin plans.
- Gateway Plugins are never included in Service/Route inheritance or Route plans.
- Only active Plugins appear in the plan; installed-but-inactive Plugins are not configured, started, loaded for execution, snapshotted, or executed merely because they are installed.
- Every Route plan is fully materialized, immutable, and keyed by its existing unique Route.Key.
- Gateway and ServiceRoute orders are independent; the shared ServiceRoute order is applied consistently to every Route's active subset.
- Route Configuration fully replaces Service Configuration, while Activation and Configuration resolution remain independent.
- Runtime performs bounded Route.Key lookup and does not rebuild plans, merge Configuration, sort Plugins, or construct dependency graphs per request.
- PE-03.05 pipeline stages and the existing Draft → Snapshot → Publish lifecycle remain unchanged.
- PE-05.02 provides the single consistent configuration capture; #845 does not duplicate its revision/pending-change mechanism.
- PE-05.01 (#797) can serialize the stable plan contract without redefining PE-04.06 semantics.
- Required Manifest facts have exactly one eligible active provider in the same individual plan, ordered before each consumer; zero or multiple providers fail.
- Every active Plugin occurs exactly once in its applicable order; missing active entries, duplicates, unknown/unregistered IDs, and wrong-group entries fail. Known inactive entries are filtered.
- No silent fallback, automatic append, implicit provider selection, arbitrary DLL scanning, or partial valid plan is permitted.

**Implementation completion state (Tasks 1–7):** all seven tasks are implemented and tested on `feature/pe-04-06-plugin-execution-plan`.

| Task | State | Evidence |
|---|---|---|
| 1. Aggregate Dispatch Feasibility Proof | Completed | `AggregateDispatchFeasibilityTests` (4 tests): branch-local `DownstreamRoute.Key`, distinct branch plans, concurrent isolation, missing-key fail-closed. |
| 2. Route.Key Invariant | Completed | `RouteKeyInvariantTests` plus Application/Infrastructure tests: required and trimmed key, deployment-wide Redis `SET NX` claim with rename/delete release, exact Ocelot `FileRoute.Key` mapping. |
| 3. Plugin Activation Model | Completed | `PluginActivationProfileTests`, Service and Route bindings, Global/Gateway profile persistence; `Required` remains independent. |
| 4. Effective Configuration Resolution | Completed | `PluginActivationResolverTests`, `PluginConfigurationResolverTests`: Route → Service → schema default, `{}` versus absence, Gateway-settings path, requirement rules, inactive validation. |
| 5. Plugin Ordering and Manifest Validation | Completed | `PluginExecutionValidatorTests`: independent order lists, inactive filtering, strict order diagnostics, single-provider cardinality, provider-before-consumer. |
| 6. Immutable Plugin Execution Plan | Completed | `PluginExecutionPlanTests`, `PluginExecutionPlanBuilderTests`: versioned contract, deep immutability, structural equality, Route.Key map coverage, no partial plan. |
| 7. Plugin Runtime Ownership and Route Dispatch | Completed | `PlanAwareDispatchTests`, `RuntimePluginRegistrationOwnershipTests`, `RuntimePluginLifecyclePlanFilteringTests`: owner tagging, active-union lifecycle, per-Route configuration, branch dispatch, fail-closed behavior, Production plan authority. |

**Known future integration dependencies (not PE-04.06 scope):**

- PE-05.02: repository-backed consistent-revision capture provider for `PluginExecutionConfigurationCapture`; PE-04.06 defines and consumes the port only.
- PE-05.01 (#797): Execution Plan Snapshot serialization, Plugin Lock/artifact representation, canonical hashing, and distribution.
- PE-05 application: populating `PluginExecutionPlanHolder` from the published Snapshot, Node acknowledgement, atomic replacement, and rollback.
- Package distribution: trusted artifact resolution and verified package-byte digest; unresolved active entries fail closed.
- Per-Route authentication-scheme and delegating-handler configuration, constrained by Ocelot's process-wide registration.

**Known non-blocking limitations:** the Task 1 proof asserts branch key distinctness and isolation but not key-to-branch pairing; actual overlap of Aggregate branch execution is source-verified (Ocelot fires branch tasks concurrently) rather than instrumented with a barrier.

**Product Owner decisions are closed:** the strict single-provider rule, missing/duplicate/unknown/wrong-group order-entry failure policy, scope hierarchies, Route.Key identity, Configuration replacement semantics, and ownership boundaries above are approved and must not be re-opened as clarification questions.

## PE-04.07 — Evaluate and, if justified, implement optional Incoming Request Context

- **GitHub:** #846.
- **Status:** Deferred. Not a prerequisite for PE-04.06, PE-05.01, or the baseline Plugin Execution Plan. Reopen only when a concrete cross-Plugin request-data use case justifies it.
- **Type / Priority:** Architecture / Feature · P1 (implementation only after design approval)

**Goal:** If independently developed Plugins need to exchange data belonging to one logical incoming HTTP request, provide a generic, typed, request-isolated contract without coupling Plugin implementations.

**Scope after justification:**

- Prove the required lifecycle and data-availability point against Ocelot `20.0.0`, including Aggregate/concurrent branches.
- Define stable contract identity/versioning and an explicit Gateway-owned request lifetime.
- Define immutable publication, read access, failure, cancellation, and cross-request isolation.
- Keep the contract optional: Plugins that do not use it remain independent.
- Do not require a general Provider/Consumer dependency graph, provider substitution, or branch-local API without a separately demonstrated requirement.

**Acceptance criteria:**

- A concrete Plugin-to-Plugin use case justifies the feature before implementation is authorized.
- Ocelot integration tests prove actual sharing/isolation semantics; copied `HttpContext.Items`, `AsyncLocal`, or mutable shared holders are not accepted as proof without tests.
- The contract is independent of Consumer, Rate Limiting, and any particular Plugin ID.

## PE-04.03 / PE-04.04 / PE-04.05 — Example Plugins and end-to-end sample

These items are examples, not architectural foundations. Re-scope them to independently packaged Plugins and internal Plugin components. Consumer resolution and Rate Limiting may be used as sample behaviors only if they demonstrate real Plugin composition or optional Request Context. Defer them until PE-04.06 is complete. PE-04.07 is optional and is not a prerequisite for these samples unless a sample explicitly demonstrates an approved Request Context use case. A Hybrid sample demonstrates one Plugin package containing multiple internal components, with no independent component activation or lifecycle.

---

# EPIC PE-EPIC-05 — Plugin-aware Snapshot, Publication & Gateway Release Activation

**Goal:** Treat Ocelot configuration and BitWrite Runtime requirements as one immutable, verifiable release unit.

**Terminology:** “Release activation” here means each Gateway Node applying a published Environment Release atomically and independently. It is distinct from Route/Service Plugin execution selection defined in PE-04.

**Status:** Completed. PE-05.01–PE-05.08 are implemented and merged on `develop`, including Environment-wide Publication, Gateway reconciliation, rollback, and the PE-05.08 integration-test matrix (PR #864).

## PE-05.01 — Define immutable multi-artifact Snapshot format

- **GitHub:** #797.
- **Type / Priority:** Architecture / P0
- **Dependencies:** PE-02.04; PE-04.02; PE-04.06 (#845). PE-04.07 (#846) is deferred and is not a hard dependency.

**Ownership boundary:** PE-04.06 defines and produces the immutable, versioned Plugin Execution Plan contract in `Gateway.Abstractions`. PE-05.01 consumes that contract and owns its Snapshot serialization. PE-05.01 must not redefine activation resolution, effective Configuration, Route mapping, or Plugin ordering semantics.

**Scope:** Define and version one immutable release containing `ocelot.json`, `bitwrite.extensions.json`, and `manifest.json`; serialize the PE-04.06 Execution Plan; define Snapshot schema/versioning, Plugin Lock and artifact representation, canonicalization, hashing, provenance, and format evolution. No legacy Snapshot compatibility is required.

**Acceptance criteria:**

- `ocelot.json` contains standard Ocelot JSON only.
- BitWrite Runtime metadata and activation bindings are separate.
- Manifest locks each active Plugin by exact package version and content digest.
- All artifacts have deterministic serialization and hashes.
- Secret values are excluded; only approved references are serialized.

## PE-05.02 — Introduce unified pending-change tracking for Plugin state

- **GitHub:** #798.
- **Type / Priority:** Feature / Refactor / P0
- **Dependencies:** PE-04.06 (#845) capture contract; Plugin registration/configuration model; PE-05.01 (#797) Snapshot format foundation (completed through PR #852).

**Ownership boundary:** PE-05.02 owns the unified change-tracking model, the environment-scoped configuration revision, and the repository-backed provider of the PE-04.06 `PluginExecutionConfigurationCapture` port. PE-05.03 consumes that capture to compose the Plugin Execution Plan and produce Snapshot artifacts. PE-05.02 does not build the plan, produce artifacts, or implement the Plugin Lock.

**Scope:**

- Every change that affects a Snapshot participates in one coherent change/revision model: Plugin registration, enablement, configuration, bindings, activation, and ordering, together with Route, Service, and GlobalConfiguration changes.
- One configuration revision is shared, per environment, by all Snapshot-relevant changes.
- Recording a change and incrementing the revision is atomic (Redis Lua or an equivalent transaction): a recorded change cannot exist without its revision increment, and a revision increment cannot exist without a recorded change.
- Capture exposes one immutable configuration image whose `SourceRevision` identifies the committed revision, following the PE-04.06 contract.
- The existing `IsDraft` flags are reconciled with revision-based tracking or replaced by it; no independent parallel pending-change system remains.
- Captured/pending state is cleared only after the owning operation succeeds, and only for the revision that was captured.

**Acceptance criteria:**

- Plugin-only changes make a Snapshot eligible even when the generated `ocelot.json` is unchanged.
- A Snapshot captures exactly one committed revision as an immutable `PluginExecutionConfigurationCapture` with an explicit `SourceRevision`.
- Capture reads revision R0, loads every record, reads R1, accepts only when R0 equals R1, retries a bounded number of times, and fails with `CONFIGURATION_REVISION_CHANGED` otherwise.
- Concurrent edits made after a capture remain pending and are never marked captured or cleared.
- A failed Snapshot creation leaves pending changes intact.
- Tests cover every Plugin change category (registration, enablement, configuration, bindings, activation, ordering), concurrent mutation, and failed creation.

## PE-05.03 — Implement Plugin-aware Snapshot composition and lock generation

- **Type / Priority:** Feature / P0
- **Dependencies:** PE-05.01, PE-05.02, PE-02.03, PE-02.06, PE-04.06. PE-04.07 is not required unless separately approved and adopted.

**Scope:** Serialize the validated Plugin Execution Plan produced by PE-04.06 into the Runtime extension artifact and generate the Plugin package lock from the exact Plugin entries in that plan. Carry forward each entry's effective Configuration, exact package version, and content digest. PE-05.03 must not independently re-resolve activation, Configuration precedence, Route mapping, or Plugin ordering; those semantics and the authoritative plan come from PE-04.06.

**Acceptance criteria:**

- All required artifacts are generated and immutable.
- Each lock entry identifies one active Plugin by stable Plugin ID, exact package version, and content hash.
- Runtime extension metadata contains only what Gateway needs to reconstruct the approved effective plans.
- Snapshot does not depend on legacy Plugin aggregates or heuristics over old JSON fields.
- Canonical hashes cover every artifact part.

## PE-05.04 — Implement complete Plugin-aware Snapshot validation

- **Type / Priority:** Feature / P0
- **Dependencies:** PE-05.03, PE-02.03, PE-02.06, PE-04.06, PE-00.03. PE-04.07 is not required unless separately approved and adopted.

**Scope:** Validate Snapshot artifact completeness and cross-artifact consistency, Plugin registration and stable identity, schemas and effective Configuration carried by the PE-04.06 plan, compatibility, Ocelot output, and Plugin Lock completeness against exact verified package versions. Validate that the serialized plan conforms to the PE-04.06 contract; do not recompute or redefine activation, Configuration precedence, Route mapping, or execution ordering. Validate optional Request Context metadata only if PE-04.07 is separately approved and adopted.

**Acceptance criteria:**

- Invalid/incomplete Snapshot cannot be sealed.
- Required active Plugins and their runtime requirements cannot be silently omitted.
- Invalid Ocelot `20.0.0` Authentication/Authorization, rate-limit duration, QoS units, or unsupported properties are rejected.
- Tests validate persisted/published artifact content, not only in-memory builders.
- Unverified Ocelot versions fail with clear diagnostics.

## PE-05.05 — Implement Gateway artifact retrieval, verification and atomic release activation

- **GitHub:** #801. **Status:** Completed through PR #857.
- **Type / Priority:** Feature / P0
- **Dependencies:** PE-03.07, PE-05.01, PE-05.03, PE-05.04.

**Ownership boundary:** PE-05.05 owns activation of a newly published release and recovery to the current Last Known-Good release when that activation fails. It remains the single shared activation path. PE-05.06 owns Environment-wide Publication semantics, direct `PublicationId` CurrentVersion identity and version-only migration, periodic Reconciliation, and reliable activation-result processing; it must consume this activation path rather than create a second pipeline. PE-05.07 owns the separate historical Snapshot rollback workflow. PE-05.05 is not a general rollback feature.

**Scope:**

1. Shared Gateway-side Snapshot artifact and plan reading and verification, using the approved shared contract (see Architecture §9.10); one implementation shared with the Control Plane, with no reference from the Gateway Node to Control Plane Application or Domain.
2. Actual Gateway Node subscriber integration (`ConfigurationSubscriber.LoadAsync` path).
3. Complete artifact retrieval and verification before any active-state change.
4. Gateway Runtime inventory and package metadata validation.
5. A Request Gate in front of the Ocelot request-processing pipeline.
6. Bounded waiting with a timeout/capacity policy during activation.
7. In-flight request draining.
8. Explicit treatment of streaming and WebSocket connections.
9. Applying Ocelot configuration and the exact Plugin Execution Plan while the Gate remains closed.
10. Consistency verification of both components against the same Snapshot identity.
11. Last Known-Good restoration on activation failure.
12. Reopening the Gate only after successful activation or confirmed successful restoration.
13. Restart and recovery behavior.
14. Integration tests at the actual Gateway Node subscriber and request-processing boundary.

Artifact retrieval and verification should happen before the Gate closes whenever possible. The Gate must be closed before any active Ocelot or Runtime state is modified.

**Acceptance criteria:**

- Invalid or incomplete artifacts never modify active Gateway state.
- No new request enters Ocelot while activation is in progress.
- Previously admitted requests drain before active state changes.
- Requests waiting during activation proceed only after the new release is fully active.
- No request can observe a mixed Ocelot/Runtime release.
- Successful activation switches both components to the same Snapshot.
- A failed Ocelot application does not leave a mixed release.
- A failed Runtime activation restores the previous Ocelot configuration and exact previous plan.
- A failed restoration keeps the Gate closed and reports a critical recovery failure.
- Queue timeout and capacity behavior are bounded and deterministic.
- Restart restores a consistent active release.
- Streaming and WebSocket behavior is explicitly tested or has a documented, bounded operational policy.
- Gateway reports the active Snapshot and structured diagnostics.

## PE-05.06 — Implement Environment-wide Publication, unique Snapshot association, Gateway Reconciliation and reliable activation results

- **GitHub:** #802 (re-scope; do not create a duplicate replacement issue).
- **Type / Priority:** Feature / P0
- **Dependencies:** PE-05.04, PE-05.05. PE-03.07 supplies advisory inventory and activation facts; it is not a blocking Publication prerequisite.

**Ownership boundary:** PE-05.06 owns Environment-wide Publication semantics, direct `PublicationId` identity for `CurrentVersion`, the unique Snapshot-to-Publication association, version-only `CurrentVersion` migration, periodic Reconciliation, coordination of startup/notification/Reconciliation triggers, and reliable activation-result processing. It consumes the PE-05.05 activation path and must not duplicate it. Snapshot/package/configuration validation remains PE-05.04. Historical rollback remains PE-05.07, which must preserve the same uniqueness invariant.

**Scope:**

- Enforce that a Snapshot may be published at most once in an Environment: `(EnvironmentId, SnapshotId)` is permanently unique. Reject a second Publication atomically at the application/domain persistence boundary, including concurrent attempts; a read-before-write or UI-only check is insufficient. A new Publication for that Snapshot requires a new Snapshot identity. An equivalent Snapshot in another Environment, including one that reuses the same version number, is a distinct Environment-scoped identity and remains publishable. Existing records that violate the invariant require an explicit migration/reconciliation policy rather than silent deletion.
- Preserve the uniqueness invariant across retention. Deleting or expiring historical Snapshot artifacts, Publication details, or rollback data must not free `(EnvironmentId, SnapshotId)` for re-publication. Retain sufficient durable uniqueness information, such as a retained uniqueness record or equivalent mechanism, without requiring indefinite retention of all historical artifacts and without prescribing a specific storage design.
- Persist each Publication's `EnvironmentId` and `SnapshotId` association. Make `CurrentVersion` store a direct `PublicationId` reference as the Environment-scoped pointer to the selected desired Publication. Snapshot version must never be equated with `SnapshotId` or `PublicationId` unless the actual domain model explicitly guarantees equivalence; the current model does not. The permanent `(EnvironmentId, SnapshotId) -> PublicationId` uniqueness mapping remains mandatory for publication admission, but it is not a substitute for direct `CurrentVersion` identity and must not be required during normal activation. Do not introduce `ReleaseId` or additional identity indirection.
- Migrate existing version-only `CurrentVersion` values to a direct `PublicationId`. Use authoritative Environment, Snapshot, and Publication records that establish the intended association; do not equate Snapshot version with `SnapshotId` or `PublicationId`. If a unique valid Publication cannot be established, fail closed or require explicit operator resolution rather than guess, select the latest Publication, or activate ambiguous state.
- Distinguish the Latest Publication from `CurrentVersion`. Latest Publication is the most recently created Publication in the Environment's history. `CurrentVersion` is the Publication selected as the current desired Gateway state and may reference an older historical Publication after Rollback. Reconciliation and every activation path follow `CurrentVersion`, never the chronologically latest Publication.
- A Publication records one immutable Release for the Environment. A newly created Publication becomes the Latest Publication and is normally selected as `CurrentVersion`; Rollback may later select an older historical Publication without creating a new Publication. `TargetGatewayIds` must not define or restrict operational activation scope, and no activation path may consult it. Whether it is retained as non-operational audit/API metadata or removed is a separate implementation/API decision for this task; it must not be reported as an activation selector.
- Every Gateway Node belonging to the Environment converges to the same Publication referenced by `CurrentVersion`, including Nodes added, removed, restarted, or replaced through Kubernetes scaling.
- Publication and activation are separate. `Published` means the exact Publication record, Release, and Environment CurrentVersion reference are durably registered. Publication completion does not require every Gateway Node to be online or healthy.
- Gateway activation health/progress is observable independently from Publication status. An offline Node or failed activation must not change an already successful Publication into Failed.
- Add periodic Gateway Reconciliation against CurrentVersion. Startup recovery, Pub/Sub notification, and periodic Reconciliation resolve the same exact Publication and share one concurrency-safe activation path wherever practical.
- Remove the CurrentVersion TTL. Treat pointer retention separately from historical Snapshot and rollback retention. Document the operational persistence, eviction, and backup/restore assumptions without claiming Redis durability guarantees that are not established.
- Make activation results reliable: no result may be removed from durable processing state before successful completion, including results read in a batch; processing must survive a worker crash after read/claim, support safe retry, be idempotent, and correlate to the exact Environment, Snapshot, Publication, and Gateway Node. `PublicationId` must be propagated through or reliably resolved on every activation path; Snapshot version alone is never sufficient.
- Remove mandatory live Gateway inventory preflight. Snapshot/package/configuration validation stays in the Control Plane before Publication; runtime compatibility and activation validation happen on each Gateway during activation. Inventory may be advisory observability only.
- Preserve the PE-05.05 Request Gate, drain, apply, acknowledge, and atomic-activation guarantees.

**Acceptance criteria:**

1. A Snapshot can be published at most once per Environment. Duplicate attempts are rejected atomically, including concurrent attempts, while a different Environment remains allowed. The persisted association is permanent, does not introduce a separate Release identity, and remains enforceable after historical Snapshot artifacts, Publication details, or rollback data are deleted or expired under retention.
2. Every Gateway Node belonging to the Environment converges to the Publication referenced by `CurrentVersion` without target selection. `TargetGatewayIds` and live inventory never restrict activation scope.
3. `CurrentVersion` never expires and stores a direct `PublicationId` that identifies the exact Publication. Version-only legacy data is migrated to `PublicationId` using authoritative Environment/Snapshot/Publication association data; Snapshot version is never equated with `SnapshotId` or `PublicationId`, and ambiguous migration fails closed or requires operator resolution. `CurrentVersion` may reference a historical Publication that is not the chronologically Latest Publication.
4. Startup recovery, Pub/Sub notification, and periodic Reconciliation all resolve the same exact Publication from `CurrentVersion` and use one shared concurrency-safe activation path. They follow `CurrentVersion` even when it references a historical Publication older than the Latest Publication. Stale, duplicate, or reordered notifications converge, and an already-active desired Release is a no-op.
5. Concurrent triggers do not overlap or perform unsafe activations. Redis unavailability retains the last known-good active Release and retries later; activation failure retains the previous active Release, reports failure, and retries according to policy.
6. Activation results are not lost after read/claim/batch processing, are retried and idempotent, and correlate to the exact Environment, Snapshot, Publication, and Gateway Node. `PublicationId` is present or reliably resolved on every activation path.
7. Publication completion and status remain independent of live inventory and individual Gateway activation health. An offline or activation-failed Gateway does not block Publication completion or turn a successful Publication into Failed.
8. Focused tests cover the required 13 scenarios in PE-05.08, including retention-safe uniqueness and concurrency, cross-Environment identity, direct `PublicationId` identity, version-only migration with fail-closed ambiguity, Latest Publication versus historical `CurrentVersion` after Rollback, all three convergence triggers, result crash recovery, and exact `PublicationId` correlation.

## PE-05.07 — Make rollback restore exact Plugin lock and Runtime configuration

- **Type / Priority:** Feature / P1
- **Dependencies:** PE-05.05, PE-05.06.

**Scope:** Roll back by changing `CurrentVersion` to reference an existing, valid Publication for the exact immutable historical Snapshot and the same Environment. A Snapshot that has never been published to that Environment is not an eligible rollback target, and rollback must not create a Publication. Never create a duplicate Publication for a Snapshot that already has one in that Environment. Every Gateway Node in the Environment then converges through the same activation path. Do not require a live Gateway preflight and do not select individual Nodes. Each Gateway validates actual runtime compatibility during activation. Never reinterpret an old Snapshot using latest Plugin metadata/version. Rollback may make an older historical Publication current while a newer Latest Publication remains in history; Reconciliation must follow `CurrentVersion`, not the latest Publication. If rollback operation history is required, record it independently from the immutable Publication record.

**Acceptance criteria:**

- Rollback targets an existing, valid Publication for the same Environment and historical Snapshot. An unpublished Snapshot is rejected, and rollback never creates a Publication.
- `CurrentVersion` references the selected historical Publication, and no duplicate Publication is created for the same Environment and Snapshot.
- The selected historical Publication becomes `CurrentVersion` even when a newer Latest Publication exists, and Gateway convergence follows `CurrentVersion` rather than the latest Publication.
- If rollback operation history is required, it is recorded independently from the immutable Publication record.
- Historical Ocelot and Runtime extension artifacts are restored byte-for-byte according to their immutable identity.
- Package versions/digests match the historical lock.
- Gateway Nodes converge to the restored Publication without manual target selection.
- An incompatible activation is rejected on the affected Gateway with clear diagnostics without changing an already successful Publication into Failed.
- Upgrade/configuration-change rollback scenarios are tested, including a missed notification, a late-joining Gateway, an older-than-Latest current Publication, an unpublished-Snapshot rejection, and a rejected duplicate Publication attempt.

## PE-05.08 — Add Snapshot and Publication integration test matrix for Plugins

- **GitHub:** #804.
- **Status:** In progress.
- **Type / Priority:** Testing / P0
- **Dependencies:** PE-05.01–PE-05.07.

**Scope:** The required test matrix is:

1. Duplicate Publication of the same `(Environment, Snapshot)` is rejected, including concurrent attempts and after historical artifacts or Publication details expire under retention.
2. An equivalent Snapshot in a different Environment, including one with the same version number, remains publishable with a distinct Publication identity.
3. Version-only `CurrentVersion` migrates to the exact `PublicationId` using authoritative association data; ambiguous migration fails closed or requires operator resolution. Startup/restart/replacement/scaling then converges to that `CurrentVersion`, including when it references a historical Publication older than the Latest Publication.
4. A missed Pub/Sub notification is recovered by periodic Reconciliation.
5. Stale, duplicate, and reordered notifications converge without applying an obsolete Release.
6. An already-active desired Release is a no-op.
7. Activation failure retains Last Known-Good and retries without failing an already successful Publication.
8. Redis unavailability retains the active Release and retries later.
9. Concurrent startup, notification, and Reconciliation triggers do not overlap or perform unsafe activations.
10. A worker crash after result read/claim does not lose the result; retry succeeds.
11. Duplicate activation-result processing is idempotent.
12. Results correlate to the exact Environment, Snapshot, Publication, and Gateway, including when Snapshot versions repeat across Environments.
13. Rollback targets an existing valid Publication, rejects an unpublished Snapshot, never creates a Publication or duplicate, records rollback history independently if required, and converges a late-joining Node. The selected Publication becomes `CurrentVersion` while a newer Latest Publication remains in history; Reconciliation follows `CurrentVersion`, not the latest Publication. Non-Plugin Snapshot regression remains covered.

**Implementation constraints:**

- Follow the canonical English Architecture and this Backlog; reuse the completed PE-05.05, PE-05.06, and PE-05.07 implementation rather than reimplementing their production paths.
- Exercise real persistence/Redis behavior and the Gateway activation/Reconciliation boundary where required; mocks alone are insufficient evidence for atomicity, crash recovery, concurrency, or cross-node convergence.
- Keep this issue focused on integration-test coverage. Make a production change only for a concrete defect exposed by a required scenario, and keep that fix minimal.
- Do not reintroduce the superseded Capability concept, per-Gateway Publication targeting, mandatory live-inventory preflight, legacy compatibility adapters, or work from PE-02.08, PE-06, or PE-07.

**Acceptance criteria:**

- Required scenarios run in automated CI.
- Tests prove that activation failure and offline Nodes do not fail an already published Release.
- Tests prove exact `PublicationId` identity, version-only migration and fail-closed ambiguity handling, Latest Publication versus historical `CurrentVersion`, that startup/notification/Reconciliation share a safe activation path, and that uniqueness rejects duplicates without blocking a different Environment.
- Legacy Plugin/Snapshot compatibility tests are removed, not preserved through adapters.
- End-to-end evidence includes actual persisted artifacts and Gateway activation results.

---

# EPIC PE-EPIC-06 — Plugin Lifecycle, API & Dashboard Experience

**Goal:** Make Control Plane registration/configuration, Gateway package deployment, Snapshot inclusion, and active Runtime status distinct and understandable.

**Status:** In progress. PE-06.01 is the next implementation item; subsequent API and Dashboard work depends on its lifecycle model.

## PE-06.01 — Separate Control Plane registration from Gateway package deployment and Runtime state

- **GitHub:** #805
- **Type / Priority:** Refactor / P1
- **Dependencies:** PE-03.07 (Gateway inventory/heartbeat), PE-05.03 (immutable Plugin lock and Snapshot identity), PE-05.06 (Environment Publication and CurrentVersion), and PE-05.08 (integration evidence).

**Goal:** Establish a precise Plugin lifecycle model that separates Plugin metadata discovery, Control Plane registration, desired configuration/Activation, and Gateway-reported package/Runtime observations. This is a domain and persistence foundation for PE-06.02 onward, not a Dashboard implementation.

**Architecture authority:** `BitWrite-Plugin-Ecosystem-Architecture-EN.md`, especially §2 (Plugin-first model), §3.1 (registration versus observed Runtime state), §4–5 (Plugin groups and Activation), §8 (Snapshot/Publication), and §9 (Gateway Runtime). Plugin is the only independently managed unit. Do not reintroduce Capability or another independently managed sub-Plugin abstraction.

**Scope:**

1. Inspect the current Plugin Aggregate, Manifest/catalog discovery, registration workflows, Redis persistence, Gateway inventory reports, heartbeat/session fencing, and API DTOs. Map actual fields and transitions before changing the model.
2. Keep these dimensions distinct:
   - **Manifest/catalog metadata:** discovered descriptive package metadata; discovery alone is not Control Plane registration or Gateway deployment.
   - **Control Plane registration:** explicit management record for stable Plugin identity and validated metadata. It does not assert package presence on any Gateway.
   - **Desired configuration and Activation:** governed by the existing PE-04 configuration/Activation model and Environment Snapshot/Publication lifecycle. Do not add a competing Plugin-wide `Enabled` flag.
   - **Gateway package/Runtime observations:** per-Node facts reported by the Gateway, including package presence, Runtime registration, initialization, compatibility, health, and active state for an exact Release.
3. Treat the Gateway inventory dimensions as independent observations, not a forced linear state machine. A package can be present but incompatible; initialized but unhealthy; or compatible but not active in the current Release.
4. Bind every Gateway observation to the exact Gateway Node and its current reporting session/heartbeat. Prevent stale or superseded reports from overwriting newer observations. Preserve observation time/freshness and structured, secret-free diagnostics.
5. Distinguish explicit negative evidence from missing evidence. Missing, expired, or stale reports resolve to Unknown/Stale, never automatically to NotInstalled, Unhealthy, or Inactive.
6. Correlate active Runtime state to exact Publication/Snapshot identity. Do not infer Active from package presence, Control Plane registration, configuration, or Snapshot inclusion.
7. Keep inventory advisory. It must not become a mandatory live preflight, restrict Environment-wide Publication, or change successful Publication status. Each Gateway performs compatibility and activation checks while applying the desired CurrentVersion through the existing PE-05 activation path.
8. Do not expose Install/Deploy/Upgrade package commands in Control Plane unless a separately approved distribution mechanism actually performs them. Registration/configuration operations must have truthful names and semantics.
9. Define the Redis persistence model, indexes/keys, ownership, retention/freshness behavior, concurrency/fencing rules, and a safe transition from current records. Align any legacy cleanup with PE-06.07: no long-lived compatibility adapter; document explicit development reset/manual remediation where required. Never translate a legacy Installed flag into Gateway-reported package presence without evidence.
10. Keep the work limited to domain/application/persistence/API contract foundations and tests. Do not implement PE-06.02 lifecycle endpoint redesign, PE-06.03 catalog UI, PE-06.04 schema editor, PE-06.05 Route/Service editor, or PE-06.06 inventory dashboard here.

**Acceptance criteria:**

- Domain and persistence represent Manifest discovery, Control Plane registration, desired configuration/Activation, and Gateway-observed state as distinct concepts.
- Registration never implies package deployment, initialization, compatibility, health, or active Runtime state.
- Gateway inventory facts are accepted only from authenticated/validated Gateway reports and are scoped to a specific Node/session.
- Stale-session reports cannot overwrite current-session observations; heartbeat freshness is explicit and test-covered.
- Missing/stale evidence is represented as Unknown/Stale; explicit negative observations remain distinguishable.
- Package presence, Runtime registration, initialization, compatibility, health, and Release-specific Active state can be queried independently.
- Active state is correlated to exact Publication/Snapshot identity and cannot be inferred from a package inventory record.
- No parallel Plugin-wide Enabled lifecycle flag or Capability concept is introduced.
- Inventory remains advisory and does not gate Publication or mutate Publication status.
- Redis schema and transition strategy are documented; migration/reset behavior is deterministic, idempotent where applicable, and has no legacy compatibility adapter.
- Unit, persistence/Redis integration, stale-session/fencing, concurrency, and API contract tests cover the state boundaries and invalid transitions.
- Existing Snapshot, Publication, Gateway activation, reconciliation, and rollback behavior remains unchanged.
- Architecture and Backlog terminology is consistent in English and Persian.

**Out of scope:**

- Package repository/distribution implementation or remote package installation.
- New Gateway deployment command workflow.
- Full Plugin Management API redesign (PE-06.02).
- Dashboard/catalog/inventory UI (PE-06.03 and PE-06.06).
- Schema-driven editor (PE-06.04) and Route/Service editor (PE-06.05).
- Legacy cleanup implementation (PE-06.07 / PE-02.08).
- Per-Node Plugin activation overrides or a new deployment target selector.



## PE-06.02 — Correct Plugin management API lifecycle semantics

- **Type / Priority:** Feature / P1
- **Dependencies:** PE-06.01, PE-05.03, PE-05.06.

**Scope:** Define API operations for catalog discovery, registration, enable/disable, configuration, validation, Snapshot inclusion, and operational status. Do not expose package deployment operations the Control Plane cannot perform.

**Acceptance criteria:**

- API names and DTOs distinguish Control Plane registration from Gateway deployment.
- All Plugin references use stable Plugin identity.
- Invalid/disabled/unavailable Plugin states are explicit.
- API responses do not fabricate runtime or health data.

## PE-06.03 — Redesign Plugin catalog UI around Plugin lifecycle and package state

- **Type / Priority:** Feature / P1
- **Dependencies:** PE-06.01, PE-06.02.

**Scope:** Present Plugin packages, Manifest metadata, Plugin group, compatibility, registration/configuration, and availability. Internal Middleware, Handlers, Services, and other components may be shown as descriptive details but are not independent management items.

**Acceptance criteria:**

- A Plugin may display its internal components descriptively, but those components do not have independent lifecycle or activation status.
- Gateway installation/health is not inferred from Control Plane registration.
- Unsupported/incompatible/error states are visible with diagnostics.
- No legacy `IOcelotPlugin` UI model remains.

## PE-06.04 — Implement schema-driven Plugin configuration editor

- **Type / Priority:** Feature / P1
- **Dependencies:** PE-02.03, PE-06.02.

**Scope:** Generate forms where supported, retain safe JSON fallback, explain defaults and precedence, and use secret references.

**Acceptance criteria:**

- UI validation reflects server-side schema validation.
- Invalid configuration is not presented as valid.
- Effective configuration/preview is consistent with Snapshot output.
- Secret values are not exposed in logs or diagnostics.

## PE-06.05 — Update Route/Service editor for Plugin activation and Runtime availability

- **Type / Priority:** Feature / P1
- **Dependencies:** PE-02.06, PE-04.02, PE-04.06, PE-05.04.

**Scope:** Configure ServiceRoute Plugins by stable Plugin ID and approved activation scopes; show Configuration versus Runtime effect, Environment Gateway Node package availability as advisory information, inheritance/override behavior, and effective configuration.

**Acceptance criteria:**

- Only ServiceRoute Plugins can be configured at Service/Route scope; Gateway Plugins remain Gateway-scoped.
- Missing required availability is blocked/invalid; optional omission is explicit.
- Route/Service inheritance and disable semantics match approved PE-04 decisions.
- UI preview matches Snapshot plan resolution.

## PE-06.06 — Add Gateway Plugin inventory and activation status views

- **Type / Priority:** Feature / P1
- **Dependencies:** PE-03.07, PE-05.05, PE-05.06, PE-06.02.

**Scope:** Show Gateway-reported advisory inventory, health/freshness, active Release, effective Plugin activation, and failed activation diagnostics. Activation health and progress are shown independently from Publication status.

**Acceptance criteria:**

- Status comes from Gateway reports and is freshness-aware.
- Installed, registered, initialized, compatible, healthy, and active are distinct.
- Multi-node differences and failed activations are clear without implying that live inventory blocks Publication or that a published Release failed.
- Inventory remains advisory; it is not presented as a Publication prerequisite.

## PE-06.07 — Replace existing Plugin records and Route bindings

- **Type / Priority:** Refactor / P1
- **Dependencies:** PE-02.01, PE-02.02, PE-02.06, PE-05.01, PE-05.03, PE-06.01, PE-06.02.

**Scope:** Replace legacy Plugin persistence/aggregates/bindings with the Plugin Manifest and stable Plugin identity lifecycle model. No data migration or compatibility layer.

**Acceptance criteria:**

- Legacy Plugin records and obsolete secondary binding models have no production path.
- New persistence and API use stable Plugin identity.
- Development reset is explicit where needed; no conversion layer is added.
- Tests use only the replacement model.

---

# EPIC PE-EPIC-07 — Security, Compatibility, Documentation & Release Readiness

**Goal:** Make the Plugin ecosystem safe to operate and practical for third-party developers to adopt.

**Status:** Planned/unverified from supplied material.

## PE-07.01 — Define Plugin trust, signing and provenance policy

- **Type / Priority:** Security / Architecture / P1

**Scope:** Define trusted package sources, publisher identity, digest/signature validation, provenance, audit trail, and trusted in-process code threat model.

**Acceptance criteria:**

- Threat model and trust boundaries are documented.
- Package provenance/digest policy is explicit.
- Signature requirements and failure behavior are defined.
- No claim is made that in-process Plugins are sandboxed.

## PE-07.02 — Add Plugin security boundaries and secret-reference policy

- **Type / Priority:** Security / P1
- **Dependencies:** PE-02.03, PE-05.03. PE-04.07 applies only if the optional Request Context feature is separately approved.

**Scope:** Review host services exposed to Plugins, secret references, request-context data exposure, failure behavior, cancellation, and redaction.

**Acceptance criteria:**

- Public contexts expose only documented privileges/data.
- Secret values never enter Manifest/Snapshot/logs/diagnostics.
- Required security failures are fail-closed.
- Isolation/redaction/authorization tests exist.

## PE-07.03 — Implement structured Plugin diagnostics and audit trail

- **Type / Priority:** Feature / P1
- **Dependencies:** PE-02.02, PE-03.04, PE-03.07, PE-05.05, PE-06.02.

**Scope:** Define stable diagnostic codes and correlate Plugin identity, package version, host, lifecycle stage, Gateway, Snapshot, request/correlation ID, and actor where relevant.

**Acceptance criteria:**

- Cross-host failures can be diagnosed without secret leakage.
- Codes remain stable and are documented.
- Audit records cover relevant registration/configuration/publication/lifecycle events.
- Duplicate/noisy diagnostics are controlled.

## PE-07.04 — Publish Plugin and Ocelot compatibility matrix

- **Type / Priority:** Documentation / Architecture / P1
- **Dependencies:** PE-00.03, PE-03.02, PE-05.04.

**Scope:** Publish exact compatibility dimensions for .NET, Ocelot, BitWrite Control Plane/Gateway, SDK, Manifest, and Plugin contracts. Record the Ocelot `20.0.0` proof limit and `net7.0` package asset / `net10.0` host risk.

**Acceptance criteria:**

- Only exact tested Ocelot package releases are marked supported.
- Ocelot 18.x/19.x are unsupported; 21.x+ is future scope.
- Unverified 20.x releases are not advertised as supported.
- TFM policy is explicit and backed by release evidence.

## PE-07.05 — Write third-party Plugin developer documentation

- **Type / Priority:** Documentation / P1
- **Dependencies:** PE-01.07, PE-04.05, PE-05.05.

**Scope:** Document Plugin categories, Plugin Manifest authoring, configuration schema/contributions, Runtime lifecycle/activation, Incoming Request Context, packaging, customer Gateway integration, Snapshot/Publication, diagnostics, compatibility, security, and rollback.

**Acceptance criteria:**

- External developer can follow documentation without internal source access.
- All samples compile from public packages.
- Package/API names match published artifacts.
- Legacy adapter/compatibility paths are not documented.

## PE-07.06 — Provide complete sample Plugin projects

- **Type / Priority:** Samples / P1
- **Dependencies:** PE-02.07, PE-04.03, PE-04.04, PE-04.05.

**Scope:** Provide independent Configuration-only, Runtime-only, and Hybrid Plugin samples; Hybrid samples may contain multiple internal components. Include native Ocelot examples where custom Runtime behavior is unnecessary.

**Acceptance criteria:**

- Samples build in CI from public package artifacts.
- Each sample has README and configuration examples.
- At least one sample runs in a customer-owned Gateway and exercises the Snapshot path.

## PE-07.07 — Add end-to-end third-party Plugin adoption test

- **Type / Priority:** Testing / P1
- **Dependencies:** PE-04.05, PE-05.01–PE-05.08, PE-06.02.

**Scope:** Automate external package build, customer Gateway reference/registration, Control Plane registration/configuration, Snapshot, Publication, Runtime execution, incompatible package rejection, and rollback.

**Acceptance criteria:**

- Full external developer journey is reproducible in CI.
- No internal product project reference is used by external sample.
- Success, validation failure, Gateway incompatibility, and rollback paths are tested.

## PE-07.08 — Add CI quality gates and NuGet release workflow

- **GitHub:** #819 is referenced by the supplied SDK packaging note for release readiness; verify exact ownership before mapping this task to that issue.
- **Status:** Preview package validation/CI workflow implemented; full stable-release policy remains to be verified.
- **Type / Priority:** Build / Release / P1

**Scope:** Validate public package contents, dependency boundaries, contract/API compatibility, unit/integration/sample tests, provenance/signing policy, prerelease/stable publishing, and documentation/version alignment.

**Acceptance criteria:**

- Required CI gates block invalid package/release changes.
- Clean external consumers restore/build published artifacts.
- Prerelease versions are immutable.
- Stable release is gated by compatibility, security, sample, and end-to-end evidence.

---


# EPIC PE-EPIC-08 — Independent Plugin Package Installation & Runtime Loading

**Goal:** Import a signed NuGet Plugin package and activate it in an already deployed Gateway Host without a compile-time Plugin reference or Host rebuild.

**Priority:** P0. This Epic closes the gap between the approved Plugin-first Architecture and the current compile-time-only Runtime catalog.

**Architecture authority:** The canonical Plugin Ecosystem Architecture and the approved Version 1 contract in `plugin-package-resolution-and-runtime-loading-design.md`. Reuse Plugin identity, Plugin Lock, Snapshot/Publication, Request Gate, Runtime lifecycle, and Gateway inventory. Do not introduce Capability, a second activation path, an Agent/Sidecar, arbitrary DLL scanning, or speculative abstractions.

## PE-08.01 — Import and store immutable Plugin packages in the Control Plane

- **Type / Priority:** Feature / P0
- **Dependencies:** PE-01.07, PE-06.02, PE-07.01.

**Scope:** Add the minimum Control Plane package-import and internal-repository path. Accept a local `.nupkg`, inspect its archive and Version 1 metadata without executing code, validate package/Manifest identity and compatibility metadata, calculate SHA-256 over the complete package bytes, and persist immutable metadata and bytes using existing database/storage capabilities. Expose only authenticated operations needed to import/list and retrieve exact package content. Prevent removal while retained Snapshots/Publications reference a package.

**Acceptance criteria:**

- A valid package imports without contacting an external feed.
- Invalid layout, identity/version mismatch, malformed metadata, and unsafe archive paths are rejected.
- Exact original package bytes and SHA-256 are retained immutably.
- Package metadata is queryable by Plugin ID, package version, and digest.
- Retained Snapshot/Publication references cannot be broken by package deletion.
- No separate mandatory repository service or public NuGet V3 feed is introduced.

## PE-08.02 — Enforce Plugin publisher trust and package integrity

- **Type / Priority:** Security / P0
- **Dependencies:** PE-07.01, PE-08.01.

**Scope:** Implement NuGet author-signature verification and publisher trust for imported and Gateway-retrieved packages. Pre-trust the BitWrite Official Publisher. Support the minimal explicit third-party certificate fingerprint review/approval and audit workflow. Keep signature verification separate from SHA-256 comparison. Gateway verification is mandatory and uses local trust material.

**Acceptance criteria:**

- Unsigned packages and packages signed by untrusted publishers cannot be imported for executable use or loaded.
- Officially signed packages work without customer onboarding.
- Third-party trust requires explicit administrator approval after fingerprint verification; certificate import alone does not grant trust.
- Private signing keys are never accepted or stored.
- Gateway independently verifies publisher signature/trust and exact Snapshot Plugin Lock digest before loading.
- Trust changes and approvals are audited; failures are fail-closed with secret-free diagnostics.

## PE-08.03 — Resolve, cache, verify, and load independent Plugin packages in Gateway Runtime

- **Type / Priority:** Feature / P0
- **Dependencies:** PE-03.07, PE-05.03, PE-05.05, PE-08.01, PE-08.02.

**Scope:** Replace compile-time-only registration as the production installation path with exact Plugin Lock resolution. Retrieve or reuse verified cached bytes, validate compatibility and the approved `bitwrite/runtime.json` descriptor, load only its declared entry assembly/type through one isolated `AssemblyLoadContext` per Plugin package, share Host contracts from the Host context, and instantiate the declared `IRuntimePlugin` using its public parameterless constructor. Reuse existing lifecycle and extension registration contracts. No scanning, runtime NuGet restore, native dependencies, package-to-package private assembly sharing, or factory abstraction in Version 1.

**Acceptance criteria:**

- An independently built Plugin loads without a Gateway Host ProjectReference or rebuild.
- Only Plugins in the selected Snapshot Plugin Lock are loaded; installed inactive packages remain unloaded.
- Package bytes, signature/trust, descriptor, compatibility, and dependency closure are validated before executing Plugin code.
- Private managed dependencies resolve from the package; Host-shared contracts preserve type identity.
- Missing, corrupt, untrusted, or incompatible packages fail closed.
- Gateway reports exact Plugin/package/digest and Publication/Snapshot observations.

## PE-08.04 — Integrate package activation with the existing Release lifecycle and prove the vertical path

- **Type / Priority:** Integration / Testing / P0
- **Dependencies:** PE-05.05, PE-05.06, PE-05.07, PE-08.01–PE-08.03.

**Scope:** Connect Plugin Lock resolution and Runtime loading to the existing single PE-05.05 activation path. Prepare and verify required packages before active-state switch where practical; preserve Last Known Good on failure; support startup/reconciliation and historical rollback through the same path. Prove the complete flow with one Official sample Plugin package and two Gateway Nodes.

**Acceptance criteria:**

- Import, registration, Activation, Snapshot, Publication, retrieval, verification, loading, and execution work end to end.
- Gateway Host binary remains unchanged when the sample Plugin is added or updated.
- Two Gateway Nodes converge to the same exact package version and digest.
- Retrieval, signature/digest, compatibility, or initialization failure leaves Last Known Good active.
- Rollback retrieves exact historical package bytes and uses the same activation path.
- Ordinary activation does not require an unexpected Gateway restart; any proven exceptional restart is detectable before activation.
- Unit, integration, and end-to-end tests cover success and required fail-closed cases.

## 6. Cross-Epic sequencing and readiness gates

### Gate 1 — Public contracts and configuration foundation

- PE-00 and PE-01 are accepted.
- PE-02.01–PE-02.06 are revalidated and required implementation complete before Plugin-aware Snapshot generation is finalized.
- Configuration output is proven against exact Ocelot `20.0.0` behavior.

### Gate 2 — Gateway Runtime foundation

- PE-03.01–PE-03.07 remain green.
- Gateway reports truthful inventory and lifecycle/health facts.
- No PE-04 work regresses PE-03.05 supported pipeline stages or PE-03.06 auth/handler behavior.

### Gate 3 — Runtime composition and request context

- PE-04.02 architecture decisions are closed and PE-00.05 has stabilized the source against those decisions.
- PE-04.06 effective activation plans and route-aware dispatcher are implemented and tested.
- PE-04.07 is explicitly optional/deferred and is not a Gate 3 completion requirement. Aggregate tests required for PE-04.06 validate Route.Key-based dispatch only; they do not imply adoption of a shared Request Context contract.
- PE-04.03/04.04 examples must not begin until the foundations they consume are accepted.

### Gate 4 — Immutable release lifecycle

- PE-05.01 through PE-05.06 implement and test the artifact, lock, validation, Environment-wide publication, direct `PublicationId` CurrentVersion identity and version-only migration, unique Snapshot association that survives retention, shared convergence path, periodic Reconciliation, reliable activation results, and atomic Gateway release activation.
- PE-05.07/05.08 prove rollback and integration behavior, including environment-wide convergence to `CurrentVersion`, existing-Publication rollback targeting, Latest-versus-current distinction, and uniqueness preservation.

### Gate 5 — Operator and third-party readiness

- PE-06 state/API/UI consume authoritative backend/Gateway facts.
- PE-07 security, compatibility, docs, samples, external journey, and CI gates are complete before stable release.

### Cross-epic dependencies

- PE-02.03 and PE-02.06 precede reliable Snapshot validation.
- PE-03.07 supplies advisory inventory and activation facts; it is not a Publication prerequisite.
- Completed PE-00.05 (#847) and PE-04.02 decision closure (#793) are prerequisites for PE-04.06 (#845); PE-04.07 (#846) remains optional and deferred.
- PE-04.06 precedes Plugin samples that depend on scoped execution; PE-04.07 remains optional and must be justified by a concrete use case.
- PE-05.02 owns unified pending-change tracking and consistent configuration-revision capture; PE-04.06 (#845) consumes that immutable capture contract and defines the stable immutable Execution Plan contract. PE-04.06 (#845) must precede PE-05.01 (#797), which serializes the plan into the Snapshot format. PE-05.01 precedes Snapshot composition.
- PE-05.03 precedes complete validation and activation. PE-05.05 precedes PE-05.06 because Reconciliation must consume the shared activation path; PE-05.06 precedes PE-05.07 so environment-wide rollback reuses the same publication/convergence semantics, targets an existing Publication, preserves the unique Snapshot-to-Publication association across retention, and distinguishes historical `CurrentVersion` from the Latest Publication.
- PE-02.08 is the final legacy cleanup gate and may not absorb unfinished owner issue scope.
- PE-07 release readiness depends on the end-to-end Plugin journey, not only unit tests.
- PE-08 owns executable package import, trust/integrity enforcement, exact Gateway package resolution/loading, and integration with the existing PE-05.05 activation path. PE-07.01 defines trust policy; PE-08.02 implements it. PE-08.04 proves installation without a Gateway Host rebuild.

---

## 7. Items introduced or changed by this consolidation

1. PE-EPIC-04 is focused on Plugin-level Runtime composition, scope-aware activation, and optional Incoming Request Context; Consumer and Rate Limiting remain examples only.
2. PE-04.01 remains historically merged; its obsolete composition parts were reconciled against the Plugin-first target by completed PE-00.05 (#847). Preserve the historical PR and do not repeat that cleanup.
3. PE-04.02 closes the Plugin-first architecture decisions. The old global Provider/Consumer graph and PreAuthorization-only execution assumptions are not target requirements.
4. PE-00.05 (#847) completed the mandatory source-stabilization work for the Plugin-first architecture, including reconciliation of the merged PE-04.01 implementation. PE-04.06 (#845) owns effective Plugin activation plans and route-aware dispatch.
5. PE-04.07 remains an optional evaluation item for typed Incoming Request Context and Aggregate-safe logical request lifetime.
6. PE-04.03 and PE-04.04 remain examples/consumers, not the architecture's center; their dependencies are moved behind the generic foundations.
7. PE-05 terminology distinguishes Snapshot/Publication release activation from per-request Plugin execution selection.
8. PE-06 Route/Service editor scope now depends on approved runtime activation semantics and stable Plugin identity.
9. PE-07.08 records that preview packaging validation exists; stable release readiness remains a distinct gate.
10. All requirements based on the superseded secondary abstraction are removed from the target model. Source removal/replacement is owned by PE-00.05; those requirements are not valid implementation targets.
11. PE-04.06 (#845) is decomposed into seven ordered implementation tasks under one parent issue; Ocelot Aggregate feasibility is the mandatory first gate. PE-05.02 owns consistent revision capture, while #845 consumes its contract. The compile-time-only Plugin catalog is explicitly recorded as insufficient for the Architecture requirement of installation without Gateway Host rebuild; arbitrary DLL scanning remains prohibited.
12. PE-05.06 (#802) is re-scoped from mandatory live Gateway inventory preflight to Environment-wide Publication, direct `PublicationId` `CurrentVersion` identity with version-only migration, the unique Snapshot-to-Publication association preserved across retention, Latest-versus-current semantics, Gateway Reconciliation, and reliable activation-result processing. This is the smallest coherent replacement: it retains the existing open issue and does not create a duplicate task. PE-05.07 and PE-05.08 are re-scoped to the same Environment-wide Publication, existing-Publication rollback targeting, retention-safe uniqueness, historical-versus-Latest convergence, and the same migration/identity model.

The current GitHub mapping is: PE-00.05 #847 (completed through PR #848); PE-04.02 #793; PE-04.06 #845; PE-04.07 #846 (deferred); PE-05.01 #797; PE-05.06 #802 (re-scope proposed); PE-05.07 #803; PE-05.08 #804. Preserve historical issue/PR references. The required dependency order is PE-04.06 (#845) before PE-05.01 (#797); #797 must not have a hard dependency on deferred #846. PE-05.05 #801 is completed through PR #857 and precedes the re-scoped PE-05.06.

## 8. Consolidation inventory — Plugin documents only

| Source document | Treatment in this Backlog / Architecture | Standalone disposition after replacement |
|---|---|---|
| `BitWrite-Plugin-Ecosystem-Architecture-and-Implementation-Blueprint.md` | Target architecture consolidated into Architecture; delivery tasks consolidated here | Replace |
| `BitWrite-Plugin-Ecosystem-GitHub-Issue-Backlog.md` | Rebuilt as this canonical Backlog with updated PE-04 and known completion state | Replace |
| `0001-plugin-sdk-package-boundaries.md` (ADR-0001) | Package boundaries/dependency graph merged into Architecture §6 | Remove standalone; retain decision |
| `0002-ocelot18-extension-points.md` (ADR-0002) | Exact Ocelot 20.0.0 findings merged into Architecture §9.4 and compatibility gates; historical Ocelot 18 sections are not retained | Remove standalone; do not retain as an active decision |
| `0003-plugin-lifecycle-compatibility-and-replacement.md` (ADR-0003) | Lifecycle, compatibility, direct replacement, required/optional semantics merged into Architecture §§7, 13–14 | Remove standalone; retain decision |
| ADR-0004 | Historical secondary-identity decision is superseded by Plugin-only identity | Remove standalone; do not retain as an active decision |
| `plugin-configuration-contribution-model.md` | Configuration targets, precedence, contributions, conflicts merged into Architecture §8 | Remove standalone |
| `plugin-configuration-schema-validation.md` | Schema dialect, validation points, diagnostics merged into Architecture §8.2 | Remove standalone |
| `plugin-sdk-packaging-and-prerelease-feed.md` | Package version sources, preview pack/validation/CI workflow merged into Architecture §6.3–§6.4 and PE-01.07/PE-07.08 | Remove standalone after reconciliation |
| `pe-00.03-ocelot-20.0.0-verification-report.md` | Ocelot `20.0.0` proof findings and limitations merged into Architecture §9.4 and compatibility/release gates | Remove standalone only after retaining any required raw test logs/proof artifacts elsewhere |
| `plugin-ecosystem-baseline-revalidation.md` | Historical baseline evidence summarized in Architecture §1.3 and PE-00.01 | Remove as an active planning document |
| Historical Runtime composition audit | Findings reconciled against the Plugin-only Architecture; obsolete secondary abstraction is explicitly rejected | Remove as an active planning document |
| `pe-04.02-independent-architecture-investigation-and-decision-closure.md` | Current valid findings folded into Runtime composition/Context model; prior global graph/PreAuthorization recommendation superseded | Remove standalone |
| `pe-04.02-request-scoped-shared-context-implementation-report.md` | Retained only as evidence of unmerged experimental implementation and its limitations; not normative target | Remove standalone after code/worktree is reviewed and its disposition is explicit |

### 8.1 Uploaded documents explicitly outside this consolidation

These documents are not Plugin Ecosystem sources and must remain unchanged:

- `BitWrite-User-Management-Architecture-v1.0.md`
- `BitWrite-Permission-Catalog-and-Authorization-Model-v1.1.md`
- `P-GATE-2-Endpoint-Permission-Mapping-v1.0.md`
- `User-Management-UI-Issues-Backlog.md`
- `MFA-Architecture-Readiness-T16.md`

---

## 9. Backlog completion criteria

The Plugin Ecosystem Backlog is ready for implementation when:

- [ ] Current source and GitHub issue states have been revalidated without modifying user-owned work.
- [ ] PE-04.02 product decisions are closed or explicitly deferred with no ambiguity for downstream work.
- [x] PE-04.06 (#845) scope and PE-05.01 (#797) ownership boundary are mapped; PE-04.07 (#846) remains explicitly deferred and optional.
- [ ] No task requires a generic Provider/Consumer graph as a default collaboration model.
- [ ] Plugin Runtime component activation is distinct from Lifecycle and Snapshot release activation.
- [ ] All dependencies are acyclic and every task has observable acceptance criteria.
- [ ] Existing completed work is not reimplemented.
- [ ] Unverified statuses are reconciled against actual source/tests before implementation starts.
- [ ] User/IAM documents remain outside this Plugin-only consolidation.
- [ ] No repository implementation work is implied by this document alone.

