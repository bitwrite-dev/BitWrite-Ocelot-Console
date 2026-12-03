# ADR-0001: Plugin SDK Package Boundaries and Dependency Graph

| Field | Value |
| --- | --- |
| Status | **Accepted — approved by product owner on 2026-12-02** |
| Date | 2026-12-02 |
| Issue | #768 (PE-00.02), parent Epic #759 |
| Owners | Plugin Platform (contract packages), Gateway Integration (`Gateway.Ocelot`), SDK/API (`SDK`) |
| Related | Blueprint §2, §4.3, §4.4, §6.3, §8.1, §8.2; PE-00.01 report `documents/plugin-ecosystem-baseline-revalidation.md` |
| Supersedes | None |

## 1. Context

The approved architecture requires two distinct execution hosts and a shared Plugin identity/manifest model:

- **Control Plane Host** — BitWrite Ocelot Console (Domain, Application, Infrastructure, API, existing Runtime adapters).
- **Gateway Host** — the customer's Ocelot application plus the BitWrite Gateway integration package.

Third-party Plugin authors must be able to build Plugins without referencing the product Domain, Application, Infrastructure, API, Redis persistence, or Control Plane API DTOs (Blueprint §2, §4.3, §6.3).

Current repository state relevant to this decision:

- No public Plugin authoring packages exist yet.
- `BitWrite.OcelotConsole.SDK` is the Management API client. It currently has a **ProjectReference to Domain** (`src/BitWrite.OcelotConsole.SDK/BitWrite.OcelotConsole.SDK.csproj:4`) but no source file uses Domain types; the reference is unused and must be removed before publishing.
- The Rate Limiting sample references Domain directly (`Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/BitWrite.OcelotConsole.Plugin.RateLimiting.csproj:17`), so it is not yet a public-contract Plugin.
- `src/BitWrite.OcelotConsole.Runtime` contains **Control Plane runtime adapters**, not the Gateway integration. It is easy to confuse with the future Gateway Runtime package.
- Gateway nodes reference Ocelot `18.0.0` and StackExchange.Redis directly (`nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj:28`); no BitWrite Gateway integration package is referenced.
- A DFS cycle check over all 19 current `.csproj` files found **0 dependency cycles**.

This ADR fixes the package set, responsibility boundaries, dependency direction, ownership, versioning, and enforcement mechanism. It does not implement the packages; implementation starts with PE-01.01 (#771).

## 2. Decision

Adopt **five independently versioned packages**, preserving the boundaries in Blueprint §4.3. Do **not** create additional micro-packages for manifest, capability descriptors, diagnostics, schemas, or shared primitives; those types live inside the five packages.

| Package | Audience | Responsibility | Direct package/project dependencies |
| --- | --- | --- | --- |
| `BitWrite.OcelotConsole.Plugin.Abstractions` | Plugin authors (Configuration and Runtime), both hosts | Stable Plugin identity, manifest, capability descriptors, host/scope semantics, compatibility and dependency metadata, diagnostic codes, shared configuration metadata shapes | **BCL only** |
| `BitWrite.OcelotConsole.Plugin.Configuration` | Control Plane Configuration Plugin authors | `IConfigurationPlugin`, `IConfigurationCapability`, contribution context, schema/validation contracts, contribution results, form metadata as data | `Plugin.Abstractions` + BCL (`System.Text.Json`) |
| `BitWrite.OcelotConsole.Gateway.Abstractions` | Gateway Runtime Plugin authors | `IRuntimePlugin`, `IRuntimeCapability`, gateway/capability/request context abstractions, lifecycle, diagnostics, service-registration abstraction, ordering metadata | `Plugin.Abstractions` + BCL |
| `BitWrite.OcelotConsole.Gateway.Ocelot` | Gateway owners/hosts (**not** Plugin authors) | `AddBitWriteGateway`, `AddBitWritePlugin<T>`, Ocelot 18 integration, DI registration, startup validation, runtime inventory, extension-config loading, deterministic activation | `Plugin.Abstractions`, `Gateway.Abstractions`, Ocelot `18.0.0`, ASP.NET Core/DI/Logging/Configuration |
| `BitWrite.OcelotConsole.SDK` | Management API client consumers | HTTP clients, authentication, request/response DTOs, DI registration for the Control Plane Management API | BCL + `Microsoft.Extensions.DependencyInjection`, `.Http`, `.Logging.Abstractions`, `.Options`; **no Plugin/Gateway/product references** |

### 2.1 Boundary decisions

1. **Five packages is the deliberate "smaller set."** The alternatives are worse:
   - A single package would force Configuration-only Plugins to take Gateway/ASP.NET/Ocelot dependencies, and would force Runtime Plugins to take Control Plane configuration types.
   - Splitting manifest, capabilities, diagnostics, and schemas into separate packages would multiply version coordination without adding a real isolation boundary.
2. **`Plugin.Abstractions` is the only package shared by both Plugin categories.** It is the root contract package and must stay dependency-free (BCL only). It must not reference DI, Logging, ASP.NET Core, Ocelot, Redis, or any product project.
3. **`Plugin.Configuration` and `Gateway.Abstractions` are siblings.** Neither references the other. A Hybrid Plugin references both.
4. **`Gateway.Ocelot` is a host integration package, not an authoring package.** Plugin authors must not reference it; it exists so a Gateway owner can add BitWrite integration to an existing Ocelot 18 application.
5. **`SDK` remains the Management API client and stays distinct from Plugin authoring.** It must not reference `Plugin.Abstractions`, `Plugin.Configuration`, `Gateway.Abstractions`, or `Gateway.Ocelot`. If Management DTO duplication becomes a problem later, a separate `Management.Contracts` package may be considered; referencing Domain is never the solution.
6. **Product projects may reference public packages; public packages must never reference product projects.** This is the one-way dependency rule.
7. **`src/BitWrite.OcelotConsole.Runtime` remains a Control Plane adapter project.** It is not the Gateway integration. Its name/role must be clarified or renamed (PE-00.04 / PE-01.06) to avoid confusion with `Gateway.Ocelot`.
8. **`Gateway.Abstractions` exposes host-neutral abstractions.** It must not expose `HttpContext`, `ILogger`, `IServiceCollection`, or Ocelot types directly. `Gateway.Ocelot` adapts ASP.NET Core/Ocelot/DI to those abstractions. This keeps the Runtime authoring contract stable across Ocelot versions.
9. **`Plugin.Abstractions` contains configuration metadata shapes; `Plugin.Configuration` contains Control Plane contribution execution contracts.** This preserves the Blueprint §4.3 split without duplicating identity/manifest types.

## 3. Package responsibility matrix

### 3.1 Public authoring packages

| Concern | `Plugin.Abstractions` | `Plugin.Configuration` | `Gateway.Abstractions` |
| --- | --- | --- | --- |
| Plugin identity / stable ID | **Owns** | Consumes | Consumes |
| Package/manifest version | **Owns** | Consumes | Consumes |
| Capability descriptor / stable capability key | **Owns** | Consumes | Consumes |
| Host target (`ControlPlane`, `GatewayRuntime`) | **Owns** | Consumes | Consumes |
| Configuration scope / execution scope | **Owns** | Consumes | Consumes |
| Capability dependency/order metadata | **Owns** | Consumes | Consumes |
| Compatibility metadata | **Owns** | Consumes | Consumes |
| Diagnostic codes / structured diagnostic payload | **Owns** | Uses | Uses |
| Configuration contribution contracts | Metadata only | **Owns** | — |
| Schema/validation contracts | Reference shapes | **Owns** | — |
| Dashboard form metadata | — | **Owns (data only)** | — |
| Runtime capability contracts | — | — | **Owns** |
| Gateway/capability/request context | — | — | **Owns** |
| Runtime lifecycle/diagnostics | — | — | **Owns** |
| Service registration abstraction | — | — | **Owns** |
| Ocelot types | **Forbidden** | **Forbidden** | **Forbidden** |
| ASP.NET Core types | **Forbidden** | **Forbidden** | **Forbidden** |
| Redis types/key names | **Forbidden** | **Forbidden** | **Forbidden** |
| Product Domain/Application/Infrastructure/API types | **Forbidden** | **Forbidden** | **Forbidden** |

### 3.2 Host integration and management packages

| Concern | `Gateway.Ocelot` | `SDK` |
| --- | --- | --- |
| Ocelot 18 pipeline integration | **Owns** | — |
| `AddBitWriteGateway` / `AddBitWritePlugin<T>` | **Owns** | — |
| DI registration and startup validation | **Owns** | — |
| Runtime inventory/capability reporting | **Owns** | — |
| Extension-config loading | **Owns** | — |
| Deterministic activation order | **Owns** | — |
| Management API HTTP client | — | **Owns** |
| Management auth/token handling | — | **Owns** |
| Management request/response DTOs | — | **Owns** |
| Plugin authoring contracts | Consumes | **Forbidden** |
| Product Domain/Application/Infrastructure/API | **Forbidden** | **Forbidden** |
| Redis persistence | **Forbidden** | **Forbidden** |
| Ocelot package | `18.0.0` (required) | **Forbidden** |

## 4. Dependency graph

### 4.1 Target graph (allowed edges only)

```mermaid
graph TD
    PA["Plugin.Abstractions<br/>(BCL only)"]
    PC["Plugin.Configuration"]
    GA["Gateway.Abstractions"]
    GO["Gateway.Ocelot<br/>(Ocelot 18.0.0)"]
    SDK["SDK<br/>(Management API client)"]
    CP["Control Plane Host<br/>Domain/Application/Infrastructure/API/Runtime"]
    GH["Gateway Host<br/>nodes/ocelot.gateway.node-*"]
    PL["Plugins & Samples"]

    PC --> PA
    GA --> PA
    GO --> PA
    GO --> GA
    CP --> PA
    CP --> PC
    GH --> PA
    GH --> GA
    GH --> GO
    PL --> PA
    PL --> PC
    PL --> GA
```

`SDK` is intentionally disconnected from the Plugin/Gateway graph. The Control Plane Host is a collective label for the product projects; the finer-grained product edges are in §5.

### 4.2 Text view and topological order

```text
Plugin.Abstractions                 (root; no public-package dependencies)
├── Plugin.Configuration            (Control Plane authoring)
├── Gateway.Abstractions            (Gateway authoring)
│   └── Gateway.Ocelot              (host integration; also -> Ocelot 18.0.0)
├── Control Plane Host              (Domain -> Application -> Infrastructure -> Runtime -> API)
└── Plugins & Samples               (Configuration, Runtime, Hybrid)

SDK                                 (independent Management API client)
Gateway Host                        -> Gateway.Ocelot + Gateway.Abstractions + Plugin.Abstractions
```

A valid topological order is:

```text
Plugin.Abstractions
Plugin.Configuration
Gateway.Abstractions
Gateway.Ocelot
SDK
Domain
Application
Infrastructure
Runtime
API
Gateway Host
Plugins & Samples
```

### 4.3 Cycle verification

- **Current repository:** DFS over 19 `.csproj` files, following `<ProjectReference>` edges, found **0 cycles**.
- **Target graph:** acyclic by construction; the topological order above proves it.
- **Rule:** no new edge may create a cycle. CI enforcement is described in §9.
- The temporary verification script is `/tmp/opencode/check_project_cycles.py`; it is not committed.

## 5. Reference matrix

Symbols:

- **A** — allowed direct reference.
- **T** — allowed transitively; direct reference is unnecessary.
- **X** — forbidden.
- **—** — self / not applicable.
- **E** — test-only exemption; production projects must not reference test projects.

Rows are consumers; columns are dependencies.

| Consumer ↓ / Dependency → | PA | PC | GA | GO | SDK | Domain | App | Infra | API | Runtime | Gateway Host | Plugins/Samples |
| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
| `Plugin.Abstractions` (PA) | — | X | X | X | X | X | X | X | X | X | X | X |
| `Plugin.Configuration` (PC) | A | — | X | X | X | X | X | X | X | X | X | X |
| `Gateway.Abstractions` (GA) | A | X | — | X | X | X | X | X | X | X | X | X |
| `Gateway.Ocelot` (GO) | A | X | A | — | X | X | X | X | X | X | X | X |
| `SDK` | X | X | X | X | — | X | X | X | X | X | X | X |
| `Domain` | A | X | X | X | X | — | X | X | X | X | X | X |
| `Application` | A | A | X | X | X | A | — | X | X | X | X | X |
| `Infrastructure` | A | A | X | X | X | A | A | — | X | X | X | X |
| `API` | A | A | X | X | X | A | A | A | — | A | X | X |
| `Runtime` (Control Plane adapters) | A | A | X | X | X | A | A | A | X | — | X | X |
| Gateway Host (`nodes/*`) | A | X | A | A | X | X | X | X | X | X | — | X |
| Plugins & Samples | A | A | A | X | X | X | X | X | X | X | X | — |
| Tests | E | E | E | E | E | E | E | E | E | E | E | E |

### 5.1 Explicit forbidden edges

The following are hard failures, not style preferences:

1. Any public package (`PA`, `PC`, `GA`, `GO`) → any product project (`Domain`, `Application`, `Infrastructure`, `API`, `Runtime`, `Migration`).
2. Any public package → Redis/StackExchange.Redis, Ocelot (except `GO`), or ASP.NET Core (except `GO`).
3. `SDK` → `PA`, `PC`, `GA`, `GO`, or any product project.
4. `Plugins & Samples` → `GO`, `SDK`, or any product project.
5. `Domain` → `PC`, `GA`, `GO`, `SDK`.
6. `Application` / `Infrastructure` / `API` / `Runtime` → `GA`, `GO`, `SDK`.
7. `Gateway Host` → `PC`, `SDK`, or any product project. The Gateway host may keep its existing Control Plane/Redis client for registration and snapshot retrieval, but `Gateway.Ocelot` and Plugin contracts must not depend on Redis persistence.
8. Any production project → any test project.
9. Any edge that introduces a cycle.

### 5.2 Clarifications

- `Gateway Host` may reference `Plugin.Abstractions` directly for manifest/inventory types, or obtain it transitively via `Gateway.Abstractions`; both are acceptable. The matrix marks the direct reference as allowed.
- `Gateway.Ocelot` may reference `Plugin.Abstractions` directly because its public registration API exposes manifest/capability types.
- `Migration` is a host tool and is intentionally omitted from the matrix; it may reference `Domain`/`Infrastructure`, but no public package may reference it.
- Test projects may reference anything for test purposes, including sample Plugins. They must never be referenced by production projects.

## 6. Versioning and compatibility

All five packages use **SemVer 2.0.0** and target **`net10.0`**. Initial public releases are `1.0.0-preview.N`; `1.0.0` is declared only after contract review and package validation.

| Package | Version policy | Dependency range | Compatibility notes |
| --- | --- | --- | --- |
| `Plugin.Abstractions` | Major = breaking contract; minor = additive; patch = fix/docs | BCL only | Manifest schema version and capability contract version are **independent** of the package version |
| `Plugin.Configuration` | Same SemVer policy | `Plugin.Abstractions [1.0.0,2.0.0)` during 1.x | Major bump when its own contract or `Plugin.Abstractions` major changes |
| `Gateway.Abstractions` | Same SemVer policy | `Plugin.Abstractions [1.0.0,2.0.0)` during 1.x | Ocelot-agnostic; must not change for Ocelot minor versions |
| `Gateway.Ocelot` | `1.x` targets Ocelot `18.x`; `2.x` targets Ocelot `19.x`; breaking integration changes also require a major bump | `Gateway.Abstractions [1.0.0,2.0.0)`, Ocelot `[18.0.0,19.0.0)` | Supported Ocelot range must be backed by automated compatibility tests |
| `SDK` | Independent `1.x`; major bump for breaking Management API client changes | No Plugin/Gateway/product references | Versioned independently of Plugin packages |

### 6.1 Version dimensions

Do not conflate these dimensions (Blueprint §8.1):

1. Plugin package version.
2. Plugin Manifest schema version.
3. Plugin capability contract version.
4. BitWrite Plugin SDK version.
5. BitWrite Control Plane version.
6. BitWrite Gateway Integration version.
7. .NET target framework.
8. Ocelot version.

Compatibility is checked across the relevant dimensions. The published compatibility matrix is PE-07.04 (#815).

### 6.2 Contract quality requirements

Public packages must:

- Use stable public namespaces and XML documentation.
- Enable nullable reference types and treat warnings as errors.
- Avoid leaking internal Domain entities, Redis keys, persistence models, or Control Plane API DTOs.
- Use `CancellationToken` for asynchronous operations.
- Document lifetime, thread-safety, and disposal semantics.
- Avoid mutable global static state and hidden synchronous blocking.
- Include actionable diagnostics with Plugin ID, capability ID, stage, and reason without secrets.
- Avoid `HttpContext`, `ILogger`, `IServiceCollection`, and Ocelot types in `Plugin.Abstractions`, `Plugin.Configuration`, and `Gateway.Abstractions`.

### 6.3 Deprecation policy

- At least one minor release of warning before removing a public API.
- Use `[Obsolete]` with an actionable message and document the replacement.
- No silent breaking changes in a minor or patch release.
- Package validation (`EnablePackageValidation`) and API compatibility checks are required before publishing.

## 7. Ownership

| Area | Owner | Responsibilities |
| --- | --- | --- |
| `Plugin.Abstractions`, `Plugin.Configuration`, `Gateway.Abstractions` | Plugin Platform | Contract design, SemVer, XML docs, API review, compatibility policy |
| `Gateway.Ocelot` | Gateway Integration | Ocelot 18 adapter, pipeline ordering, startup validation, compatibility tests |
| `SDK` | SDK/API | Management API client, independent versioning, no Plugin/Gateway dependencies |
| Control Plane host (`Domain`, `Application`, `Infrastructure`, `API`, `Runtime`) | Control Plane | Implement/consume public contracts; no reverse dependencies |
| Gateway hosts (`nodes/*`) | Gateway Integration/Platform | Reference `Gateway.Ocelot`; compile-time registration; inventory reporting |
| CI/release | Platform | Package validation, dependency checks, NuGet publishing, provenance |

If a single team owns all areas, the roles still apply: any change to a public contract or package dependency requires review by the named contract owner.

## 8. Current-state gaps and migration mapping

| Gap | Current evidence | Target | Task |
| --- | --- | --- | --- |
| No public Plugin packages | `src/` has no `Plugin.Abstractions`, `Plugin.Configuration`, `Gateway.Abstractions`, or `Gateway.Ocelot` | Create the five packages | PE-01.01 #771, PE-01.04 #774, PE-01.05 #775, PE-03.01 #785, PE-03.02 #786 |
| Manifest/identity/capability types live in Domain | `src/BitWrite.OcelotConsole.Domain/Plugins/*` | Move public shapes to `Plugin.Abstractions`; keep host adapters | PE-01.01 #771, PE-01.02 #772, PE-01.03 #773, PE-02.01 #778 |
| SDK references Domain | `src/BitWrite.OcelotConsole.SDK/BitWrite.OcelotConsole.SDK.csproj:4`; no source usage | Remove reference; keep SDK independent | PE-01.07 #777, PE-06.02 #806 |
| Sample Plugin references Domain | `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/BitWrite.OcelotConsole.Plugin.RateLimiting.csproj:17` | Use `Plugin.Abstractions`/`Plugin.Configuration`/`Gateway.Abstractions` | PE-02.07 #784, PE-07.06 #817 |
| `Runtime` name/role is ambiguous | `src/BitWrite.OcelotConsole.Runtime` contains Control Plane adapters; `RuntimeAdapter.cs` hardcodes Ocelot `20.0.0` and `OcelotConfigApplier` is a no-op | Clarify/rename; do not treat as Gateway integration | PE-00.04 #770, PE-01.06 #776 |
| Gateway nodes have no BitWrite integration | `nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj:28` only Ocelot/Redis | Reference `Gateway.Ocelot`; compile-time registration | PE-03.02 #786, PE-03.03 #787 |
| No Runtime abstractions | No `Gateway.Abstractions` | Create host-neutral runtime contracts | PE-03.01 #785, PE-03.04 #788, PE-03.05 #789 |
| No Runtime inventory reporting | No Gateway inventory path | Implement inventory and capability reporting | PE-03.07 #791, PE-06.06 #810 |
| No package-boundary enforcement | No architecture tests for public-package references | Add dependency/cycle tests and CI gates | PE-01.07 #777, PE-07.08 #819 |
| No published compatibility matrix | Compatibility rules exist only in the Blueprint | Publish Plugin/Ocelot compatibility matrix | PE-07.04 #815 |

## 9. Enforcement

### 9.1 Architecture tests

Add tests (PE-01.07 / PE-07.08) that fail the build when:

- A public package references a product project.
- A public package references Redis, Ocelot (except `Gateway.Ocelot`), or ASP.NET Core (except `Gateway.Ocelot`).
- `SDK` references any Plugin/Gateway package or product project.
- `Plugins & Samples` reference `Gateway.Ocelot`, `SDK`, or product projects.
- A new edge creates a dependency cycle.

### 9.2 CI checks

- `dotnet list package --include-transitive` audit for forbidden packages.
- Project-reference graph cycle check on every pull request.
- `dotnet pack` with `EnablePackageValidation` for public packages.
- Public API compatibility check against the last published version.
- NuGet publish/provenance workflow in PE-07.08 #819; trust/signing policy in PE-07.01 #812.

### 9.3 Review rules

- Any change to a public package dependency requires contract-owner approval.
- Any new package requires an ADR update.
- Any new Ocelot version support requires compatibility tests and a `Gateway.Ocelot` version decision.

## 10. Consequences

**Positive**

- Third-party authors reference only stable public packages.
- Control Plane and Gateway remain independently deployable.
- Ocelot version isolation is explicit.
- The Management SDK stays distinct from Plugin authoring.
- Dependency direction is enforceable and cycle-free.

**Trade-offs**

- Five packages require coordinated versioning and release notes.
- `Plugin.Abstractions` must stay minimal; host-specific convenience APIs must be resisted.
- `Gateway.Ocelot` carries the Ocelot compatibility test burden.
- Existing Domain Plugin contracts, the Rate Limiting sample, and the SDK's unused Domain reference must be migrated.
- The existing `Runtime` project name may confuse contributors until clarified.

## 11. Approval

This ADR is **Accepted**.

| Field | Value |
| --- | --- |
| Approved by | Product owner |
| Approval date | 2026-12-02 |
| Approval channel | Interactive session; issue #768 |
| Next task | PE-00.03 (#769) — Ocelot 18 integration extension points and ordering constraints |

PE-00.02 is complete. Before starting PE-00.03, the branch and commit strategy must be recorded. The repository currently has no commit for the PE-00.01/PE-00.02 documents; they remain untracked in the working tree.
