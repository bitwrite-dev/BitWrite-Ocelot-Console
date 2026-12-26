# Plugin Package Resolution and Runtime Loading — Design Investigation

**Status:** Investigation with user-approved architectural decisions recorded below. Detailed package layout, APIs, cryptographic implementation, storage technology, and Runtime loading mechanics remain open.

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

## 6. Remaining open design questions — do not silently decide

### 6.1 Package layout and entry point

- File layout for Manifest, schema, runtime assemblies, dependencies, and resources?
- Stable entry-point/factory contract to instantiate a Plugin without a compile-time Host reference?
- How does package identity map to existing Plugin ID/version/digest fields?
- How are malformed packages and mismatched Manifest/package identities rejected?

The public SDK NuGet packages are not automatically the same thing as the executable Runtime Plugin package format.

### 6.1.1 Candidate v1 package contract (proposal; pending product-owner approval)

The following is the recommended concrete contract for the first executable Runtime Plugin package. It is intentionally a proposal, not an approved change to the public SDK or Manifest schema.

#### Package identity

- One `.nupkg` contains exactly one independently managed BitWrite Plugin.
- The NuGet package ID is the package-distribution identity. The existing Manifest `id` remains the stable BitWrite Plugin identity; they are distinct identifiers and must not be conflated.
- For an executable package, Manifest `packageId` is required and must exactly match the NuGet `.nuspec` package ID using NuGet's package-ID comparison rules.
- NuGet package version and Manifest `version` must represent the same normalized Semantic Versioning 2.0.0 version. A mismatch rejects the package.
- Manifest `id` remains the identity used by registration, activation, execution plans, and Plugin Lock.
- The existing Snapshot Plugin Lock remains unchanged: `pluginId`, `packageVersion`, and `contentDigest`. The repository resolves this tuple to the immutable package record and its NuGet package ID. Do not add `packageId` to Snapshot merely to locate the package.
- The package digest is computed over the complete original `.nupkg` bytes using SHA-256. It is repository/lock metadata, not a value embedded in the package's own Manifest; embedding a digest of the complete package inside that same package would be self-referential. The optional Manifest `packageDigest` must not override the computed digest.

#### Proposed package layout

Use standard NuGet package structure for the executable managed assets, plus a small BitWrite-owned metadata directory:

```text
BitWrite.Plugin.Consumers.1.0.0.nupkg
├── BitWrite.Plugin.Consumers.nuspec
├── README.md
├── bitwrite/
│   ├── manifest.json
│   ├── runtime.json
│   └── configuration.schema.json
└── lib/
    └── net10.0/
        ├── BitWrite.OcelotConsole.Plugin.Consumers.dll
        ├── BitWrite.OcelotConsole.Plugin.Consumers.deps.json
        ├── <private managed dependency assemblies>
        └── <other explicitly supported managed runtime assets>
```

- `manifest.json` is the existing public `PluginManifest` document, not a second identity format.
- `runtime.json` is package execution metadata. Keeping the loader-specific entry point outside `PluginManifest` avoids making the general descriptive Manifest carry assembly-loading implementation details.
- `configuration.schema.json` is required when the Plugin declares configuration; otherwise its absence must be explicitly permitted by the package validator.
- The `lib/<TFM>` group identifies the managed runtime asset target. The target must be included in Manifest `compatibility.supportedTargetFrameworks` and supported by the Gateway Host.
- The package is inspected as an archive before any executable assembly is loaded. Reject path traversal, duplicate/conflicting required entries, malformed archives, unsupported layouts, missing required metadata, and inconsistent identity/version data.
- The package layout is versioned independently from the Manifest schema. Unknown future layout versions must be rejected with a structured diagnostic, not guessed.

#### Proposed runtime descriptor

Example `bitwrite/runtime.json`:

```json
{
  "schemaVersion": "1.0",
  "runtimeContractVersion": "1.0",
  "targetFramework": "net10.0",
  "entryAssembly": "lib/net10.0/BitWrite.OcelotConsole.Plugin.Consumers.dll",
  "entryType": "BitWrite.OcelotConsole.Plugin.Consumers.ConsumersPlugin"
}
```

- `entryAssembly` is a normalized package-relative path. It must resolve inside the extracted package root; absolute paths and traversal segments are invalid.
- `entryType` is the fully qualified CLR type name, without requiring an assembly-wide type scan.
- Exactly one declared entry type is permitted for a package. The type must be public, concrete, implement the Host-shared `IRuntimePlugin` contract, and expose a public parameterless constructor for v1.
- The Host loads only the declared assembly and resolves only the declared type. It does not enumerate package DLLs looking for implementations.
- Construction must be deterministic and side-effect-free. Plugin setup and Host contributions happen through the existing `IRuntimePlugin.ConfigureAsync` and optional lifecycle contracts, not constructor-time network or file operations.
- The v1 proposal deliberately avoids adding an `IRuntimePluginFactory` API. A factory can be considered later only if real Plugin requirements demonstrate that the existing lifecycle and controlled registration context are insufficient.
- `runtimeContractVersion` is separate from NuGet package version, Plugin version, Manifest schema version, and BitWrite product version. The Host advertises the supported Runtime contract range and rejects unsupported values before assembly loading.

#### Managed dependency policy proposal

- A Plugin package must be self-contained for its private managed runtime dependencies: package its publish output, including the entry assembly's `.deps.json` and required private managed assemblies.
- Do not require a Gateway Node to contact nuget.org or perform a NuGet restore during activation. Do not resolve transitive dependencies from public feeds at runtime.
- The package must not bundle duplicate copies of Host-shared contract/framework assemblies. The Host supplies the .NET shared framework, ASP.NET Core/Ocelot runtime assemblies, and the approved BitWrite Plugin SDK/Runtime contract assemblies from its default load context.
- Each Plugin package receives an isolated `AssemblyLoadContext` using `AssemblyDependencyResolver` for its private dependencies. A deliberate shared-assembly policy is required to preserve type identity for Host contracts and framework/Ocelot APIs.
- The existing Manifest `dependencies` field means Plugin-to-Plugin dependencies only. It is not a NuGet assembly dependency list and must not be used to construct an assembly load order. Existing Plugin execution ordering remains governed by the published Execution Plan.
- Native dependencies, RID-specific assets, satellite resources, and package-to-package assembly sharing are not part of the v1 proposal unless an official Plugin demonstrates a concrete requirement. Their support must be designed explicitly rather than inferred from arbitrary files in a package.

#### Compatibility and validation

Before executable loading, the Control Plane importer and Gateway verifier must validate, at minimum:

1. NuGet package ID/version against Manifest `packageId`/`version`.
2. Plugin ID and the existing Manifest schema using the current public validator.
3. Runtime descriptor schema and supported Runtime contract version.
4. Target framework and declared BitWrite/Ocelot compatibility against the actual Gateway Host.
5. Entry assembly and entry type presence, package-relative path safety, and required `.deps.json`.
6. Package signature against the trusted publisher policy.
7. SHA-256 of the complete `.nupkg` against the immutable repository record and Snapshot Plugin Lock.
8. Required managed dependency closure within the package, without executing Plugin code.

Manifest `publisher` remains descriptive metadata. Publisher trust is established from the verified NuGet author signature and the configured publisher trust record, not from a self-asserted Manifest string.

#### Remaining decisions for product-owner review

- Approve or change the proposed separate `bitwrite/runtime.json` descriptor and its fields.
- Approve direct `IRuntimePlugin` entry type with a public parameterless constructor for v1, rather than introducing a factory contract now.
- Approve self-contained private managed dependencies in each `.nupkg`, with no runtime NuGet restore or public-feed dependency.
- Confirm whether v1 can explicitly exclude native/RID-specific dependencies and package-to-package shared assemblies.
- Confirm the initial Runtime contract versioning rule and the Host's supported version range.

### 6.2 Repository and distribution implementation

- Immutable publication and retrieval contract.
- Gateway authentication/authorization to package sources.
- Environment/tenant isolation where applicable.
- Retry, timeout, offline behavior, cache location, content addressing, atomic writes, and corruption recovery.
- Retention/deletion constraints from Drafts, Snapshots, and Rollback Publications.
- Direct Repository retrieval versus a separate distribution/cache layer.
- Whether the internal package API should implement NuGet V3 protocol compatibility or a BitWrite-specific authenticated distribution API.

The product-owned internal repository is approved; its protocol, API, and topology are not.

### 6.3 Trust, integrity, and provenance implementation

- Exact package digest algorithm and verification over complete package bytes.
- Publisher identity and trust policy.
- Exact signing identity and certificate-chain policy; certificate rotation and revocation handling.
- Offline timestamp/revocation policy and secure distribution of updated trust material.
- Third-party publisher onboarding, review, approval, suspension, and audit workflow details.
- Binding signature metadata to the exact package digest.
- Whether Control Plane validation is additional to mandatory Gateway-side verification.
- Audit events and secret-free diagnostics for publication, retrieval, verification, and rejection.

A digest and a publisher signature answer different questions; neither should be silently substituted for the other.

### 6.4 Runtime loading and dependencies

- Whether `AssemblyLoadContext` and `AssemblyDependencyResolver` fit the selected package format.
- Which BitWrite contract and framework assemblies are shared with the Host.
- Dependency conflict/isolation or rejection policy.
- Duplicate Plugin identity and incompatible SDK/Host/Ocelot handling.
- Integration with existing Runtime lifecycle and extension registries.
- Feasibility and lifecycle requirements for staged in-process replacement and unloading; do not promise reliable unload/hot reload without evidence.
- Exact conditions, if any, that require a planned Gateway process restart.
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

Before implementation, complete or explicitly defer: Manifest/package layout and entry point; package version/compatibility; internal repository APIs and Gateway authentication; object/local storage and retention; certificate lifecycle and offline trust policy; cache behavior; Runtime loading/dependency conflict strategy; Host-shared assembly policy; safe in-process replacement and exceptional restart criteria; lifecycle failure/recovery; Snapshot Plugin Lock and PE-05.05 integration; and security/compatibility/end-to-end test gates.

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
