# Plugin Package Resolution and Runtime Loading — Design Investigation

**Status:** Version 1 package contract approved. Remaining work is limited to the minimum implementation design and vertical delivery needed to prove independent Plugin installation.

**Authorities:** `BitWrite-Plugin-Ecosystem-Architecture-EN.md` is the architectural authority; `BitWrite-Plugin-Ecosystem-Backlog.md` owns delivery planning. This document does not override either.

## 1. User-approved architectural decisions

The following decisions were confirmed by the product owner on 2026-12-26. They constrain the detailed design but do not prematurely select implementation libraries or APIs.

### 1.1 Package format

- Executable Runtime Plugin packages use the NuGet `.nupkg` format.
- This selects the package/archive format; it does not yet require nuget.org or a complete public NuGet V3 feed implementation.
- The package layout, Runtime entry point, dependency declaration, and compatibility contract remain to be designed.

### 1.2 Internal repository and offline operation

- BitWrite Control Plane owns and exposes the product's internal Plugin Repository / package-import capability. Customers must not be required to operate an external NuGet server.
- Administrators can import a local `.nupkg` through the Control Plane UI and API. The Control Plane validates and records the package before making it available to Gateway Nodes.
- The internal repository stores immutable package versions and serves exact package content to Gateway Nodes through an authenticated internal distribution interface.
- Package metadata belongs in the Control Plane's persistent data store; package bytes belong in internal object storage, with local filesystem storage permitted for simpler deployments. The concrete storage implementation remains open.
- Gateway Nodes in production must be able to obtain all required packages without Internet access. Importing packages into the Control Plane is the supported offline ingress path.
- External NuGet feeds may be added later as import sources. External packages must be imported into the internal repository before they become available to offline Gateway Nodes; direct runtime dependence on public feeds is not part of this decision.
- Repository protocol compatibility (including whether to expose NuGet V3 endpoints) remains an implementation/design question, not an implied requirement.

### 1.3 Publisher trust and package verification

- Every executable Plugin package must have a valid NuGet author signature from a publisher trusted by the Control Plane. Unsigned packages and packages signed by unknown/untrusted publishers are rejected for executable use.
- BitWrite Official Publisher is pre-trusted as part of the product's trust configuration. Customers must not have to manually onboard or approve the official publisher.
- The product vendor controls the Official Publisher signing identity and protects its private signing key outside the product runtime and source repository. Only public certificate/trust material is distributed to customer installations.
- Third-party publishers are not trusted by default. A customer administrator may explicitly onboard one by importing its public code-signing certificate, reviewing its identity and SHA-256 certificate fingerprint, verifying that fingerprint through an independent publisher-controlled channel, and explicitly approving it. The approval and subsequent trust changes must be audited.
- Importing a certificate is not itself approval. Private keys must never be uploaded to or stored by the Control Plane.
- Trust material must support certificate rotation and revocation/withdrawal. The exact policy for certificate chains, timestamp validation, revocation checking in offline environments, and trust-bundle updates remains open.
- Package digest verification and publisher-signature verification are separate mandatory checks: the digest binds the package bytes to the exact Plugin Lock entry; the author signature establishes that a trusted publisher signed those bytes. Neither check replaces the other.
- Control Plane import validation is not a substitute for Gateway-side verification. A Gateway must verify the exact package bytes and publisher trust before loading executable code.

### 1.4 Activation and process restart

- The preferred behavior is in-process package activation/replacement without restarting the Gateway process.
- Restart must not be the default installation or update mechanism. The detailed design must first investigate a safe staged-load and atomic-switch approach integrated with the existing PE-05.05 Request Gate and Release activation path.
- No unconditional hot-unload guarantee is approved. If a concrete Runtime, native dependency, or lifecycle limitation makes in-process replacement unsafe or impossible, the design must identify that limitation and its scope explicitly.
- Any exceptional restart requirement must be detectable and communicated before activation; it must not trigger an unexpected Gateway restart. Failed preparation/activation must preserve the Last Known-Good active Release.
- Startup recovery remains supported and must use the same activation/reconciliation path; this does not imply restarting a running Gateway for ordinary Plugin updates.

## 2. Purpose

The approved architecture requires independently installable Plugin packages. Installing or updating one must not require rebuilding/re-releasing the Gateway Host. At startup or Snapshot application, the Gateway must retrieve the exact packages required by the selected Release, verify them, load compatible implementations, register their services, and compose their Runtime contributions.

The current Runtime catalog is based on explicit compile-time `IRuntimePlugin` registrations. `AddBitWritePlugin<TPlugin>()` is useful for the existing Runtime foundation and tests, but it does not satisfy independent package installation. The Consumers PR must therefore not wire its implementation into Gateway Node startup.

## 3. Architectural constraints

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

## 4. Current implementation baseline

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

## 5. Target responsibility flow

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

## 6. Remaining Version 1 implementation choices

The product owner explicitly prioritizes a working, simple Version 1 and rejects unnecessary abstractions or speculative extensibility. Resolve the following with the smallest implementation that satisfies the approved contract.

### 6.1 Internal repository

- Implement the repository as a Control Plane feature, not a separately required service.
- Store package metadata in the existing database and package bytes in the selected internal storage. Prefer the simplest storage already supported by the deployment; do not introduce a new infrastructure dependency solely for Plugin packages.
- Provide only the required authenticated operations: import package, inspect/list package versions, retrieve exact package bytes, and prevent deletion while referenced by retained Snapshots/Publications.
- Do not implement a public NuGet V3 feed unless a concrete consumer requires it. A small BitWrite API is sufficient for Version 1.
- Do not add external feed synchronization in Version 1. Offline file import is the supported path.

### 6.2 Trust and integrity

- Pre-trust the BitWrite Official Publisher through public trust material shipped with the product.
- Keep the private signing key outside the product runtime and source repository.
- Require a valid NuGet author signature and trusted publisher for every executable package.
- Support explicit third-party certificate import and approval, but implement only the minimal review, fingerprint confirmation, approval, and audit flow needed for Version 1.
- Verify the package SHA-256 against the immutable repository record and Snapshot Plugin Lock. Gateway verification remains mandatory.
- Do not build an elaborate certificate-management subsystem. Define a safe operational process for certificate rotation and trust updates; expand only when required by deployment needs.

### 6.3 Runtime loading

- Reuse the existing `IRuntimePlugin`, lifecycle, and extension-registration contracts.
- Use one collectible `AssemblyLoadContext` per Plugin package and `AssemblyDependencyResolver` for its private managed dependencies.
- Share the Host's BitWrite contract and framework/Ocelot assemblies from the Host load context. Keep the shared-assembly allow-list small and explicit.
- Load only the declared entry assembly and entry type. No directory scanning, arbitrary DLL loading, or Plugin-specific Host references.
- Do not introduce a Plugin Factory, dependency graph engine, custom package resolver framework, or sandbox abstraction.
- Plugin-to-Plugin execution order remains the published Execution Plan. Version 1 does not support private assembly sharing between Plugins or native dependencies.

### 6.4 Snapshot activation and lifecycle

- Resolve only packages present in the selected Snapshot Plugin Lock. Installed but inactive packages remain unloaded.
- Reuse the existing Request Gate and Release activation path. Prepare and verify required packages before switching the active Runtime plan wherever practical.
- Keep the Last Known-Good active plan if package retrieval, verification, loading, or initialization fails.
- Startup recovery and Snapshot application use the same activation path.
- Avoid restarting the Gateway for ordinary activation. Implement the simplest safe in-process activation supported by the current lifecycle. Do not promise hot-unload if references or lifecycle state prevent it; identify any exceptional restart requirement before activation rather than restarting unexpectedly.
- Preserve exact package bytes for retained Snapshots and Rollback Publications.

### 6.5 Minimum acceptance

- Import one signed Official Plugin package through Control Plane.
- Activate it through a Snapshot/Publication without adding a Gateway Host ProjectReference or rebuilding the Host.
- Verify the package signature and exact digest before executing its entry assembly.
- Demonstrate a Gateway can load and execute the Plugin using the existing Runtime contracts.
- Demonstrate a second Gateway resolves the same exact package bytes.
- Demonstrate a bad signature, changed package bytes, incompatible contract, or missing package fails closed and preserves Last Known Good.
- Demonstrate rollback can retrieve the exact previously published package.

## 7. Proposed delivery sequence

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
9. Negative tests reject modified bytes, invalid signatures, unknown/untrusted publishers, incompatible metadata, and unavailable required packages without partial activation.
10. Rollback retrieves and activates the exact historical package.

The Gateway Host binary hash must remain unchanged before and after the install.

## 8. Prohibited shortcuts

This design does not authorize directory scanning, arbitrary DLL loading, hard-coded per-Plugin Gateway registrations as the long-term installation mechanism, new Gateway Node ProjectReferences to individual Plugins, treating `AddBitWritePlugin<TPlugin>()` as independent installation, loading before verification, claiming `AssemblyLoadContext` is a sandbox, mandatory Agent/Sidecar, hot reload as a prerequisite, or a parallel activation pipeline.

Do not change Plugin scope, Activation hierarchy, Snapshot semantics, Publication identity, or Gateway Node desired-state rules as part of this work.

## 9. Consumers Plugin sample disposition

Consumers remains a source-level Gateway Plugin sample, not an installable/deployable package. Until the package contract and Runtime loading pipeline exist:

- Keep it out of the Gateway Node compile-time dependency graph.
- Do not call `AddBitWritePlugin<ConsumersPlugin>()` from Gateway startup.
- Do not advertise package installation or Snapshot activation as working.
- Retain its identity, Gateway group, configuration behavior, and tests as sample implementation material, subject to later validation against the final SDK/loading contract.

## 10. Required design review outputs

Before implementation, complete only the concrete API/storage details and the Host-shared assembly list required by the approved Version 1 contract. Do not reopen approved package-contract decisions or expand scope without a demonstrated blocker.

Unresolved items remain open. Implementation must not invent a local workaround and present it as an approved architecture decision.

## 11. Source references

- `documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-EN.md` — §§2.1–2.3, 3.1, 6–9, 10, 12–14.
- `documents/plugins/BitWrite-Plugin-Ecosystem-Backlog.md` — invariants; PE-01 public SDK packaging; PE-03.03 compile-time Runtime catalog; PE-05.01 Plugin Lock; PE-05.03 Snapshot composition; PE-05.05 Gateway retrieval/verification/activation; PE-05.06 Reconciliation; PE-05.08 integration matrix.
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/IRuntimePluginCatalog.cs`.
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/RuntimePluginCatalog.cs`.
- `src/BitWrite.OcelotConsole.Gateway.Abstractions/RuntimePluginPackageInfo.cs`.
- `src/BitWrite.OcelotConsole.Gateway.Ocelot/RuntimePluginServiceCollectionExtensions.cs`.
- `src/BitWrite.OcelotConsole.Application/UseCases/Snapshot/SnapshotManifestBuilder.cs`.
- `src/BitWrite.OcelotConsole.Plugin.Abstractions/PluginManifestValidator.cs`.

This document is an investigation and delivery proposal only. It does not amend the approved Architecture or close any open technical design decision.
