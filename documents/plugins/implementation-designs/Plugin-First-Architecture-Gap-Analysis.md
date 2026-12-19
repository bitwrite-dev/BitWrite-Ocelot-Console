# Plugin-First Architecture Gap Analysis and Implementation Specification

**Repository:** `bitwrite-dev/BitWrite-Ocelot-Console`  
**Baseline branch:** `develop`  
**Baseline commit:** `d8c8981e9fff75b47dbe744ac4e81e88883464a0`  
**Analysis date:** 2026-12-19  
**Status:** Implementation specification — requires review before source changes  
**Scope:** Existing Plugin Ecosystem implementation across Domain, Application, Infrastructure, API, SDK, Gateway Runtime, Dashboard, persistence, and tests.

---

## 1. Purpose

This document records the implementation gaps between the current repository and the **already approved Plugin-first architecture**.

It is not a new architecture proposal. It must not reopen, replace, simplify away, or redesign the approved Plugin-first model. The canonical architecture and approved PE-04/PE-05 decisions remain authoritative.

The purpose is to give an implementation model an unambiguous work specification:

1. What the current implementation does.
2. Which parts already satisfy the approved architecture and must be preserved.
3. Which parts are legacy or incomplete.
4. What the target behavior and ownership must be.
5. Which repository areas must change in each PE-06 phase.
6. Which tests prove conformance.
7. Which legacy elements may only be removed after their owning work is complete.

**No source-code changes are authorized by this analysis document itself.** Implementation begins only after this specification has been reviewed and accepted.

## 2. Architecture authority and baseline

### 2.1 Authoritative documents

Use these documents as the source of truth:

- `documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-EN.md` — primary architecture authority.
- `documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-FA.md` — Persian counterpart; keep terminology and decisions aligned.
- `documents/plugins/BitWrite-Plugin-Ecosystem-Backlog.md` — issue ownership, sequencing, and acceptance criteria.
- `documents/plugins/implementation-designs/PE-04.06-Final-Technical-Design.md` — detailed implementation authority for Plugin Activation, Execution Plan, and dispatch.

The EN architecture is the tie-breaker when wording differs. Do not use old `documents/plugin` material, backups, or superseded design notes as authority.

### 2.2 Approved decisions that are not open for redesign

The implementation must preserve all of the following:

- Plugin is the only independently managed unit. Do not reintroduce Capability or an equivalent independently managed sub-Plugin concept.
- A Plugin may contain Middleware, Handlers, services, and other internal implementation components. These are not separate installation, activation, configuration, or publication units.
- Plugin groups are exactly `Gateway` and `ServiceRoute`.
- Gateway Plugins are configured only in Gateway settings and use the `Global → Gateway` Activation hierarchy.
- ServiceRoute Plugins use `Global → Gateway → Service → Route` Activation hierarchy.
- Activation values are `Inherit`, `Enabled`, and `Disabled`; the nearest explicit applicable value wins. Missing Global activation means Disabled. Global cannot be Inherit.
- Activation and Configuration are independent.
- Route Plugin Configuration fully replaces Service Plugin Configuration; it is not merged.
- Gateway Plugin Configuration does not participate in Service/Route inheritance.
- Installed-but-inactive Plugins are not included in Snapshots or the execution plan.
- Snapshot artifacts, Plugin lock, Publication, CurrentVersion, rollback, and PE-05 activation behavior must remain intact.
- A Publication is Environment-wide. Nodes converge to the exact Publication selected by Environment CurrentVersion.
- Latest Publication and CurrentVersion are different concepts. CurrentVersion may select a historical Publication after rollback.
- Gateway inventory is advisory. It must not gate Publication, act as mandatory live preflight, or change successful Publication status.
- No package installation/deployment command may be exposed unless an approved distribution mechanism actually performs it. Package distribution is not part of this gap-analysis scope.
- Do not introduce per-Node Activation overrides, per-Node Release selection, a new ReleaseId, or a second activation pipeline.
- Do not add a long-lived legacy compatibility adapter. Development reset/manual remediation is acceptable where needed; never fabricate Gateway package facts from legacy Control Plane flags.

### 2.3 Baseline facts

The analysis was performed against the clean `develop` baseline at commit `d8c8981e9fff75b47dbe744ac4e81e88883464a0`. PR #865 is merged and its lifecycle clarification is present in this baseline.

The repository already contains the following new-architecture packages:

- `BitWrite.OcelotConsole.Plugin.Abstractions`
- `BitWrite.OcelotConsole.Plugin.Configuration`
- `BitWrite.OcelotConsole.Gateway.Abstractions`
- `BitWrite.OcelotConsole.Gateway.Ocelot`

These packages are not candidates for wholesale replacement. Their existing contracts must be audited and completed in place.

---

## 3. Target conceptual model

The implementation must represent the following dimensions independently.

| Dimension | Meaning | Authority |
|---|---|---|
| Manifest discovery | A validated Plugin Manifest and its descriptive metadata are discoverable by the Control Plane | Control Plane catalog |
| Control Plane registration | The stable Plugin identity and validated Manifest metadata are explicitly registered for management | Control Plane |
| Desired Activation | Whether a Plugin is selected at Global/Gateway/Service/Route scope | Existing PE-04 Activation model |
| Desired Configuration | The configuration document selected for a permitted scope | Gateway, Service, or Route settings |
| Package presence | Whether the exact package/version is physically available to a Gateway Node | Gateway-reported evidence |
| Runtime registration | Whether the Gateway Runtime catalog recognizes the Plugin | Gateway Node |
| Initialization | Whether the Plugin completed its Runtime configuration/start lifecycle | Gateway Node |
| Compatibility | Whether the package satisfies known Host/SDK/Ocelot compatibility requirements | Evaluator using verified facts |
| Health | Current health reported by the Plugin/Node | Gateway Node |
| Active Release membership | Whether the Plugin is part of the exact Release applied by the Node and its activation succeeded | Gateway Node, correlated to Publication/Snapshot |

Never collapse these dimensions into one `Installed`, `Enabled`, or `Available` boolean.

### 3.1 Vocabulary

Use these terms consistently:

- **Discovered Plugin:** Manifest found in the Control Plane catalog. This does not mean registered or deployed.
- **Registered Plugin:** Plugin identity and validated Manifest metadata stored by the Control Plane.
- **Gateway Node:** One independently running/provisioned Ocelot Node represented by its own Gateway Aggregate Root record. Each Node has its own stable GatewayId; multiple Nodes in one Environment have multiple Gateway records.
- **Gateway Runtime observation:** A fact reported by one Gateway Node for one Plugin.
- **Desired Activation:** PE-04 decision. It is not a runtime observation.
- **Active:** Release-specific runtime state. It is never inferred from package presence, registration, or desired Activation alone.

Do not use “installed” as a synonym for Control Plane registration.

---

## 4. Findings and required corrections

Severity:
- **P0:** violates a foundational architecture boundary or prevents the target model from functioning.
- **P1:** required for PE-06 behavior and lifecycle correctness.
- **P2:** cleanup or enforcement that can follow the owning implementation.

### GAP-001 — The Domain Plugin aggregate still models the legacy lifecycle

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Domain/Aggregates/Plugin/Plugin.cs`
- `src/BitWrite.OcelotConsole.Domain/ValueObjects/Status/StatusValueObjects.cs`
- `src/BitWrite.OcelotConsole.Domain/Events/DomainEvents.cs`

Current `Plugin` combines registration metadata with legacy install/enable/disable/upgrade/uninstall state. It currently exposes `Scope`, `IsEnabled`, `InstalledAt`, `LastEnabled`, `LastDisabled`, and Plugin-wide `Configuration`. Its methods are `Install`, `Enable`, `Disable`, `Upgrade`, `UpdateConfiguration`, and `Uninstall`.

The class also raises events named `PluginInstalled`, `PluginEnabled`, `PluginDisabled`, `PluginUpgraded`, `PluginConfigurationUpdated`, and `PluginUninstalled`. Those names encode the old lifecycle.

**Required target:**

- Keep a Domain aggregate named `Plugin`. Plugin remains the managed unit; deleting the aggregate is not the solution.
- Its responsibility is the Control Plane registration record for one stable Plugin identity and its validated Manifest metadata.
- Persist the registered Manifest metadata needed by management and Snapshot composition, including stable Plugin ID, display metadata, package version, PluginGroup, publisher/package identity when supplied, digest when supplied, compatibility declarations, dependencies, Provides/Requires, deprecation metadata, and Manifest schema version.
- Treat the Manifest data as a validated registration snapshot. Do not derive registered Group/version/metadata solely from whichever catalog happens to be loaded at a later time.
- Use registration-oriented timestamps and behavior. Registration is not package installation.
- Remove Plugin-wide `IsEnabled` and all Enable/Disable behavior. Desired Activation remains owned by the existing PE-04 model.
- Remove legacy `PluginScope` from the Plugin registration model. `PluginGroup` is the group from the Manifest; it is not an Activation scope.
- Remove `InstalledAt`, `LastEnabled`, and `LastDisabled` from the registration model.
- Remove Plugin-wide `Configuration`; Configuration belongs to Gateway, Service, or Route settings according to the approved group rules.
- Do not add package-installed or runtime-health properties to the Plugin aggregate.
- Replace install/uninstall/upgrade domain semantics with registration, metadata refresh/replacement, and unregister semantics. Exact public API operations are owned by PE-06.02.
- Unregister must be refused while the Plugin is referenced by retained Snapshots, drafts, or current references. Do not silently remove immutable historical references.

**Preserve:** Domain `PluginId` identity validation and the existing Plugin aggregate pattern where useful. Do not make Domain depend on Gateway Runtime contracts.

### GAP-002 — Manifest discovery and Control Plane registration are coupled

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Infrastructure/Plugins/ConfigurationPluginAssemblyLoader.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Plugins/ConfigurationPluginCatalog.cs`
- `src/BitWrite.OcelotConsole.Application/Interfaces/IConfigurationPluginCatalog.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/InstallPluginCommandHandler.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/ListAvailablePluginsQueryHandler.cs`

The Control Plane catalog is built in memory by loading `IConfigurationPlugin` assemblies from the configured local directory. The current Install handler requires `_catalog.Find(command.Id)` and creates the Domain Plugin record directly from that live object. It therefore treats “discovered on the Control Plane host” as a prerequisite for “registered”, and the handler comments describe deployment on “this host”.

**Required target:**

- Discovery and registration must be separate operations and separate states.
- Catalog discovery returns validated Manifest metadata and diagnostics; it does not create or mutate registration records.
- Registration explicitly persists a selected, validated Manifest snapshot.
- Registration does not claim that a package is present on any Gateway Node.
- The Control Plane may continue to load Configuration Plugin implementations locally to validate settings and produce contributions. That is a Control Plane implementation concern, not proof of Gateway package deployment.
- A registered Plugin must retain its registration metadata even when its current Configuration Plugin implementation is unavailable. The Control Plane must expose discovery/implementation unavailability explicitly; it must not silently erase the registration.
- Snapshot construction must fail with a clear validation diagnostic when an active registered Plugin lacks the Manifest/configuration implementation required to build a valid plan. Do not silently omit an active Plugin.
- Do not introduce a Plugin Repository/package distribution implementation in PE-06.01.

### GAP-003 — PluginGroup and Manifest metadata are not persisted in registration

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Domain/Aggregates/Plugin/Plugin.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Services/PluginExecutionConfigurationCaptureProvider.cs`

The Domain record persists Name, Version, Description, Scope, enabled flags, timestamps, and Configuration. It does not persist PluginGroup or the broader validated Manifest metadata. Execution capture reconstructs Group, package version, digest, Provides, and Requires from the current in-memory catalog.

**Required target:**

- Registration persistence is the durable source for registered Manifest metadata.
- Snapshot capture must bind the registration to the exact Manifest/package version and digest used to build the Plugin lock.
- A catalog refresh must not silently change the metadata of an existing registration or a previously captured Snapshot.
- A new Manifest/package version must be an explicit registration metadata update/replacement operation, not a Gateway package upgrade command.
- Snapshot artifacts and Plugin lock remain immutable and unchanged after creation.

### GAP-004 — Plugin-wide Configuration is still used as a Gateway configuration store

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Domain/Aggregates/Plugin/Plugin.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/PluginConfigurationResolver.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/PluginExecutionConfigurationCapture.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Services/PluginExecutionConfigurationCaptureProvider.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginRepository.cs`

Current execution capture copies `plugin.Configuration` into `CapturedPlugin.GatewayConfiguration`. The resolver uses it for Gateway Plugins, while explicitly not using it as a ServiceRoute fallback. The same persisted field is nevertheless seeded for both groups by the Install handler.

**Required target:**

- Gateway Plugin desired configuration is Environment-wide. It must not be independently owned by each Gateway Node; Snapshot capture must use one deterministic Environment-level source and fail closed on conflicting legacy per-Gateway values.
- ServiceRoute Plugin configuration is stored only in Service and Route Plugin bindings.
- Route Configuration replaces the complete Service Configuration for that Plugin.
- There is no Plugin-wide configuration fallback.
- Do not put Gateway Plugin configuration in Ocelot `GlobalConfiguration` merely because both contain the word “Global”.
- Keep Activation independent from Configuration.
- Remove the old Plugin.Configuration Redis field as part of the PE-06 lifecycle/persistence transition. No legacy fallback adapter is allowed.
- Since this development environment permits Redis reset, document an explicit development reset/manual remediation rather than implementing a compatibility migration that fabricates new semantics from old values.

### GAP-005 — Configuration schema scopes are not consumed consistently

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Plugin.Abstractions/ConfigurationScope.cs`
- `src/BitWrite.OcelotConsole.Plugin.Configuration/ConfigurationSchema.cs`
- `src/BitWrite.OcelotConsole.Plugin.Configuration/ConfigurationTarget.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/InstallPluginCommandHandler.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/PluginExecutionConfigurationCapture.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/PluginExecutionPlanBuilder.cs`

The public Configuration contract already defines `Global`, `Gateway`, `Service`, and `Route`. However, current capture asks for `ConfigurationScope.Global` as the Gateway schema and `ConfigurationScope.Route` as the only ServiceRoute schema. The same Route schema is used when the effective source is a Service binding. The Install handler also resolves defaults from Global or Route, never Gateway or Service.

**Required target:**

- Gateway Plugin settings use `ConfigurationScope.Gateway`.
- Service-level settings use `ConfigurationScope.Service`.
- Route-level settings use `ConfigurationScope.Route`.
- `ConfigurationScope.Global` is not an alias for Gateway and must not be used as an Activation scope.
- The capture must preserve enough information to know the source scope of the effective configuration.
- Validate a saved Service configuration against the Service schema and a saved Route configuration against the Route schema.
- At plan construction, resolve Route value first, otherwise Service value, otherwise the applicable schema default. Preserve full replacement semantics.
- The final per-Route execution plan must contain the selected effective configuration, not a deferred inheritance instruction.
- If source-scope schemas differ, validate the selected value against the schema for its source scope; the plan builder must not silently validate Service-origin data against an unrelated Route schema. The final Route contribution target remains Route.
- Gateway Plugin defaults must come from the Gateway schema.
- Keep `None` / `Optional` / `Required` behavior explicit and test it for every supported configuration scope.

### GAP-006 — Legacy Plugin.IsEnabled still influences binding validation

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Application/UseCases/Route/PluginBindingResolver.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/PluginActivationResolver.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/PluginExecutionPlanBuilder.cs`
- `src/BitWrite.OcelotConsole.Domain/Aggregates/Route/Route.cs`
- `src/BitWrite.OcelotConsole.Domain/Aggregates/Service/Service.cs`

The PE-04 Activation resolver and execution-plan builder already use the approved Activation hierarchy. However, `PluginBindingResolver` still checks `installed.IsEnabled` and emits “disabled” binding errors/warnings. This creates a second Plugin-wide state that can disagree with the effective Activation.

**Required target:**

- Remove all behavior that gates binding validity or plan inclusion on Plugin-wide `IsEnabled`.
- Activation is resolved only by `PluginActivationResolver` from the approved scopes.
- `PluginBinding.Required` remains reference-availability semantics only; it is not Activation and not Configuration requirement.
- A Plugin explicitly Disabled by effective Activation is simply inactive and excluded from the Snapshot/plan. Do not translate this into a Plugin registration disabled state.
- Required/optional binding behavior must distinguish missing registration/Manifest/implementation from effective Activation. A required unresolved reference is a validation error; optional unresolved reference is an explicit warning/omission. Do not use package presence from live Node inventory as a Publication preflight.
- Preserve the existing correct Activation resolver behavior and PE-04.06 plan ordering/validation.

### GAP-007 — Gateway aggregate identity and process-session identity need Environment-scoped alignment

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Domain/Aggregates/Gateway/Gateway.cs`
- `src/BitWrite.OcelotConsole.Domain/Aggregates/RuntimeInstance/RuntimeInstance.cs`
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/GatewayIdentity.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Gateway/RegisterGatewayCommand.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Gateway/RegisterGatewayCommandHandler.cs`
- `src/BitWrite.OcelotConsole.Application/Interfaces/IGatewaySessionRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/RedisGatewaySessionRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/GatewayRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Services/PluginExecutionConfigurationCaptureProvider.cs`

Current code has one Gateway record and one RuntimeInstance for each registration, with session state keyed by GatewayId. The target model confirms that this is the correct identity cardinality: one independently provisioned/running Node maps to one Gateway aggregate record. The required correction is to make Environment association explicit and enforce Environment-scoped NodeName uniqueness, while keeping GatewayId as the one stable Node identity.

**Required target mapping:**

- Each Gateway aggregate represents exactly one independently provisioned Gateway Node and owns a unique stable `GatewayId`.
- The same provisioned Node retains its GatewayId across process restarts. A newly provisioned/replacement Node receives a new GatewayId.
- Multiple Nodes in one Environment are represented by multiple Gateway aggregate records with distinct GatewayIds.
- Do not introduce `GatewayId` or `NodeId`. Remove any such redundant stable identity from configuration, registration contracts, abstractions, Redis keys, indexes, and inventory correlation.
- `GatewayIdentity` exposed to Runtime Plugins contains GatewayId and Environment, but no credentials or second stable Node identifier.
- `SessionId` and fencing token identify the current process session and change on restart/re-registration. Session, heartbeat, inventory, and fencing are scoped directly by GatewayId.
- Gateway registration must explicitly bind the aggregate to its Environment. NodeName must be unique within that Environment; do not silently default production registration to development.
- RuntimeInstance represents observations for that GatewayId/Node, not a child Node beneath a shared logical Gateway.
- Gateway aggregate records are independent identities, not independent desired-state targets. All active Nodes in an Environment consume the same Environment-wide desired Ocelot configuration, Gateway Plugin Activation/configuration, Plugin versions/content, and Plugin Execution Plan.
- Snapshot capture must use a deterministic Environment-wide source. It must not select an arbitrary Gateway aggregate; conflicting per-Gateway desired values fail closed until an explicit Environment-level authority resolves them.
- Publication and CurrentVersion remain Environment-wide. Nodes independently converge to the exact CurrentVersion Publication; no per-Node Publication targeting or Activation/configuration overrides are allowed.

This is an implementation mapping of the approved Gateway aggregate and Environment-wide convergence model, not a new Plugin architecture.

### GAP-008 — Gateway Runtime inventory contract has no exact Active Release correlation

**Severity:** P0  
**Primary files:**

- `src/BitWrite.OcelotConsole.Gateway.Abstractions/RuntimePluginInventory.cs`
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/ActiveGatewayRelease.cs`
- `src/BitWrite.OcelotConsole.Gateway.Ocelot/RuntimePluginInventoryCollector.cs`
- `src/BitWrite.OcelotConsole.Domain/Aggregates/RuntimeInstance/RuntimeInstance.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Runtime/GatewayInventoryReadModel.cs`

The current Plugin inventory entry has package, registration, compatibility, initialization, health, and diagnostics fields, but no Active state. The inventory snapshot has no active Release identity. `ActiveGatewayRelease` exposes only SnapshotVersion; `RuntimeInstance` also records only SnapshotVersion. This is insufficient to identify the exact Publication and Snapshot after rollback or when versions alone are ambiguous.

**Required target:**

- Gateway inventory and active-state observations must carry exact `EnvironmentId/Environment`, `PublicationId`, `SnapshotId`, and SnapshotVersion correlation. Do not substitute SnapshotVersion for PublicationId or SnapshotId.
- Do not add a ReleaseId.
- The active Release identity must be associated with the Gateway Node's current reporting session.
- Gateway Plugin Active means the Plugin is in the Gateway Plugin section of that exact active plan and its relevant Runtime activation succeeded.
- ServiceRoute Plugin Active is route-specific: report the Route.Key values for which the Plugin is present in the exact active plan and its Runtime dispatch/activation succeeded. A single boolean may be included as a summary, but it must not discard route-level evidence.
- Runtime registration, initialization, health, compatibility, and Active remain independent.
- If exact active Publication/Snapshot identity is not known, Active must be Unknown; never infer it from package presence or SnapshotVersion alone.
- Keep PE-05.05/05.06 activation and acknowledgement behavior unchanged. This work adds accurate observation/correlation, not a second activation path.

### GAP-009 — Runtime inventory is only persisted and exposed as raw JSON

**Severity:** P1  
**Primary files:**

- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/RedisGatewaySessionRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Services/GatewayInventoryReadService.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Runtime/GatewayInventoryReadModel.cs`
- `src/BitWrite.OcelotConsole.Api/DTOs/RuntimeDtos.cs`
- `src/BitWrite.OcelotConsole.Api/Controllers/RuntimeController.cs`
- `src/BitWrite.OcelotConsole.SDK/Models/Responses/RuntimeResponses.cs`

The heartbeat Lua script stores `LastAcceptedInventory`, `LastCompleteInventory`, and `LastCollectionAttempt` as raw JSON fields in the Gateway hash. The read model parses those documents into JsonElement, and the API/SDK return raw JSON. There is no typed per-Plugin Control Plane observation projection/query contract.

**Required target:**

- Keep the raw accepted/complete report for diagnostics and forensic inspection.
- Add a typed Control Plane read projection for each Gateway Node and Plugin. It must expose independent package, registration, initialization, compatibility, health, Active, freshness, timestamps, and safe diagnostic codes.
- Projection records must include Node identity, session/generation, report identity/sequence, collected time, and server accepted time.
- Use a deterministic Redis key/index design. Recommended shape:
  - Environment-scoped Gateway Node index.
  - Per-Node inventory metadata/current-report record.
  - Per-Node/per-Plugin observation record keyed by stable PluginId.
  - Raw latest accepted and last complete report retained separately.
- Update the raw report and typed projections atomically under the same session/generation/sequence/reportId fencing rules.
- Complete, Partial, and Failed collection outcomes must have explicit semantics:
  - Complete may replace the latest complete inventory view.
  - Partial may update explicitly reported Plugin observations but must not delete/negate omitted Plugin observations.
  - Failed/Invalid updates collection-attempt diagnostics but must not erase the last accepted observations.
  - Missing/stale evidence is Unknown/Stale, not NotInstalled, Unhealthy, or Inactive.
- A complete report can establish a negative registration fact only if the Gateway report contract explicitly guarantees that the relevant catalog scope is complete. It never proves physical package absence.
- Do not create unbounded per-report history as part of PE-06.01. Keep latest accepted, last complete, and latest attempt unless an existing retention requirement says otherwise.

### GAP-010 — Session fencing exists and must be preserved, but identity and freshness need correction

**Severity:** P1  
**Primary files:**

- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/RedisGatewaySessionRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Services/GatewayInventoryReadService.cs`
- `src/BitWrite.OcelotConsole.Application/Interfaces/IGatewaySessionRepository.cs`

Current session-aware heartbeat acceptance already validates RegistrationGeneration, SessionId, SessionToken, and lease; inventory sequence is scoped to the active session. Stale sessions and duplicate/out-of-order sequence reports are rejected/ignored. This is valuable and must not be replaced with weaker read-before-write logic.

Corrections required:

- Keep the existing fencing key/contract scoped directly by GatewayId; do not add a GatewayNodeId dimension.
- Preserve atomic Lua acceptance for heartbeat, lease renewal, sequence, and reportId.
- Keep reportId deterministic from registration generation, session identity, and sequence.
- Keep Redis server time authoritative for lease and accepted timestamps.
- Current fields named `LeaseExpiresAtUnixMs` and `LastInventoryAcceptedAtUnixMs` are written from Redis TIME seconds and parsed with `FromUnixTimeSeconds`. Rename them to seconds or store actual milliseconds consistently; do not leave misleading units.
- Current inventory staleness threshold is hardcoded to 90 seconds in `GatewayInventoryReadService`. Centralize the freshness policy and use the same definition in all read paths; retain 90 seconds unless a documented test/operational requirement establishes a different value.
- Keep stale observations visible with Stale status; do not delete them or translate them to negative facts.
- Do not weaken existing generation/session/token fencing during the Node identity change.

### GAP-011 — Runtime inventory currently reports some states as Unknown/NotEvaluated and does not report Active

**Severity:** P1  
**Primary file:** `src/BitWrite.OcelotConsole.Gateway.Ocelot/RuntimePluginInventoryCollector.cs`

The collector currently reports installation evidence as Unknown and compatibility as NotEvaluated. It reports Runtime catalog registration, lifecycle initialization, and health. It iterates the Runtime catalog; absence from the returned array is not automatically an explicit NotRegistered fact.

**Required target:**

- Keep installation Unknown until an authoritative package-presence source exists. Do not claim that catalog registration proves package installation.
- Keep compatibility Unknown/NotEvaluated until the evaluator has the verified Gateway/SDK/Ocelot/TFM facts needed to make the claim. Use known facts when they are sufficient; never overstate compatibility.
- Report explicit NotRegistered only when the Gateway contract can reliably establish it for a known Plugin identity. Otherwise return Unknown.
- Add exact Active Release correlation as described in GAP-008.
- Preserve bounded health evaluation and secret-free diagnostics.
- Inventory remains observational and advisory.

### GAP-012 — API exposes old Plugin lifecycle operations and misleading names

**Severity:** P1  
**Primary files:**

- `src/BitWrite.OcelotConsole.Api/Controllers/PluginsController.cs`
- `src/BitWrite.OcelotConsole.Api/DTOs/PluginDtos.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/PluginQueriesCommands.cs`
- Plugin Application handlers under `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/`

Current API exposes POST install, PATCH enable/disable, DELETE uninstall, PUT upgrade, and PUT Plugin-wide configuration. The Install handler does not deploy a package to Gateway Nodes; it registers a record based on a Control Plane-local catalog implementation. Uninstall currently marks the record disabled and persists it rather than representing a true package uninstall.

**Required target (PE-06.02 owns endpoint implementation):**

- Distinguish catalog discovery from registered Plugin listing.
- Name the registration operation `Register`, not `Install`.
- Registration validates and stores the Manifest; it does not deploy a package.
- Remove Plugin-wide Enable/Disable endpoints. Activation operations must address the approved scope model and must not create a Plugin-level flag.
- Remove Plugin-wide Configuration endpoint. Configuration operations must address Gateway, Service, or Route settings according to PluginGroup.
- Do not expose package Upgrade/Install/Uninstall commands without an actual package distribution mechanism.
- Unregister is a Control Plane registration operation and must respect Snapshot/draft/current-reference protections.
- API responses must not fabricate Gateway package, health, compatibility, or Active state.
- Return explicit discovery/registration/runtime states with clear ownership and freshness.

### GAP-013 — Dashboard still presents registration as installation and exposes legacy controls

**Severity:** P1  
**Primary file:** `dashboard/src/features/plugins/plugin-page.tsx`

The current page has Available/Installed sections, calls install/enable/disable/uninstall mutations, displays Plugin.Scope, IsEnabled, and Plugin-wide Configuration, and describes the available catalog as discovered “on this host”.

**Required target (PE-06.03 through PE-06.06 own UI implementation):**

- Present discovered catalog entries separately from Control Plane registered Plugins.
- Use PluginGroup (Gateway / ServiceRoute), not legacy PluginScope.
- Do not show a Plugin-wide Enabled badge or Enable/Disable controls.
- Do not show Plugin-wide Configuration. Link configuration editing to the permitted Gateway/Service/Route resource.
- Show Gateway package/runtime inventory as per-Node advisory observations, with Unknown/Stale explicit.
- Never label Control Plane registration as Gateway package installation.
- Internal Middleware/Handlers/services may be descriptive details only; never independent management rows.

### GAP-014 — SDK contracts do not expose the new Plugin lifecycle and typed inventory

**Severity:** P1  
**Primary files:**

- `src/BitWrite.OcelotConsole.SDK/Models/Responses/RuntimeResponses.cs`
- `src/BitWrite.OcelotConsole.SDK/Clients/RuntimeClient.cs`
- SDK project files under `src/BitWrite.OcelotConsole.SDK/`

The SDK Runtime response carries inventory JSON as JsonElement and exposes no typed per-Plugin observations. The SDK tree has no Plugin catalog/registration client.

**Required target:**

- Add typed DTOs for the new registration/catalog and per-Node inventory contracts as API ownership is completed.
- SDK models must preserve exact Environment, Gateway, Node, Publication, Snapshot, and Plugin identities.
- Do not expose session tokens or bootstrap secrets in read models.
- Do not add package deployment operations to the SDK without an approved distribution mechanism.

### GAP-015 — Residual Capability terminology requires a targeted, usage-based cleanup

**Severity:** P1/P2  
**Primary files:**

- `src/BitWrite.OcelotConsole.Domain/Services/OcelotCapabilityResolver.cs`
- `src/BitWrite.OcelotConsole.Domain/ValueObjects/Identity/IdentityValueObjects.cs` (`CapabilityKey`)
- `src/BitWrite.OcelotConsole.Domain/ValueObjects/Status/StatusValueObjects.cs` (`CapabilityScope`)
- `src/BitWrite.OcelotConsole.Application/Interfaces/IOcelotCapabilityResolver.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Adapters/OcelotCapabilityResolverAdapter.cs`
- related tests, including `RouteCapabilityEmissionTests.cs`

The current resolver mixes Ocelot feature/version support with old `plugin-*` capability entries. This is not permission to reintroduce the old Plugin Capability model.

**Required target:**

- Search every reference and DI registration before removal or rename.
- Preserve any genuinely required Ocelot-native feature/version validation, but express it as Ocelot feature support rather than an independently managed Plugin Capability model.
- Remove Plugin-specific `plugin-authentication`, `plugin-authorization`, and `plugin-rate-limiting` Capability entries if they are still active; Plugin behavior is represented by Plugin Manifest, PluginGroup, Plugin Configuration, Activation, and Execution Plan.
- Remove unused `CapabilityKey`, `CapabilityScope`, and `IOcelotCapabilityResolver` only after proving no required Ocelot-native feature validation depends on them.
- Do not introduce a replacement entity named Capability, PluginCapability, or equivalent.
- Keep tests for actual Ocelot configuration expressibility; rename them to describe Ocelot feature/version behavior if that is what they test.

### GAP-016 — Legacy Plugin events and repository persistence still encode installation

**Severity:** P1  
**Primary files:**

- `src/BitWrite.OcelotConsole.Domain/Events/DomainEvents.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginRepository.cs`
- `src/BitWrite.OcelotConsole.Application/Interfaces/IPluginRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Adapters/PluginRepositoryAdapter.cs`

The Redis repository persists old lifecycle fields and the event model uses Installed/Enabled/Uninstalled language.

**Required target:**

- Persist registration metadata only in the Plugin registration record.
- Keep Plugin registration identity stable and independent from Gateway Node inventory.
- Use registration-oriented domain events and audit action names.
- Keep Plugin registration global to the Control Plane unless an existing approved Environment-specific rule says otherwise; Activation and configuration remain Environment/resource scoped.
- Remove old Redis fields and indexes as part of the owning transition. Do not silently reinterpret old IsEnabled/InstalledAt/Configuration values as new runtime observations.
- Do not build a long-term dual-read/dual-write adapter.

### GAP-017 — Existing sample and test assets need ownership-based review, not blanket deletion

**Severity:** P2  
**Relevant paths:**

- `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/`
- `samples/ThirdParty.ConfigurationPlugin/`
- `samples/ThirdParty.RuntimePlugin/`
- `samples/ThirdParty.Plugin.Abstractions.Sample/`
- Plugin-related test projects under `tests/`

The RateLimiting sample implements the new `IConfigurationPlugin` contract and should not be deleted merely because its folder name contains Plugin. The third-party Configuration and Runtime samples use the new public abstractions. The descriptor-only sample uses the new Plugin.Abstractions package.

**Required target:**

- Keep and update contract-compliant samples.
- Ensure sample schemas declare the scopes they actually support.
- Remove only samples or projects proven to depend on superseded legacy contracts.
- Keep package-boundary tests for Plugin.Abstractions, Plugin.Configuration, and Gateway.Abstractions.
- Add architecture tests that prevent future references to removed legacy contracts and Plugin-wide lifecycle flags.

---

## 5. Existing implementation that is already aligned and must be preserved

The following work is not a rewrite target.

### 5.1 Plugin public contracts

- `Plugin.Abstractions` already defines PluginId, PluginManifest, PluginGroup, compatibility, dependencies, Provides/Requires, diagnostics, and semantic version.
- `Plugin.Configuration` already defines IConfigurationPlugin, ConfigurationSchema, ConfigurationScope, ConfigurationTarget, validation, and contribution contracts.
- `Gateway.Abstractions` already defines IRuntimePlugin, Runtime catalog/lifecycle, Runtime services/extensions, health, diagnostics, PluginExecutionPlan, and Runtime inventory contracts.

Preserve public package boundaries and compatibility tests. Only extend contracts where the approved architecture requires missing evidence.

### 5.2 PE-04 Activation and Execution Plan

Preserve:

- `PluginActivation`
- `PluginActivationScope`
- `PluginActivationBinding`
- `PluginActivationProfile`
- `PluginActivationResolver`
- `PluginExecutionPlanBuilder`
- `PluginExecutionValidator`
- immutable `PluginExecutionPlan`
- Gateway and ServiceRoute independent order lists
- Route.Key keyed ServiceRoute plans
- strict validation and no partial valid plan

**Important correction:** `PluginActivationScope` already exists in `Domain/Aggregates/Plugin/PluginActivation.cs`. Do not add a duplicate type or replace it with a new concept.

### 5.3 Service and Route bindings

Preserve the existing model where Service and Route aggregates own Plugin bindings. `PluginBinding` already separates:

- PluginId
- Required reference-availability semantics
- Configuration
- Activation

Preserve Route-over-Service full Configuration replacement and Activation inheritance. Correct only the remaining legacy coupling described in GAP-006 and schema handling described in GAP-005.

### 5.4 PE-05 Snapshot, Publication, and activation

Preserve the existing immutable Snapshot artifact chain, Plugin lock/provenance, environment-wide Publication, direct PublicationId CurrentVersion, rollback, RequestGate, last-known-good behavior, reliable activation results, and reconciliation. Do not modify these semantics as part of Plugin lifecycle cleanup.

### 5.5 Gateway session fencing

Preserve the existing generation/session/token/lease and sequence-based stale-report protection. Extend its identity to a Gateway Node; do not replace it with weaker non-atomic logic.

---

## 6. Target ownership and project boundaries

| Concern | Target owner | Must not be owned by |
|---|---|---|
| Plugin public identity and Manifest contract | Plugin.Abstractions | Domain-specific API DTOs |
| Control Plane Configuration Plugin contract/schema/contribution | Plugin.Configuration | Plugin Domain aggregate |
| Runtime Plugin and Gateway Host contract | Gateway.Abstractions | Control Plane Domain |
| Plugin registration and validated metadata | Domain Plugin aggregate | Gateway Node or Runtime catalog |
| Desired Activation | PluginActivation / PluginActivationProfile / Service / Route | Plugin.IsEnabled |
| Gateway Plugin Configuration | Environment-wide desired Gateway settings | Plugin.Configuration property |
| ServiceRoute Configuration | Service/Route PluginBinding | Plugin.Configuration property |
| Runtime Plugin observations | Gateway Node inventory contract + Application read projection + Infrastructure persistence | Plugin registration aggregate |
| Active Release identity | Existing Publication/Snapshot activation chain and Gateway Node report | SnapshotVersion alone |
| API contracts | API DTOs mapped from Application models | Direct Redis JSON |
| Dashboard | API/SDK lifecycle contracts | Legacy IsEnabled/Scope fields |

Domain must remain independent from Gateway Runtime implementation contracts. Do not add a Domain reference to `Gateway.Abstractions` or `Plugin.Configuration`. Application may coordinate public Plugin and Gateway contracts and map them into Domain values. Keep package-boundary tests.

---

## 7. Required Redis model

The exact key names can be adjusted to existing Redis naming conventions, but ownership and invariants below are mandatory.

### 7.1 Plugin registration

- One stable registration record per PluginId.
- Persist validated Manifest metadata.
- Do not persist Gateway package presence, Runtime registration, initialization, compatibility, health, or Active state here.
- No Plugin-wide IsEnabled or Plugin-wide Configuration field.
- Registration index is independent from Gateway Node inventory.

### 7.2 Gateway aggregate and Node identity

- Each independently provisioned Gateway Node has one Gateway aggregate record and one unique stable GatewayId.
- GatewayId remains stable across process restarts; a newly provisioned Node receives a new GatewayId.
- Gateway records are explicitly associated with an Environment; NodeName is unique within that Environment.
- There is no separate stable GatewayNodeId/NodeId. Registration, session, heartbeat, inventory, and fencing are keyed directly by GatewayId.
- SessionId and fencing token are ephemeral process-session state and change on restart/re-registration.
- Multiple Gateway records in one Environment have independent sessions and inventory, but share the same Environment-wide desired state and CurrentVersion Publication.

### 7.3 Per-Node inventory

Persist:

- Node identity and Environment.
- Current session identity, registration generation, fencing token, and last heartbeat/lease.
- Latest accepted report metadata: reportId, sequence, collectedAt, acceptedAt, outcome.
- Latest accepted raw report.
- Last complete raw report.
- Latest collection attempt and safe diagnostics.
- Typed per-Plugin observations.

Every typed observation must be fenced by the same accepted report identity and current session. A stale report cannot overwrite a newer report or a new session.

Do not persist an unbounded history of every inventory report in PE-06.01. Keep current/last-complete/last-attempt views unless a separately approved retention requirement exists.

---

## 8. Required API and UI behavior by issue

The following is the target contract sequence. Implementation ownership remains with the listed issue.

### PE-06.01 — Lifecycle and inventory foundation (#805)

Deliver:

- Plugin registration Domain model and persistence separation.
- Gateway aggregate identity and process-session alignment.
- Per-Node typed inventory persistence and read model.
- Session-fenced observations and explicit freshness/Unknown semantics.
- Exact active Publication/Snapshot correlation.
- Unit, Redis integration, and API contract tests for the foundations.

Do not implement the full Plugin API redesign or Dashboard redesign in this issue.

### PE-06.02 — Plugin API lifecycle semantics (#806)

Deliver:

- Catalog discovery endpoints that return discovered Manifest metadata and diagnostics.
- Registration endpoints that register/update/unregister Control Plane metadata.
- Activation endpoints or existing resource APIs that operate on approved scopes only.
- Configuration endpoints scoped to Gateway, Service, or Route.
- No Plugin-wide Enable/Disable or Plugin-wide Configuration.
- No package deployment commands.
- Typed inventory/operational status query contracts.
- Stable identity and explicit lifecycle semantics in all DTOs.

### PE-06.03 — Plugin catalog UI (#807)

Deliver:

- Separate discovered catalog and Control Plane registered Plugin views.
- Manifest metadata and PluginGroup display.
- Registration actions only; do not label them package installation.
- No Plugin-wide Enabled/Disabled controls.
- No internal component as an independently managed row.

### PE-06.04 — Schema-driven Configuration editor (#808)

Deliver:

- Schema-aware editors for supported Configuration scopes.
- Gateway schema for Gateway Plugins.
- Service and Route schemas for ServiceRoute Plugins.
- Safe JSON fallback where schema-driven form generation is unsupported.
- Server-side validation remains authoritative.
- Explicit defaults and precedence; secret values are not exposed.

### PE-06.05 — Service/Route editor (#809)

Deliver:

- ServiceRoute Plugin bindings by stable PluginId.
- Service and Route Configuration with full Route replacement.
- Activation state and Configuration source displayed independently.
- Gateway Plugins excluded from Service/Route editors.
- Required/optional binding availability semantics explicit.
- Preview matches the exact Snapshot Execution Plan.

### PE-06.06 — Gateway inventory and Activation views (#810)

Deliver:

- Environment view with independently identified Gateway Node records.
- Per-Node freshness and session evidence.
- Independent package, registration, initialization, compatibility, health, and Active observations.
- Exact active Publication/Snapshot identity.
- Route-specific Active information for ServiceRoute Plugins.
- Failed activation diagnostics independent from Publication status.
- Advisory-only presentation; inventory is not a Publication prerequisite.

### PE-06.07 — Replace legacy Plugin records and Route bindings (#811)

Deliver:

- Replace legacy persisted Plugin records and obsolete binding representation with the new registration/Manifest identity lifecycle.
- Remove obsolete data structures and persistence fields.
- No compatibility adapter or data migration layer.
- Development Redis reset/manual remediation documented and deterministic.
- Preserve retained Snapshot/Publication artifact integrity and deletion protections.

### PE-02.08 — Final repository-wide legacy cleanup

Execute only after all owning issues are complete. Sweep production code, tests, samples, docs, DI, and package references for residual legacy contracts. Remove only unowned residuals; return unfinished work to the owning issue.

---

## 9. Test and verification requirements

Do not weaken or delete existing PE-04/PE-05 tests to make the refactor pass.

### 9.1 Domain and Application

Add/adjust tests proving:

- Registration does not imply package presence or Activation.
- Plugin registration has no Plugin-wide Enabled state.
- Manifest Group and version are persisted and stable.
- Invalid Manifest metadata cannot be registered.
- Global Activation cannot be Inherit.
- Gateway Plugins reject Service/Route Activation bindings.
- ServiceRoute Plugins accept the approved Activation hierarchy.
- Route Activation overrides Service Activation according to the approved nearest-explicit rule.
- Route Configuration fully replaces Service Configuration.
- Service and Route schema validation uses the correct source scope.
- Required/optional reference semantics do not use Plugin.IsEnabled.
- Inactive Plugins are excluded from Snapshot/Execution Plan.
- No active Plugin is silently omitted because the in-memory catalog lacks its implementation.

### 9.2 Gateway Node and session tests

Add/adjust tests proving:

- Multiple Gateway aggregate records can belong to one Environment, each with a distinct stable GatewayId.
- Gateway aggregates in different Environments are isolated.
- Each Node has an independent session and lease.
- A stale session cannot update inventory after a new session is acquired.
- A lower/equal sequence in the same session is rejected/ignored.
- A new session can start a new sequence stream without accepting old-session reports.
- ReportId and typed projections are updated atomically.
- A partial report never deletes omitted observations.
- A failed/invalid report does not erase the last accepted/last complete inventory.
- Stale/no report resolves to Unknown/Stale, not a negative state.
- Freshness calculations use one documented time unit and threshold.

### 9.3 Inventory and Active Release tests

Add/adjust tests proving:

- Package presence is not inferred from Runtime catalog registration.
- Compatibility remains Unknown/NotEvaluated without sufficient verified host facts.
- Explicit NotRegistered is emitted only when the Gateway contract establishes it.
- Active is correlated to exact PublicationId and SnapshotId.
- SnapshotVersion alone cannot establish Publication identity.
- Gateway Plugin Active is associated with the Gateway section of the exact active plan.
- ServiceRoute Plugin Active includes the Route.Key scope where it is active.
- Runtime health and Active Release membership remain independent.
- Inventory never gates Publication or changes Publication status.

### 9.4 API/SDK and architecture tests

Add/adjust tests proving:

- Registration endpoints do not claim package deployment.
- No Plugin-wide Enable/Disable API remains.
- No Plugin-wide Configuration endpoint remains.
- Runtime inventory responses are typed and freshness-aware.
- Session tokens/bootstrap secrets are never returned by read APIs.
- SDK contracts match API contracts.
- Domain has no dependency on Gateway Runtime or Plugin Configuration implementation packages.
- No production references to removed legacy Plugin lifecycle contracts remain after PE-06.07/PE-02.08.
- No Capability entity or independently managed sub-Plugin concept is introduced.

### 9.5 Regression gate

Run focused tests after each phase, then the full solution test suite. Preserve existing PE-05 publication, rollback, activation, reconciliation, and artifact-integrity tests. Report exact test commands and results; do not claim CI success unless a GitHub Actions run confirms it.

---

## 10. Explicit non-goals

This work must not:

- Redesign the Plugin-first architecture.
- Reintroduce Capability, Provider/Consumer entities, or a generic dependency graph.
- Implement a Plugin Repository or package distribution mechanism.
- Implement remote package installation or deployment.
- Add per-Node Activation or per-Node Publication selection.
- Add a new ReleaseId.
- Replace the PE-05 activation pipeline.
- Make inventory a mandatory live Publication preflight.
- Rebuild the Gateway pipeline stages already completed in PE-03.
- Add a long-term legacy data compatibility adapter.
- Perform unrelated refactors in IAM, licensing, or general Ocelot configuration.

---

## 11. Implementation acceptance checklist

The implementation is ready to begin only when the coding model can answer all of these from this document and the canonical architecture without making new architecture decisions:

- [ ] Plugin remains the primary managed unit and the Domain Plugin aggregate represents registration only.
- [ ] Manifest discovery, registration, Activation, Configuration, package presence, Runtime state, health, and Active Release are separate.
- [ ] PluginGroup is persisted with registration metadata.
- [ ] Plugin-wide IsEnabled, PluginScope, and Plugin.Configuration are removed from the target model.
- [ ] Existing PE-04 Activation model is preserved; PluginActivationScope is reused, not duplicated.
- [ ] Gateway Plugin Configuration is owned by Environment-wide Gateway settings.
- [ ] ServiceRoute Configuration remains Service/Route scoped with full Route replacement.
- [ ] Configuration schemas are requested and validated at the correct scopes.
- [ ] GatewayId is the stable identity of one Gateway aggregate/Node; no second stable GatewayNodeId/NodeId exists.
- [ ] Multiple Nodes can report independently under one Environment Gateway deployment.
- [ ] Inventory is typed, per Node, freshness-aware, and fenced by current session/report identity.
- [ ] Active state carries exact PublicationId/SnapshotId and route scope where applicable.
- [ ] Inventory remains advisory and does not change Publication semantics.
- [ ] API, SDK, and Dashboard follow the lifecycle model in their owning PE-06 issues.
- [ ] Redis reset/remediation is explicit; no legacy compatibility adapter is introduced.
- [ ] Existing PE-04/PE-05 behavior and tests remain intact.
- [ ] PE-02.08 cleanup runs only after all owning issues are complete.

---

## 12. Source files reviewed

The analysis specifically inspected the following representative source areas (the implementation model must still perform a repository-wide reference search before deleting or renaming symbols):

- Domain: Plugin, PluginActivation, PluginActivationProfile, Gateway, RuntimeInstance, Service, Route, Publication, Snapshot, PluginScope/Capability value objects, OcelotCapabilityResolver.
- Plugin contracts: PluginManifest, PluginGroup, ConfigurationScope, IConfigurationPlugin, ConfigurationSchema, ConfigurationTarget.
- Gateway contracts/runtime: GatewayIdentity, RuntimePluginInventory, RuntimePluginLifecycle, ActiveGatewayRelease, RuntimePluginInventoryCollector.
- Application: Plugin registration handlers, PluginActivationResolver, PluginConfigurationResolver, PluginBindingResolver, PluginExecutionPlanBuilder, PluginExecutionConfigurationCaptureProvider, Gateway registration/session use cases, GatewayInventoryReadModel.
- Infrastructure: ConfigurationPluginAssemblyLoader, ConfigurationPluginCatalog, PluginRepository, PluginActivationProfileRepository, GatewayRepository, RedisGatewaySessionRepository, GatewayInventoryReadService, RedisKeyHelper.
- API: PluginsController, PluginDtos, GatewaysController, GatewayDtos, RuntimeController, RuntimeDtos.
- SDK: RuntimeClient and Runtime response DTOs.
- Dashboard: `dashboard/src/features/plugins/plugin-page.tsx`.
- Tests: Plugin Activation/Configuration/Plan tests, Plugin binding/discovery/end-to-end tests, Runtime inventory collector tests, Redis Gateway inventory/session tests, Gateway inventory API contract tests, and package-boundary tests.

The above list is an evidence index, not permission to limit implementation searches to these files. Before changing or deleting any symbol, search all production, test, sample, DI, project-reference, and documentation usages.


---

## 13. Normative implementation decisions — PE-06.01 boundary clarification

This section resolves the implementation-boundary questions that could otherwise cause an implementation model to invent transitional architecture. It is normative and takes precedence over any softer wording elsewhere in this document. It does not supersede the canonical architecture or the PE-06 issue ownership.

### 13.1 Persistence transition: no dual model

1. PE-06.01 introduces and uses the new registration and per-Node observation persistence model for the code paths it owns.
2. PE-06.01 must not implement dual-read, dual-write, fallback, or a long-lived compatibility adapter between legacy Plugin fields and the new model.
3. Do not reinterpret legacy `IsEnabled`, `InstalledAt`, `Scope`, or Plugin-wide `Configuration` as package or Gateway Runtime observations.
4. The development environment may be reset. Before switching a development deployment to the new schema, document the exact Redis reset/manual remediation steps and their impact. Do not silently flush Redis as part of application startup, tests, or deployment.
5. Existing immutable Snapshot/Publication artifacts and their Plugin locks must not be rewritten or mutated. If old development data prevents a clean transition, document the explicit reset required; do not fabricate new Manifest or package facts from old records.
6. PE-06.07 owns the final removal/replacement sweep for obsolete Plugin records and Route binding persistence. PE-02.08 owns the final repository-wide residual cleanup. These later issues do not mean PE-06.01 should retain legacy runtime behavior in the new code paths.

### 13.2 API boundary: foundation contracts only in PE-06.01

1. PE-06.01 may change internal Application read models, persistence models, Gateway reporting contracts, and the minimum API DTO/endpoint surface strictly required to expose and test the new typed inventory and exact active Release correlation.
2. PE-06.01 must not redesign the Plugin management endpoint lifecycle. Existing Install/Enable/Disable/Upgrade/Uninstall endpoint redesign, route naming, request/response semantics, and catalog-versus-registration UX belong to PE-06.02.
3. PE-06.01 must not add new package deployment operations or imply that an API call deploys a package.
4. Where an existing endpoint cannot truthfully represent the new model, PE-06.01 must not preserve a misleading response by inventing data. Either introduce a clearly scoped additive foundation contract needed for the issue's acceptance criteria or leave the lifecycle endpoint change to PE-06.02 and record the dependency explicitly.
5. SDK DTO changes in PE-06.01 are limited to matching the foundation inventory/read contracts introduced in this issue. Full Plugin catalog/registration client redesign belongs to PE-06.02.
6. No Dashboard work is included in PE-06.01.

### 13.3 Gateway configuration ownership

1. Gateway Plugin Configuration is desired configuration owned by the Gateway aggregate/Node in an Environment.
2. It must be stored with the existing Gateway configuration/settings ownership and participate in the existing Snapshot capture/composition path. Do not create a new Plugin-wide configuration store, a second Gateway configuration aggregate, or an Ocelot GlobalConfiguration field for it.
3. If the current Gateway aggregate/persistence shape cannot hold the required scoped configuration cleanly, extend the existing Gateway configuration/settings model rather than inventing another aggregate. Record the exact storage location and serialization contract in the PE-06.01 implementation notes/tests.
4. Gateway Plugin Configuration is not per Node. All Nodes for the same Environment Gateway deployment consume the same desired configuration through the Environment Snapshot/Publication flow.
5. ServiceRoute Plugin Configuration remains on Service/Route Plugin bindings. Route fully replaces Service configuration for the same Plugin; no merge and no Plugin-wide fallback.
6. Activation remains independent and uses the existing PE-04 model.

### 13.4 Gateway and Gateway Node identity

1. `GatewayId` identifies the logical Gateway deployment associated with an Environment.
2. `GatewayNodeId` identifies one provisioned Gateway replica/node within that deployment. It is stable across process restarts of that provisioned Node.
3. `SessionId` and fencing token identify a process session and change when that Node reconnects/restarts. They are not substitutes for GatewayNodeId.
4. Multiple GatewayNodeIds may belong to one GatewayId. Each Node has independent heartbeat, lease, inventory, and session fencing.
5. Node replacement is represented by a new GatewayNodeId; it must not impersonate an existing Node merely by reusing its session.
6. Environment membership must be validated against the logical Gateway deployment. Never use a global Gateway count to resolve the active Environment's Gateway identity.

### 13.5 Inventory observation semantics

For each Node and Plugin, preserve independent dimensions:

- Package presence: `Installed`, `NotInstalled`, or `Unknown`.
- Runtime catalog registration: `Registered`, `NotRegistered`, or `Unknown`.
- Initialization: `Initialized`, `NotInitialized`, `Failed`, or `Unknown`.
- Compatibility: `Compatible`, `Incompatible`, `NotEvaluated`, or `Unknown`.
- Health: `Healthy`, `Unhealthy`, `Degraded`, or `Unknown`.
- Active Release membership: `Active`, `Inactive`, or `Unknown`, always correlated to exact PublicationId and SnapshotId. For ServiceRoute Plugins, include the Route.Key set for which Active is established.

These are conceptual value sets; reuse existing contract enums/value objects where semantically identical. Do not duplicate types simply to match these words.

Rules:

- Absence from a partial report is not negative evidence.
- A failed or invalid collection attempt does not erase the last accepted observation.
- A complete report may establish NotRegistered only if its contract guarantees a complete view of the relevant Runtime catalog. It cannot prove package absence unless the package source itself is authoritative and complete.
- Package presence remains Unknown until a real package-presence source is implemented. Do not infer it from Runtime catalog registration or assembly load.
- Compatibility remains NotEvaluated/Unknown until all facts required by the compatibility declaration are available and evaluated.
- Active cannot be inferred from SnapshotVersion, Plugin registration, package presence, or Activation intent. If exact active Publication/Snapshot identity is unavailable, Active is Unknown.
- Staleness is metadata about evidence freshness and does not overwrite the last observed value. API/UI may present an old value with Stale freshness, but must not convert it to a new negative fact.

### 13.6 PE-05 invariants are regression boundaries

PE-06.01 must not change:

- Environment-wide Publication registration and CurrentVersion semantics.
- Latest Publication versus CurrentVersion distinction.
- Rollback selecting an existing valid Publication with atomic CurrentVersion compare-and-swap.
- Snapshot artifact immutability, Plugin lock, provenance, and aggregate hash.
- RequestGate, release dispatch cache, per-release immutable dispatch chain, and last-known-good activation behavior.
- Gateway activation/reconciliation retry semantics and Publication status ownership.

The only allowed PE-05-facing changes are additive identity/observation fields needed to report which exact already-active Publication and Snapshot a Node is running. They must not alter publication or activation decisions.

### 13.7 Required PE-06.01 delivery notes

The PE-06.01 PR description and implementation notes must include:

- Final Domain model and ownership table.
- Exact Manifest fields persisted and validation source.
- Exact Redis key schema, TTL/retention rules, and atomic Lua fencing inputs.
- GatewayId/GatewayNodeId/SessionId lifecycle and registration rules.
- Exact active Publication/Snapshot propagation path from the existing activation result to inventory report.
- Configuration storage location and Snapshot capture path for Gateway Plugin settings.
- Explicit development reset/manual remediation commands and affected data.
- API/SDK contract changes included in PE-06.01 and endpoint redesign deferred to PE-06.02.
- Focused and full test commands/results, clearly distinguishing local results from CI.

If any item cannot be implemented without changing an approved architectural invariant, stop and report the precise conflict. Do not silently invent a new model.


## Approved architecture decision — Gateway identity and Environment-wide convergence (2026-12-19)

This decision supersedes conflicting assumptions in earlier gap findings and implementation guidance.

1. One independently running/provisioned Ocelot Gateway Node equals one Gateway Aggregate Root record in Control Plane. Multiple Nodes in one Environment are multiple Gateway aggregate records.
2. Every Gateway record has its own unique stable GatewayId, explicit Environment, and Environment-unique NodeName. GatewayId is the Node/Gateway aggregate identity, remains stable across process restarts, and is newly assigned to a newly provisioned Node.
3. SessionId and fencing token are ephemeral process-session identity. A restart keeps GatewayId and creates a new session identity.
4. A separate stable GatewayNodeId/NodeId is redundant and prohibited. Remove it from configuration, registration, public abstractions, persistence keys, and inventory identity. Key these concerns by GatewayId.
5. Gateway aggregates are separate identities, not separate desired-state targets. All active Nodes in an Environment must have exactly the same effective Ocelot configuration, Gateway Plugin activation/configuration, Plugin versions/content, and execution plan. No per-Node desired-state override is allowed.
6. Snapshot composition must consume one deterministic Environment-wide desired state. It must not select an arbitrary Gateway record. Conflicting per-Gateway settings must fail closed or be resolved by a separately specified Environment-level authority; never publish divergent Node-specific snapshots.
7. Publication and CurrentVersion are Environment-wide. Every active Node must apply the exact Publication referenced by CurrentVersion; temporarily offline Nodes converge on reconnect/reconciliation. Publication does not wait for every Node to be online; inventory remains advisory.
8. Rollback may point CurrentVersion to an older Publication. Node convergence follows CurrentVersion, not Publication chronology.
9. Temporary Node outage is not deletion. Decommissioning must explicitly disable/fence future registration and activation before any record is retired. Preserve history/audit.
10. Kubernetes Pod identity provisioning and autoscaling are deferred and must not expand PE-06.01 scope.

Required implementation guardrail: PE-06.01 must not implement a shared Gateway with child GatewayNodes, nor retain two stable identifiers for the same Node. It must implement the identity and convergence rules above.
