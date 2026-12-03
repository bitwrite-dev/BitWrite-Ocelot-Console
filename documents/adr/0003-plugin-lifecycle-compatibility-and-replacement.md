# ADR-0003: Plugin Lifecycle, Compatibility, and Direct-Replacement Decisions

| Field | Value |
| --- | --- |
| Status | **Accepted** (product-owner approval, 2026-12-04) |
| Date | 2026-12-04 |
| Issue | #770 (PE-00.04), parent Epic #759 |
| Owners | Plugin Platform (contracts), Control Plane (registration/configuration), Gateway Integration (deployment/activation) |
| Related | ADR-0001, ADR-0002; Blueprint §2.2, §8, §9, §10, §15; Backlog PE-00.04 and PE-02.08; `documents/plugin-capability-architecture-audit.md` |
| Supersedes | Legacy migration assumptions in earlier PE-00.04 planning text |
| Evidence | Public contracts in `Plugin.Abstractions`, `Plugin.Configuration`, and `Gateway.Abstractions`; current Domain/Infrastructure/API/Runtime code; audit snapshot `5304d8e` |

## 1. Context

BitWrite Ocelot Console has not shipped an official release. There are no production installations or external consumers that require backward compatibility with the existing Plugin implementation.

The approved project policy is therefore **direct replacement**:

- The legacy Plugin architecture must be removed or rewritten, not preserved through adapters, compatibility layers, deprecation shims, or legacy data conversion.
- Snapshot and Publication remain Plugin-aware; only their dependency on legacy Plugin models and contracts is removed.
- An Ocelot-version-specific adapter remains allowed in `Gateway.Ocelot`. A legacy Plugin adapter is not allowed.

The public contracts already exist, but the production Control Plane and Gateway paths do not yet use them:

- Control Plane still registers `PluginCatalog` and `IOcelotPlugin`.
- No production `IConfigurationPlugin` host exists.
- No production `IRuntimePlugin`/`IRuntimeCapability` host exists.
- Snapshot/Publication are not yet Plugin-aware.
- The legacy model conflates Plugin capability with Ocelot/Route features.

This ADR records the lifecycle, compatibility, replacement, and required/optional decisions needed before legacy removal begins. It does not implement the decisions.

## 2. Decision Summary

1. **Direct replacement is the only migration strategy.** This ADR defines a replacement inventory, not a data or contract migration mapping.
2. **Lifecycle is modeled as independent state dimensions**, not one ambiguous `Installed` flag.
3. **Compatibility is evaluated across independent dimensions**, not as one Boolean or one version string.
4. **Required/optional semantics are explicit and distinct** for configuration, capability dependencies, Plugin dependencies, and resource bindings.
5. **Owner issues replace their own legacy surfaces.** PE-02.08 is only the final cleanup and architecture-enforcement gate.
6. **Snapshot and Publication stay Plugin-aware.** The new artifact and lock model is versioned; legacy Snapshot content compatibility is not required.
7. **No legacy Plugin adapter or compatibility layer is permitted.** Ocelot version adaptation is isolated and version-specific.

## 3. Lifecycle Model

### 3.1 Terminology rules

Use these terms consistently:

| Term | Meaning |
| --- | --- |
| **Package** | A NuGet artifact that contains Plugin code and its Manifest. |
| **Capability** | One independently identified responsibility declared by a Plugin. A Plugin may declare multiple Capabilities. |
| **Control Plane registration** | Durable Control Plane metadata that makes a discovered Plugin available for configuration. It does not deploy a package to a Gateway. |
| **Enabled** | A Control Plane registration is eligible for configuration and Snapshot inclusion. |
| **Configured** | A valid configuration exists for the Plugin/Capability and the selected scope. |
| **Validated** | Manifest, configuration, dependencies, ordering, and compatibility checks passed for the intended release scope. |
| **Snapshot** | An immutable release unit containing standard Ocelot configuration, Runtime extension configuration, and the Plugin/capability lock. |
| **Published** | A Snapshot has been accepted for delivery to target Gateways. |
| **Active** | A specific Gateway has verified, applied, and is serving a specific Snapshot. |
| **Installed** | A package is present in a Gateway's dependency graph or deployment. This term must not describe Control Plane registration. |
| **Registered in Gateway Runtime** | The installed Plugin and its Capabilities are registered with the Gateway host. |
| **Initialized** | Startup/lifecycle initialization completed for the Capability. |
| **Healthy** | The Capability reports a healthy health state. |
| **Retired** | A host policy prevents new registration, configuration, or activation. Historical Snapshots remain immutable. |

### 3.2 Control Plane registration lifecycle

```mermaid
stateDiagram-v2
    [*] --> Discovered
    Discovered --> Registered: register
    Registered --> Enabled: enable
    Enabled --> Disabled: disable
    Disabled --> Enabled: enable
    Registered --> Retired: retire
    Enabled --> Retired: retire
    Disabled --> Retired: retire
    Retired --> [*]
```

Rules:

- `Discovered` is ephemeral and not a durable registration.
- `Registered` records stable Plugin identity and validated Manifest metadata.
- `Enabled` is required for new configuration and Snapshot inclusion.
- `Disabled` keeps the registration but excludes it from new release units.
- `Retired` prevents new use but does not mutate historical Snapshots.
- A Control Plane operation called `Install` must not claim that a NuGet package was deployed to a Gateway. The target API/UI must use registration/enablement terminology or explicitly define the operation.

### 3.3 Configuration and release lineage

```mermaid
flowchart LR
    A[Not configured] --> B[Configured]
    B --> C[Validated]
    C --> D[Included in Snapshot]
    D --> E[Published]
    E --> F[Active on target Gateway]
```

Rules:

- `Disabled`, invalid, or unavailable required Capabilities block validation.
- A Snapshot captures one consistent revision; it must not contain a partially applied change set.
- A failed Snapshot or Publication leaves the previous active release unchanged.
- Rollback republishes an earlier immutable Snapshot and uses its exact lock. It must not reinterpret historical artifacts through a newer or legacy Plugin model.

### 3.4 Gateway package and activation lifecycle

```mermaid
flowchart LR
    A[Declared in Gateway project] --> B[Restored]
    B --> C[Built]
    C --> D[Installed/Deployed]
    D --> E[Registered in Gateway Runtime]
    E --> F[Initialized]
    F --> G[Healthy]
    G --> H[Active for Snapshot]
```

Failure and freshness are separate conditions:

- `Failed` records the stage that failed and its diagnostics.
- `Stale` means the last Gateway report is older than the freshness policy.
- `Unknown` means no reliable report is available.
- `Degraded` and `Unhealthy` are health states, not deployment states.

### 3.5 State ownership

| State dimension | Source of truth | Must not be inferred by |
| --- | --- | --- |
| Package declaration/restore/build | Gateway owner and deployment pipeline | Control Plane |
| Control Plane registration/enabled | Control Plane | Gateway |
| Configuration validity | Control Plane validation | Dashboard-only state |
| Snapshot content/lock | Control Plane Snapshot builder | Mutable latest Plugin state |
| Publication outcome | Control Plane Publication record | Gateway heartbeat |
| Package installed/registered/initialized | Gateway Runtime inventory report | Control Plane Redis record |
| Health | Gateway health report | Control Plane assumption |
| Active Snapshot | Gateway activation report | Publication request success |

The Control Plane must display a **per-Gateway state vector**, not one global `Installed` badge.

## 4. Compatibility Model

### 4.1 Compatibility dimensions

| Dimension | Declaration | Authority | Independence rule |
| --- | --- | --- | --- |
| Plugin package version | Manifest `version` | Plugin publisher | Must not be used as Manifest schema or capability contract version. |
| Manifest schema version | Manifest `manifestVersion` | Plugin Platform | Host accepts only supported major/minor schema versions. |
| Capability contract version | Capability `contractVersion` | Plugin publisher / capability owner | Host validates provider contract versions through dependencies. |
| Public Plugin SDK version | NuGet package version | Plugin Platform | Independent of Plugin package version. |
| BitWrite host version | `compatibility.minimumBitWriteVersion` | Plugin publisher | Required in every Manifest. |
| .NET target framework | `compatibility.supportedTargetFrameworks` | Plugin publisher | Validated against the host/Gateway runtime. |
| Ocelot version | `compatibility.supportedOcelotVersions` | Plugin publisher | Validated against the supported Ocelot adapter version. |
| Deprecation/retirement | Manifest `deprecation` | Plugin publisher | Advisory metadata; host policy decides whether to block new use. |

### 4.2 Compatibility rules

1. A Manifest without a compatibility declaration is invalid.
2. A host rejects an unknown Manifest schema major or a newer unsupported minor. It must never silently ignore metadata it cannot interpret.
3. Package version, Manifest schema version, capability contract version, SDK version, BitWrite version, .NET version, and Ocelot version are independent checks.
4. Capability dependencies use the provider's capability contract version. Required providers must exist and meet the minimum contract version. Optional missing providers produce warnings; present providers with incompatible versions fail validation.
5. Compatibility is evaluated at discovery, registration, configuration validation, Snapshot validation, Publication preflight, and Gateway startup/activation as applicable.
6. The supported Ocelot baseline is `18.0.0`. Support for another Ocelot version requires a tested version-specific adapter and a compatibility entry.
7. Snapshot format versioning is required for new artifacts. No backward compatibility with the legacy Snapshot content model is required.
8. Legacy `IOcelotPlugin`, `Domain.Plugins.PluginManifest`, `PluginCapability`, the legacy loader/catalog, legacy API/DTOs, and legacy Dashboard semantics are not compatibility surfaces.
9. Deprecation is advisory. Retirement may block new registration, configuration, or activation according to host policy, but it must not rewrite or reinterpret historical Snapshots.

## 5. Direct-Replacement Inventory

This is a replacement inventory, **not a migration mapping**. Existing development Redis data and Route bindings may be cleared or replaced.

| Area | Legacy surface | Replacement owner | Target state |
| --- | --- | --- | --- |
| Configuration Plugin contract | `Domain/Plugins/IOcelotPlugin.cs`, `Domain/Plugins/PluginManifest.cs`, `Domain/Plugins/PluginRouteContext.cs`, `PluginRouteContributions` | PE-02.01 | Public `IConfigurationPlugin`/`IConfigurationCapability` contracts only. |
| Configuration pipeline | Legacy contribution path and registry dependency in `Domain/Services/ConfigurationBuilder.cs` | PE-02.01 | Public Configuration Plugin pipeline and production Host. |
| Discovery/loading | `PluginCatalog`, `IPluginCatalog`, `PluginAssemblyLoader`, `PluginLoadContext`, `PluginsOptions` | PE-02.02 | Strict Manifest discovery and catalog validation using public contracts. No top-level DLL scan as package manager. |
| Configuration contribution shape | Single `RateLimitOptions` contribution slot | PE-02.04 | Extensible contribution model with declared targets and merge behavior (PE-02.05). |
| Capability binding | Plugin-ID-based Route bindings | PE-02.06 | Capability binding with explicit required/optional semantics. |
| Sample | `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting` and its Domain reference | PE-02.07 | Public-SDK Configuration Plugin sample with no legacy contract or Domain reference. |
| Domain/persistence model | `Plugin` aggregate, `PluginCapability`, `CapabilityScope`, Redis Plugin records | PE-06.01, PE-06.07 | New Plugin/Capability model with Control Plane state separated from Gateway state. No legacy data conversion. |
| API/DTO/commands | `PluginsController`, `PluginDtos`, Install/Upgrade/Uninstall command dependencies on `IPluginRegistry`/`IOcelotPlugin` | PE-06.02 | New lifecycle API/DTOs and commands aligned with actual registration/deployment semantics. |
| Dashboard | `dashboard/src/features/plugins/plugin-page.tsx` and ambiguous `Installed` state | PE-06.03 | Plugin/Capability catalog with distinct Control Plane and Gateway states. |
| Route Wizard | Plugin-ID selection and binding assumptions | PE-06.05 | Capability binding, required/optional state, and target Gateway availability. |
| Snapshot content | `Snapshot.Content`/`Hash` only; `PluginConfigurations` heuristics | PE-05.01, PE-05.03, PE-05.04 | Multi-artifact Snapshot with extension configuration, Plugin/capability lock, deterministic hash, and validation. |
| Publication and activation | Legacy publication behavior and `Runtime/Adapters/RuntimeAdapter.cs` snapshot application path | PE-05.05, PE-05.06, PE-05.07, PE-05.08 | Plugin-aware retrieval, verification, atomic activation, preflight, rollback, and integration tests. |
| Gateway inventory | Legacy Gateway registration/inventory fields tied to the old Plugin model | PE-03.07 | Runtime inventory and capability reporting using public contracts. |
| Final enforcement | Residual legacy references and missing architecture tests | PE-02.08 | Final repository-wide cleanup and architecture enforcement after owner issues complete. |

### 5.1 Replacement ordering

1. Approve this inventory and the lifecycle/compatibility decisions.
2. Owner issues replace their surfaces in their own scope.
3. PE-02.08 runs only after all owner issues complete.
4. PE-02.08 removes residual references and adds enforcement tests; it does not reimplement owner work.
5. No adapter or compatibility layer is created at any step.

### 5.2 Deletion plan

**Phase 0 — Decision gate (PE-00.04)**

- Approve the lifecycle, compatibility, required/optional, and replacement inventory decisions.
- Confirm PE-05.05 as the replacement owner for the legacy `Runtime/Adapters/RuntimeAdapter.cs` snapshot-application path.
- Do not delete production legacy code while public contracts and owner replacements are incomplete.

**Phase 1 — Public boundary and Control Plane replacement**

- PE-02.01 replaces `IOcelotPlugin`/`PluginRouteContext` usage with public Configuration Plugin contracts and the production Configuration host.
- PE-02.02 replaces loader/catalog behavior with strict Manifest discovery.
- PE-02.04/PE-02.05 replace the single contribution slot with the extensible contribution model.
- PE-02.06 replaces Plugin-ID bindings with capability bindings and required/optional semantics.
- PE-02.07 rewrites the sample against public packages.

**Phase 2 — Gateway, Snapshot, and Publication replacement**

- PE-03.07 replaces Gateway inventory and registration fields with public contract data.
- PE-05.01/PE-05.03/PE-05.04 replace the legacy Snapshot content model with versioned multi-artifact content, lock data, and validation.
- PE-05.05 replaces the legacy runtime activation path with artifact retrieval, verification, inventory validation, and atomic activation.
- PE-05.06/PE-05.07/PE-05.08 replace publication preflight, exact rollback, and release-integrity tests.

**Phase 3 — Domain, API, Dashboard, and Route Wizard replacement**

- PE-06.01/PE-06.07 replace the Plugin aggregate/capabilities and persistence model.
- PE-06.02 replaces legacy API/DTOs/commands, including ambiguous `Install`/`Upgrade`/`Uninstall` semantics.
- PE-06.03 replaces the Dashboard Plugin catalog and `Installed` state.
- PE-06.05 replaces Route Wizard Plugin-ID selection with capability binding.

**Phase 4 — Final cleanup gate (PE-02.08)**

- Remove only residual references left by owner issues.
- Delete or rewrite legacy tests and samples only in their owner scope; PE-02.08 must not absorb incomplete owner work.
- Add architecture tests that fail if legacy contracts, models, registrations, loader/catalog, API/DTO fields, Dashboard states, persistence records, sample code, or compatibility shims return.
- Run the final build and relevant suites, and record Blueprint compliance evidence.

**Deletion rules**

- A legacy surface is deleted only after all its production, test, sample, API, Dashboard, and persistence consumers are replaced.
- A legacy type and its direct tests should be removed in the owning issue's change set.
- No deletion may introduce an adapter, shim, compatibility layer, or legacy data conversion.
- Development Redis Plugin records and Plugin-ID Route bindings may be cleared or replaced; they are not preserved.
- Historical Snapshots remain immutable, but only Snapshots created under the new model are supported.

## 6. Required and Optional Semantics

### 6.1 Configuration requirement

| `ConfigurationRequirement` | Meaning | Missing configuration | Invalid supplied configuration |
| --- | --- | --- | --- |
| `None` | Capability does not accept configuration. | Allowed; no configuration is required. | Rejected by validation if a schema or contract disallows it. |
| `Optional` | Capability accepts configuration but can operate without it. | Allowed; no required-field failure. | Rejected. |
| `Required` | Capability cannot operate without configuration. | Validation failure. | Validation failure. |
| `Unspecified` | Invalid value. | Validation failure. | Validation failure. |

### 6.2 Capability and Plugin dependency optionality

| Dependency | Provider missing | Provider present but version incompatible | Cycle or duplicate |
| --- | --- | --- | --- |
| Required capability dependency | Error; blocks Snapshot/activation. | Error; blocks Snapshot/activation. | Error. |
| Optional capability dependency | Warning; activation may continue. | Error; incompatible present provider blocks activation. | Error. |
| Required Plugin dependency | Error; blocks release. | Error; blocks release. | Error. |
| Optional Plugin dependency | Warning; activation may continue. | Error when the provider is present but incompatible. | Error. |

Ordering constraints are not dependency optionality:

- A missing ordering target is currently a warning in the dependency validator.
- Final host policy for missing ordering targets must be confirmed before implementation; it must not be silently ignored in a way that changes execution order.

### 6.3 Resource binding optionality

A capability binding on a Route/Service/Gateway is separate from configuration requirement and dependency optionality.

| Binding state | Required binding | Optional binding |
| --- | --- | --- |
| Target capability available and enabled | Valid. | Valid. |
| Target capability missing or disabled | Validation failure. | Explicit warning; never silent omission. |
| Target capability unknown/undeclared | Validation failure. | Validation failure. |
| Configuration invalid | Validation failure. | Validation failure. |

Rules:

- Required configuration contributions must never be silently omitted.
- Optional does not mean "ignore all problems"; it means the binding may be omitted only when the target is genuinely absent, with a visible diagnostic.
- Required/optional state must be visible in the API, validation result, Snapshot diagnostics, and Route Wizard.

## 7. Decisions to Confirm During Implementation

The product owner approved this ADR on 2026-12-04. The following details remain implementation decisions and must be confirmed by the relevant owner issue before implementation depends on them:

1. The exact public lifecycle state names and whether `Retired` is terminal for a registration.
2. The final API operation names replacing `Install`, `Upgrade`, and `Uninstall`.
3. Whether missing ordering targets remain warnings or become errors for required execution slots.
4. Whether a retired Plugin may be reactivated from a historical Snapshot.
5. Whether the Control Plane supports multiple registered versions of the same Plugin at once.

## 8. Unresolved Product/Architecture Decisions

These are explicitly not assumed by this ADR:

- ADR-0002 remains **Proposed**; approved Ocelot extension points and ordering are not final.
- Capability identity scope (globally unique versus Plugin-scoped) is not finalized.
- Whether Manifest declares configuration schemas/defaults or the host reads them from the capability implementation is not finalized.
- The shared request-scoped context contract for Hybrid/Consumer scenarios is not finalized.
- Plugin-level dependency resolution and version selection policy are not implemented.
- Deprecation/retirement enforcement policy for new installations and activations is not finalized.
- `.NET 10` and Ocelot `18.0.0` remain the current baseline; no other version is claimed compatible.

## 9. Consequences

Positive:

- Lifecycle and compatibility are unambiguous before legacy removal.
- Control Plane and Gateway state cannot be conflated into one `Installed` flag.
- Owner issues retain clear responsibility; PE-02.08 remains a final gate.
- Snapshot/Publication stay Plugin-aware without preserving legacy models.

Costs and follow-up:

- The lifecycle API and Dashboard require redesign in PE-06.
- Snapshot/Publication require new artifacts and validation in PE-05.
- Capability identity, Manifest schema ownership, and shared request context remain blockers for dependent issues.
- Architecture tests must prove legacy types and registrations cannot return.

## 10. References

- `documents/BitWrite-Plugin-Ecosystem-Architecture-and-Implementation-Blueprint.md`
- `documents/BitWrite-Plugin-Ecosystem-GitHub-Issue-Backlog.md`
- `documents/plugin-capability-architecture-audit.md`
- `documents/adr/0001-plugin-sdk-package-boundaries.md`
- `documents/adr/0002-ocelot18-extension-points.md`
- `src/BitWrite.OcelotConsole.Plugin.Abstractions/`
- `src/BitWrite.OcelotConsole.Plugin.Configuration/`
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/`
