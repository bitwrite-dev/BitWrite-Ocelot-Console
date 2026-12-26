# Plugin Package Resolution and Runtime Loading — Design Investigation

**Status:** Investigation only. No package format, repository product, trust policy, or assembly-loading strategy is approved here.

**Authorities:** `BitWrite-Plugin-Ecosystem-Architecture-EN.md` is the architectural authority; `BitWrite-Plugin-Ecosystem-Backlog.md` owns delivery planning. This document does not override either.

## 1. Purpose

The approved architecture requires independently installable Plugin packages. Installing or updating one must not require rebuilding/re-releasing the Gateway Host. At startup or Snapshot application, the Gateway must retrieve the exact packages required by the selected Release, verify them, load compatible implementations, register their services, and compose their Runtime contributions.

The current Runtime catalog is based on explicit compile-time `IRuntimePlugin` registrations. `AddBitWritePlugin<TPlugin>()` is useful for the existing Runtime foundation and tests, but it does not satisfy independent package installation. The Consumers PR must therefore not wire its implementation into Gateway Node startup.

## 2. Architectural constraints

- Plugin remains the only independently managed, configured, activated, validated, snapshotted, and executed unit. Do not introduce Capability or a secondary installable entity.
- Runtime execution remains in-process. No mandatory Agent or Sidecar.
- Only trusted Plugin code may execute. `AssemblyLoadContext` is not a security sandbox.
- Arbitrary DLL loading and Gateway directory scanning are prohibited.
- A Snapshot contains active Plugins only and locks each by Plugin ID, exact package version, and content digest. Package binaries remain outside the Snapshot.
- Installed does not mean active. An installed but inactive Plugin must not be loaded or executed.
- Every Gateway Node in an Environment converges to the same `CurrentVersion` Publication and exact package content.
- Gateway inventory is observed state; Control Plane registration and Snapshot inclusion do not prove package presence or Runtime registration.
- Startup and Snapshot application are valid loading/recomposition boundaries. In-process hot reload is not a requirement.
- Preserve the existing PE-05.05 Request Gate and atomic Release activation path; do not create a second activation pipeline.

## 3. Current implementation baseline

### Existing foundations

1. `Plugin.Abstractions` defines public Plugin/Manifest contracts and validation.
2. `Gateway.Abstractions` defines Runtime Plugin contracts, lifecycle, diagnostics, extension registration, and an immutable catalog.
3. `AddBitWritePlugin<TPlugin>()` registers a concrete Plugin type with the Gateway Host DI container.
4. `RuntimePluginCatalog.Create(IEnumerable<IRuntimePlugin>)` validates and catalogs the instances supplied by the Host.
5. The catalog exposes `RuntimePluginPackageInfo`, but its own contract describes package identifiers/digests as declared Manifest metadata; it does not verify bytes, signatures, or authenticity.
6. Snapshot composition creates a Plugin Lock with Plugin ID, exact package version, and content digest for active plan entries.
7. Gateway Release activation already retrieves/verifies Snapshot artifacts and applies the exact Runtime plan through the Request Gate.
8. Gateway inventory reports package/Runtime observations.

### Missing independent-installation path

The inspected compile-time catalog and Host registration path do not provide a trusted Plugin package repository/distribution client; resolution of an exact Plugin Lock entry into package bytes; an immutable package cache and cache-integrity/recovery policy; verification of retrieved package bytes against the Snapshot digest before loading; publisher trust and package-signature policy; a finalized package layout and runtime entry-point contract; Runtime instantiation from an independently installed package without a compile-time Gateway reference; dependency conflict/isolation rules for independently versioned Plugin packages; or an end-to-end install/activate flow that leaves the Gateway Host binary unchanged.

**Important distinction:** Manifest metadata is not proof of package presence. A Plugin Lock digest is desired identity, not proof that bytes were retrieved or verified. A matching digest proves byte equality with the expected digest; it does not independently establish publisher trust.

## 4. Target responsibility flow

```mermaid
flowchart TD
 A[Plugin package publication] --> B[Trusted distribution source]
 C[Snapshot composition] --> D[Plugin Lock: ID + version + digest]
 D --> E[Environment CurrentVersion Publication]
 E --> F[Gateway exact package resolution]
 B --> F
 F --> G[Verify identity, digest, trust and compatibility]
 G --> H[Load through approved Runtime boundary]
 H --> I[Create Plugin instance and register Host contributions]
 I --> J[Apply exact Runtime plan atomically]
 J --> K[Report Gateway package and Runtime observations]
```

This flow is conceptual. It does not prescribe a product, API, protocol, package format, storage design, class name, or assembly-loading implementation.

### Control Plane

Owns Plugin registration, desired configuration, Snapshot validation/publication, and exact Plugin Lock creation. It must not infer Gateway package installation or health from registration or Snapshot inclusion. Publication remains Environment-wide and does not wait for live Gateway inventory.

### Repository / distribution source

Stores and distributes immutable published Plugin packages independently of Snapshots. The concrete repository and distribution topology remain open. It must return exact content by immutable identity and support retention required by Drafts and retained Snapshots/Publications.

### Gateway Runtime

Resolves only packages required by the selected Release; obtains them from an explicitly trusted source or a previously verified cache; verifies bytes and compatibility before executable loading; creates Plugin instances through stable Host contracts; composes only the active Plugins in the exact published plan; and reports actual observed state correlated with Publication/Snapshot and Gateway session identity.

### Snapshot / Publication

The Snapshot stores package references and exact digests, not binaries. Publication selects desired state; it does not itself install or activate packages. Startup recovery, Pub/Sub, and periodic Reconciliation must resolve the same `CurrentVersion` and share the existing activation path. Rollback must be able to retrieve the exact historical package bytes.

## 5. Open design questions — do not silently decide

### 5.1 Package format and entry point

- NuGet package or another immutable archive?
- File layout for Manifest, schema, runtime assemblies, dependencies, and resources?
- Stable entry-point/factory contract to instantiate a Plugin without a compile-time Host reference?
- How does package identity map to existing Plugin ID/version/digest fields?
- How are malformed packages and mismatched Manifest/package identities rejected?

The public SDK NuGet packages are not automatically the same thing as the executable Runtime Plugin package format.

### 5.2 Repository and distribution

- Immutable publication and retrieval contract.
- Gateway authentication/authorization to package sources.
- Environment/tenant isolation where applicable.
- Retry, timeout, offline behavior, cache location, content addressing, atomic writes, and corruption recovery.
- Retention/deletion constraints from Drafts, Snapshots, and Rollback Publications.
- Direct Repository retrieval versus a separate distribution/cache layer.

No vendor, hosting product, protocol, or topology is selected here.

### 5.3 Trust, integrity, and provenance

- Exact package digest algorithm and verification over complete package bytes.
- Publisher identity and trust policy.
- Whether signatures are required; signing identity, trust roots, rotation, and revocation.
- Binding signature metadata to the exact package digest.
- Whether Control Plane validation is additional to mandatory Gateway-side verification.
- Audit events and secret-free diagnostics for publication, retrieval, verification, and rejection.

A digest and a publisher signature answer different questions; neither should be silently substituted for the other.

### 5.4 Runtime loading and dependencies

- Whether `AssemblyLoadContext` and `AssemblyDependencyResolver` fit the selected package format.
- Which BitWrite contract and framework assemblies are shared with the Host.
- Dependency conflict/isolation or rejection policy.
- Duplicate Plugin identity and incompatible SDK/Host/Ocelot handling.
- Integration with existing Runtime lifecycle and extension registries.
- Whether unloading is needed; do not promise reliable unload/hot reload without evidence.
- Failure cleanup and Last Known-Good restoration.

Loading is not sandboxing. Plugin code remains trusted in-process code.

### 5.5 Snapshot activation and cache

- Exact ordering of artifact verification, package resolution, package verification, and Request Gate closure.
- Retrieve/verify before Gate closure wherever practical.
- Behavior when Repository is unavailable but the exact verified package is cached.
- Fail-closed behavior for missing, altered, incompatible, or untrusted packages.
- Retaining previous active package versions for Last Known-Good restoration.
- One shared path for startup, notification, and periodic Reconciliation.
- Ensuring inactive installed packages remain unloaded.

## 6. Proposed delivery sequence

| Stage | Deliverable | Exit condition |
|---|---|---|
| A. Contract inventory | SDK, Manifest, Plugin Lock, Runtime catalog compatibility report | Reuse existing contracts where valid; list precise gaps |
| B. Package contract | Format, layout, entry point, dependencies, compatibility/versioning | Package can be inspected without executing its code |
| C. Trust/distribution | Repository contract, authentication, immutable retrieval, digest/signature policy, cache/retention | Gateway can obtain exact bytes and establish trust/integrity before loading |
| D. Runtime loading design | Host loading boundary, shared assembly policy, dependency strategy, lifecycle/failure behavior | Package can be admitted without compile-time Host reference |
| E. Snapshot integration | Plugin Lock → resolver → verified package → Runtime lifecycle | Published Release alone determines exact active packages |
| F. Vertical implementation | One official Plugin package end-to-end | New Plugin activates without rebuilding/redeploying Gateway Host |
| G. Operational hardening | Cache/offline/restart/rollback/diagnostics/security tests | All Nodes converge on identical package bytes; failures preserve Last Known-Good |

### Minimum end-to-end acceptance proof

1. Publish a new compatible Plugin package to the approved source.
2. Register/select it through the approved Control Plane workflow.
3. Activate it and create a Snapshot whose Plugin Lock contains exact version and digest.
4. Publish; the Publication becomes Environment `CurrentVersion`.
5. Start/reconcile a Gateway running the already deployed Host binary with no compile-time reference to the new Plugin.
6. Resolve, retrieve, verify, load, initialize, and activate the package against the published plan.
7. Report exact Publication/Snapshot, package identity/digest, and Runtime state.
8. A second Gateway converges to the same version and digest.
9. Negative tests reject modified bytes, incompatible metadata, untrusted publisher (if signatures are adopted), and unavailable required packages without partial activation.
10. Rollback retrieves and activates the exact historical package.

The Gateway Host binary hash must remain unchanged before and after the install.

## 7. Prohibited shortcuts

This design does not authorize directory scanning, arbitrary DLL loading, hard-coded per-Plugin Gateway registrations as the long-term installation mechanism, new Gateway Node ProjectReferences to individual Plugins, treating `AddBitWritePlugin<TPlugin>()` as independent installation, loading before verification, claiming `AssemblyLoadContext` is a sandbox, mandatory Agent/Sidecar, hot reload as a prerequisite, or a parallel activation pipeline.

Do not change Plugin scope, Activation hierarchy, Snapshot semantics, Publication identity, or Gateway Node desired-state rules as part of this work.

## 8. Consumers Plugin sample disposition

Consumers remains a source-level Gateway Plugin sample, not an installable/deployable package. Until the package contract and Runtime loading pipeline exist:

- Keep it out of the Gateway Node compile-time dependency graph.
- Do not call `AddBitWritePlugin<ConsumersPlugin>()` from Gateway startup.
- Do not advertise package installation or Snapshot activation as working.
- Retain its identity, Gateway group, configuration behavior, and tests as sample implementation material, subject to later validation against the final SDK/loading contract.

## 9. Required design review outputs

Before implementation, explicitly decide or defer: package format/layout; Manifest entry point; package version/compatibility; trusted repository/distribution; Gateway authentication; digest/signature policy; cache/retention; Runtime loading/dependency conflict strategy; Host-shared assembly policy; lifecycle failure/recovery; Snapshot Plugin Lock and PE-05.05 integration; and security/compatibility/end-to-end test gates.

Unresolved items remain open. Implementation must not invent a local workaround and present it as an approved architecture decision.

## 10. Source references

- `documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-EN.md` — §§2.1–2.3, 3.1, 6–9, 10, 12–14.
- `documents/plugins/BitWrite-Plugin-Ecosystem-Backlog.md` — invariants; PE-01 public SDK packaging; PE-03.03 compile-time Runtime catalog; PE-05.01 Plugin Lock; PE-05.03 Snapshot composition; PE-05.05 Gateway retrieval/verification/activation; PE-05.06 Reconciliation; PE-05.08 integration matrix.
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/IRuntimePluginCatalog.cs`.
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/RuntimePluginCatalog.cs`.
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/RuntimePluginPackageInfo.cs`.
- `src/BitWrite.OcelotConsole.Gateway.Ocelot/RuntimePluginServiceCollectionExtensions.cs`.
- `src/BitWrite.OcelotConsole.Application/UseCases/Snapshot/SnapshotManifestBuilder.cs`.
- `src/BitWrite.OcelotConsole.Plugin.Abstractions/PluginManifestValidator.cs`.

This document is an investigation and delivery proposal only. It does not amend the approved Architecture or close any open technical design decision.
