# PE-00.01 — Plugin Ecosystem Baseline Revalidation

- **Issue:** #767
- **Parent Epic:** #759 (PE-EPIC-00)
- **Branch:** `feature/pe-00-01-baseline-revalidation`
- **Baseline commit:** `c936c4334aa8b9277620374d5b34f0ac4ecca542`
- **Date:** 2026-12-02
- **Environment:** .NET SDK `10.0.402` (also installed: `8.0.404`), Linux
- **Task type:** Architecture / Testing (P0)
- **Implementation code changed:** none

## 1. Executive summary

The current `develop` commit is exactly the baseline recorded by the architecture
blueprint (`c936c43`). The source-level findings in blueprint §3.1–§3.10 are
therefore expected to be present, and each was re-verified against the source.
**No source finding is marked `already fixed` or `not reproducible`.** The only
`changed` finding is §3.11: the inspection environment now has the .NET 10 SDK,
so the build and test limitation is removed and actual results are recorded
below.

The current implementation is a **Control Plane, configuration-contributing
Plugin path only**:

- one narrow `IOcelotPlugin.ConfigureRoute` contract in the product Domain;
- directory-based assembly discovery with a collectible load context;
- Redis-backed install/enable/disable/uninstall/upgrade records;
- one contribution slot (`RateLimitOptions`);
- one sample plugin (`plugin-rate-limiting`) that references Domain directly;
- no public Plugin SDK, no Gateway Runtime Plugin host, no capability
  dependency graph, no plugin-aware Snapshot artifact, and no Gateway Plugin
  inventory.

Revalidation also found several gaps that the blueprint did not call out
explicitly; they are listed in §5 and do not change the approved dependency map.

## 2. Method and evidence

1. Inspected the branch, commit, solution, project files, and all Plugin-related
   source paths.
2. Compared each blueprint §3 finding with the current source and recorded the
   status and evidence.
3. Verified target frameworks and package versions from the `.csproj` files.
4. Ran a full solution build and test on .NET 10.
5. Ran a Plugin-focused test filter to isolate the existing Plugin coverage.
6. Did not edit any implementation code. This report is the only new artifact.

## 3. Current state

### 3.1 Branch, commit, toolchain

| Item | Value |
|---|---|
| Branch | `feature/pe-00-01-baseline-revalidation` |
| Base branch | `develop` |
| Commit | `c936c4334aa8b9277620374d5b34f0ac4ecca542` |
| Commit subject | `feat(plugins): dynamic plugin architecture with rate limiting (#758)` |
| SDK | `10.0.402` |
| Other SDK | `8.0.404` |
| Target framework | `net10.0` in every project |
| Ocelot | `18.0.0` in all three gateway node projects |

The branch was created from `develop`; the working tree already contained an
unrelated modified file (`nodes/ocelot.gateway.node-1/ocelot.Development.json`)
and the two untracked architecture/backlog documents. This task did not modify
them.

### 3.2 Solution and project map

`BitWrite.OcelotConsole.slnx` contains:

- `src/`: Api, Application, Domain, Infrastructure, Migration, Runtime, SDK
- `nodes/`: `ocelot.gateway.node-1` (the repository also contains node-2 and
  node-3 project folders; they are not in the solution)
- `Plugins/`: `BitWrite.OcelotConsole.Plugin.RateLimiting`
- `tests/`: Api, Application, Architecture, Domain, Infrastructure, Integration,
  Gateway, SDK

Target framework and Ocelot facts:

- Every project targets `net10.0`.
- `nodes/ocelot.gateway.node-1`, `node-2`, and `node-3` each reference
  `Ocelot` `18.0.0`.
- `src/BitWrite.OcelotConsole.SDK` is a Management API client package
  (`PackageId` `BitWrite.OcelotConsole.SDK`) and references the product Domain
  project (`src/BitWrite.OcelotConsole.SDK/BitWrite.OcelotConsole.SDK.csproj:4`).
- `src/BitWrite.OcelotConsole.Runtime` contains `RuntimeAdapter` and
  `OcelotConfigApplier`; it is not a Gateway Plugin Runtime host.

### 3.3 Plugin code map

| Area | Path | Key types / behavior |
|---|---|---|
| Contract | `src/BitWrite.OcelotConsole.Domain/Plugins/IOcelotPlugin.cs` | `IOcelotPlugin` with `Manifest` and `ConfigureRoute` (lines 17–28) |
| Manifest | `src/BitWrite.OcelotConsole.Domain/Plugins/PluginManifest.cs` | `PluginManifest` record: Id, Name, Version, Description, Scope, Capabilities, ConfigurationSchemaJson, DefaultConfiguration (lines 28–36) |
| Route context | `src/BitWrite.OcelotConsole.Domain/Plugins/PluginRouteContext.cs` | `PluginRouteContext`; `PluginRouteContributions` with only `RateLimitOptions` (lines 8–51) |
| Registry abstraction | `src/BitWrite.OcelotConsole.Domain/Plugins/IPluginRegistry.cs` | `Manifests` and `Find(string)` (lines 10–18) |
| Scope values | `src/BitWrite.OcelotConsole.Domain/ValueObjects/Status/StatusValueObjects.cs` | `PluginScope` record (line 169) |
| Discovery | `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginAssemblyLoader.cs` | top-level `*.dll` scan; `Activator.CreateInstance`; parameterless constructor required; constructor failures swallowed (lines 17–37, 58–90) |
| Load context | `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginLoadContext.cs` | collectible `AssemblyLoadContext`; shares the host Domain assembly (lines 12–41) |
| Catalog | `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginCatalog.cs` | singleton dictionary keyed by manifest Id; duplicate Ids silently overwrite; `FromDirectory` (lines 15–32, 38–58) |
| Options | `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginsOptions.cs` | `Plugins:Directory`, default `plugins` (lines 6–15) |
| Host registration | `src/BitWrite.OcelotConsole.Api/Program.cs` | catalog + `IPluginRegistry` singletons (lines 81–93); catalog resolved at startup (line 414) |
| Management use cases | `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/` | install, get, list, list-available, enable, disable, uninstall, upgrade, update-configuration handlers |
| Persistence | `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginRepository.cs` | Redis hash per plugin; index `ocelot:index:plugins`; key helper `ocelot:plugin:{id}` (lines 11–13, 126–153, 171–178; `RedisKeyHelper.cs:29`) |
| API | `src/BitWrite.OcelotConsole.Api/Controllers/PluginsController.cs` | `GET /api/v1/plugins`, `GET available`, `POST`, `GET {id}`, `PATCH enable/disable`, `DELETE`, `PUT upgrade`, `PUT configuration` |
| API DTOs | `src/BitWrite.OcelotConsole.Api/DTOs/PluginDtos.cs` | install request still exposes client-supplied name/version/scope/capabilities (lines 5–13) |
| Dashboard | `dashboard/src/features/plugins/plugin-page.tsx` | available plugins from host; install; installed table; raw JSON configuration editor |
| Route wizard | `dashboard/src/features/routes-wizard/create-route-wizard.tsx` | selects installed plugins via `usePlugins` (line 31, 120, 1247, 1435) |
| Configuration generation | `src/BitWrite.OcelotConsole.Domain/Services/ConfigurationBuilder.cs` | resolves bindings, finds enabled installed record and deployed implementation, calls `ConfigureRoute`; only `RateLimitOptions` is consumed (lines 210–258) |
| Sample plugin | `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/RateLimitingPlugin.cs` | declares `PluginScope.Global`; parses `limit`/`period`; schema also advertises `clientIdHeader`/`whitelist` that the parser ignores (lines 21–82) |
| Plugin aggregate | `src/BitWrite.OcelotConsole.Domain/Aggregates/Plugin/Plugin.cs` | install/reconstitute/enable/disable/upgrade/uninstall/update-configuration; no Draft/Captured state (lines 18–31) |
| Route binding | `src/BitWrite.OcelotConsole.Domain/Aggregates/Route/Route.cs` | `PluginBinding(PluginId, Configuration?)` (line 793) |
| Snapshot creation | `src/BitWrite.OcelotConsole.Application/UseCases/Snapshot/CreateSnapshotCommandHandler.cs` | loads plugins, builds Ocelot config, validates, canonicalizes, stores snapshot; Draft guard ignores plugins (lines 75, 82–91, 97–101, 150–155, 233–246) |
| Snapshot reporting | `src/BitWrite.OcelotConsole.Domain/Services/SnapshotComposition.cs` | reads `PluginConfigurations` or `Plugins` from snapshot content; the generated document emits neither (lines 43–76) |
| Capability model | `src/BitWrite.OcelotConsole.Domain/Services/OcelotCapabilityResolver.cs` | knows `plugin-authentication`, `plugin-authorization`, `plugin-rate-limiting`; accepts enabled plugin capabilities (lines 53–72, 99–102, 123–128) |
| Gateway startup | `nodes/ocelot.gateway.node-1/Program.cs` | Ocelot 18; Redis subscriber; file writer/reloader; `GatewayRegistrar`; `app.UseOcelot()`; no Plugin runtime composition (lines 66–70, 141, 159) |
| Gateway registration | `nodes/ocelot.gateway.node-1/Configuration/GatewayRegistrar.cs` | register + status heartbeat only (lines 134–141) |
| Gateway client | `nodes/ocelot.gateway.node-1/Configuration/ControlPlaneClient.cs` | register/find/report-status; no Plugin inventory (lines 15–36) |
| Runtime adapter | `src/BitWrite.OcelotConsole.Runtime/Adapters/RuntimeAdapter.cs` | Control Plane-side adapter; hardcodes Ocelot `20.0.0` and returns an empty feature list (lines 199, 265–280, 345–349) |
| Config applier | `src/BitWrite.OcelotConsole.Runtime/Adapters/OcelotConfigApplier.cs` | simulated apply; no real gateway mutation (lines 15–28) |
| Tests | `tests/BitWrite.OcelotConsole.Domain.Tests/Services/PluginContributionTests.cs`, `tests/BitWrite.OcelotConsole.Infrastructure.Tests/Plugins/PluginAssemblyLoaderTests.cs`, `tests/BitWrite.OcelotConsole.Infrastructure.Tests/Plugins/PluginEndToEndTests.cs`, `tests/BitWrite.OcelotConsole.Application.Tests/UseCases/Plugins/PluginUseCaseTests.cs`, `tests/BitWrite.OcelotConsole.Domain.Tests/Services/SnapshotCompositionTests.cs` | configuration contribution, loading, use cases, snapshot composition reporting |

## 4. Finding-by-finding revalidation

| Blueprint | Finding | Status | Evidence | Notes |
|---|---|---|---|---|
| §3.1 | `net10.0`, Ocelot `18.0.0`, SDK is a Management API client, Runtime is not the Gateway Plugin host, sample plugin path | `confirmed` | All `.csproj` files; `SDK.csproj:4`; `Runtime/Adapters/*`; `Plugins/.../csproj:17` | Package versions are otherwise consistent enough for this baseline; see §5.6 for Redis version drift. |
| §3.2 | Current contract is a narrow Configuration Contribution contract | `confirmed` | `IOcelotPlugin.cs:17–28`; `PluginRouteContext.cs:48–51` | Only `RateLimitOptions`; no request context, Runtime registration, DI, lifecycle, or third-party extension model. |
| §3.3 | Startup directory discovery, collectible ALC, shared Domain assembly, `Activator`, swallowed constructor failures, singleton catalog, duplicate Ids last-wins, no trusted source/signature/provenance | `confirmed` | `PluginAssemblyLoader.cs:17–37,58–90`; `PluginLoadContext.cs:12–41`; `PluginCatalog.cs:15–32`; `PluginsOptions.cs:6–15` | Not a package manager and not a Gateway Runtime host. |
| §3.4 | Install/Upgrade/Uninstall/Enable/Disable describe persisted Control Plane state, not package deployment | `confirmed` | `InstallPluginCommandHandler.cs:35–41,80–87`; `UpgradePluginCommandHandler.cs:24–32`; `UninstallPluginCommandHandler.cs:24–32`; `Enable/Disable` handlers; `PluginRepository.cs:126–153`; `plugin-page.tsx` | Install uses the deployed manifest, not client metadata; upgrade only changes the stored version; uninstall is soft; enable/disable only persist state. |
| §3.5 | Configuration contribution works only for the Rate Limiting sample; missing/disabled/undeployed plugins are silently skipped; sample schema/parser mismatch | `confirmed` | `ConfigurationBuilder.cs:210–258`; `RateLimitingPlugin.cs:31–46,50–64,67–82` | `clientIdHeader` and `whitelist` are advertised in the schema but never parsed; invalid JSON returns no contribution. |
| §3.6 | No complete JSON Schema validation pipeline; Dashboard uses raw JSON; invalid configuration can silently remove behavior | `confirmed` | `PluginsController.cs:229–253`; `Api/DTOs/PluginDtos.cs:15–21`; `plugin-page.tsx:316–369`; no JSON Schema package in any `.csproj` | Schema is returned by `GET available` but not enforced. |
| §3.7 | Plugin state/version/dependencies are not sealed in Snapshot; plugin-only changes can be excluded by the Draft guard; generated config has no plugin section | `confirmed` | `CreateSnapshotCommandHandler.cs:75,82–91,97–101,233–246`; `ConfigurationBuilder.cs:314–318`; `SnapshotComposition.cs:43–76`; `Plugin.cs:18–31` | `OcelotConfiguration` only has `Routes` and `GlobalConfiguration`; `PluginVersions` normally returns empty; no multi-file artifact. |
| §3.8 | Gateway has working delivery/reload/registration but no Runtime Plugin hosting or inventory | `confirmed` | `nodes/.../Program.cs:66–70,141,159`; `GatewayRegistrar.cs:134–141`; `ControlPlaneClient.cs:15–36` | No Plugin package reference, no runtime composition, no capability/inventory fields in registration/heartbeat. |
| §3.9 | SDK and sample plugin depend on product Domain; not an acceptable public boundary | `confirmed` | `SDK.csproj:4`; `Plugins/.../csproj:17` | Third-party authors would reference internal product assemblies. |
| §3.10 | Existing tests cover only the current configuration contribution path; no public SDK/runtime/lifecycle/compatibility/e2e coverage | `confirmed` | Test paths in §3.3; Plugin-focused run: Domain 23, Application 4, Infrastructure 7 | See §7 for counts. |
| §3.11 | Static review only; the inspected environment had no `dotnet` CLI | `changed` | .NET SDK `10.0.402`; build/test results in §7 | The limitation is removed; the solution builds and tests were actually run. |
| §5.5 | `PluginScope` and `CapabilityScope` are conflated | `confirmed` (additional risk) | `StatusValueObjects.cs:169`; `InstallPluginCommandHandler.cs:53–61`; `OcelotCapabilityResolver.cs:123–128` | Installed capabilities are always assigned `CapabilityScope.Route`, while the sample manifest declares `PluginScope.Global`. |

**Status summary:** 11 `confirmed`, 1 `changed`, 0 `already fixed`, 0 `not reproducible`.

## 5. Additional gaps found during revalidation

These are not new architecture decisions; they are source-backed gaps that the
child issues should account for.

### 5.1 Install API exposes fields the handler ignores

`InstallPluginRequest` still accepts `Name`, `Version`, `Scope`, and
`CapabilityKeys` (`Api/DTOs/PluginDtos.cs:5–13`), but
`InstallPluginCommandHandler` takes identity, version, scope, capabilities, and
default configuration from the deployed manifest
(`InstallPluginCommandHandler.cs:35–67`). The API contract and the Dashboard
already use manifest values, so these fields are misleading and should be
removed or made explicit in PE-01.02/PE-06.02.

### 5.2 Plugin scope vs capability scope

`PluginScope` (`Global`/`Route`) and `CapabilityScope`
(`Route`/`Gateway`/`Global`) describe different dimensions
(`StatusValueObjects.cs:169`, `OcelotCapabilityResolver.cs:123–128`). The
install handler maps every manifest capability to `CapabilityScope.Route`
(`InstallPluginCommandHandler.cs:53–61`), even when the plugin declares
`PluginScope.Global`. PE-01.03/PE-00.04 must separate host, configuration scope,
execution scope, and capability type as blueprint §5.5 requires.

### 5.3 Plugin capabilities are modeled but not wired into Snapshot validation or Runtime reporting

`OcelotCapabilityResolver` knows the plugin capability keys and
`ResolveEffectiveCapabilities` accepts enabled plugin capabilities
(`OcelotCapabilityResolver.cs:53–72,99–102`). However:

- `CreateSnapshotCommandHandler` passes only route features to
  `ValidateGlobalConfiguration` (`CreateSnapshotCommandHandler.cs:150–155`);
- `RuntimeAdapter.ResolveCapabilities` passes `Array.Empty<string>()`
  (`RuntimeAdapter.cs:265–280`).

So plugin capability validation and reporting exist as a model but are not part
of the current Snapshot or Runtime path. This belongs to PE-02.06/PE-03.07/PE-05.04.

### 5.4 Duplicate manifest IDs are silently last-wins

`PluginCatalog` builds a dictionary keyed by `Manifest.Id` with no duplicate
check (`PluginCatalog.cs:15–32`). Two deployed assemblies declaring the same Id
produce one winner and no diagnostic. PE-02.02 should make duplicate discovery
an explicit validation failure/report.

### 5.5 Runtime adapter is not the Gateway host and contains placeholders

`RuntimeAdapter` hardcodes `OcelotVersion.Parse("20.0.0")`
(`RuntimeAdapter.cs:199`), `ExtractFeaturesFromSnapshot` returns an empty list
(`RuntimeAdapter.cs:345–349`), and `OcelotConfigApplier.ApplyAsync` only logs a
simulated apply (`OcelotConfigApplier.cs:15–28`). This reinforces §3.8: the
current `Runtime` project is not the in-process Gateway Runtime Plugin host
described by the target architecture. PE-03 and PE-05 must not treat it as one.

### 5.6 Redis package version drift (minor, non-Plugin-specific)

`StackExchange.Redis` is referenced as `2.7.17` in Application, `2.7.33` in
Infrastructure/Runtime/Migration and the gateway nodes, and `2.8.16` in
Infrastructure.Tests. This is not a Plugin contract issue, but it is a
compatibility risk to keep in mind while adding Snapshot/Publication artifacts
(PE-05) and should be aligned when those projects are touched.

### 5.7 Load failures are logged, not structured

`PluginAssemblyLoader` reports load failures through an optional
`Action<string, Exception>` and `PluginCatalog.FromDirectory` logs a warning
(`PluginAssemblyLoader.cs:17–37`; `PluginCatalog.cs:47–55`). There are no stable
error codes or structured diagnostics. PE-07.03 should introduce them.

## 6. Revised implementation dependency map

The revalidation **does not change the backlog's dependency map**. The current
code is the baseline the backlog was written against, so the existing ordering
remains valid.

| Workstream | Depends on | Revalidation note |
|---|---|---|
| PE-EPIC-00 (baseline/design lock) | none | This issue is the first step; PE-00.02 → PE-00.03 → PE-00.04 follow. |
| PE-EPIC-01 (public SDK/contracts) | PE-EPIC-00 | PE-01.01 must use the package boundary agreed in PE-00.02. |
| PE-EPIC-02 (configuration pipeline) | PE-EPIC-01 | Replace the narrow `IOcelotPlugin`/`PluginRouteContributions` path only after public contracts exist. |
| PE-EPIC-03 (in-process Gateway Runtime) | PE-EPIC-00 + PE-EPIC-01 | PE-00.03 (Ocelot 18 extension-point spike) must be complete before Ocelot-specific runtime work. |
| PE-EPIC-04 (hybrid/capability composition) | PE-01.03, PE-01.06, PE-03.01, PE-03.03, PE-03.05 | Current code has no capability dependency graph or shared request context. |
| PE-EPIC-05 (Snapshot/Publication) | PE-01.02, PE-01.03, PE-02.03, PE-02.06, PE-03.07 | Current Snapshot is Ocelot JSON only; plugin lock/artifacts are absent. |
| PE-EPIC-06 (lifecycle/API/Dashboard) | PE-EPIC-01, PE-EPIC-02, PE-EPIC-03 | Current install/upgrade/uninstall semantics are Control Plane registration only. |
| PE-EPIC-07 (security/docs/release) | PE-EPIC-01, PE-EPIC-03, PE-EPIC-04, PE-EPIC-05, PE-EPIC-06 | No trust/signing/provenance, no public docs, no Plugin CI/release workflow yet. |

Within Epic 00 the order is:

1. **PE-00.01** — this revalidation report.
2. **PE-00.02** — package boundaries, dependency graph, ownership/versioning.
3. **PE-00.03** — Ocelot 18.0.0 extension-point spike with executable proofs.
4. **PE-00.04** — lifecycle, compatibility, and migration decisions.

Do not start PE-01.01 before PE-00.02 is approved: the current Domain contract
and sample plugin must be migrated deliberately, not by creating a second
contract in parallel.

## 7. Build and test evidence

### 7.1 Build

Command:

```bash
dotnet build BitWrite.OcelotConsole.slnx --nologo -v minimal
```

Result: **Build succeeded**, `0 Error(s)`, `8 Warning(s)`, `1m 11s`.

Warnings:

- 5 × `CS8907` in `src/BitWrite.OcelotConsole.Domain/Events/DomainEvents.cs`
  (unread `CorrelationId` parameters).
- 1 × `CS8604` and 2 × `CS8600` in `src/BitWrite.OcelotConsole.Api/Program.cs`
  (nullable flow).

These warnings are pre-existing and unrelated to this report.

### 7.2 Full test suite

Command:

```bash
dotnet test BitWrite.OcelotConsole.slnx --no-build --nologo -v minimal
```

Result: **1046 passed, 9 failed, 0 skipped** across 1055 tests.

| Test project | Passed | Failed | Total |
|---|---:|---:|---:|
| ArchitectureTests | 1 | 0 | 1 |
| SDK.Tests | 12 | 0 | 12 |
| Domain.Tests | 454 | 0 | 454 |
| Application.Tests | 224 | 0 | 224 |
| Infrastructure.Tests | 146 | 0 | 146 |
| IntegrationTests | 6 | 0 | 6 |
| Gateway.Tests | 29 | 0 | 29 |
| Api.Tests | 174 | 9 | 183 |

The 9 failures are all `BitWrite.OcelotConsole.Api.Tests.FreshInstallWalkthroughTests`
and fail at `GET /api/v1/settings` with **403**
(`tests/BitWrite.OcelotConsole.Api.Tests/FreshInstallWalkthroughTests.cs:180,333`).
They are the same pre-existing failures recorded before the Plugin work and are
unrelated to the Plugin path:

- `PerformingAnActionLeavesARecordOfIt`
- `AnUnconfiguredInstallCanChooseItsVersionAndThenBuildASnapshot`
- `TheSettingsScreenIsToldWhichVersionsItCanOffer`
- `FiltersTheLogByWhatItIsAskedFor`
- `ARequestThatNamesNoEnvironmentIsRejected`
- `EnvironmentsDoNotSeeEachOthersSnapshots`
- `SetupRecordsWhoChoseTheVersion`
- `SetupRefusesAVersionItDoesNotRecognise`
- `SetupRefusesAVersionTheProductCannotEmit`

### 7.3 Plugin-focused tests

Command:

```bash
dotnet test BitWrite.OcelotConsole.slnx --no-build --nologo \
  --filter "FullyQualifiedName~Plugin" -v minimal
```

Result: **34 passed, 0 failed**.

| Test project | Passed |
|---|---:|
| Domain.Tests | 23 |
| Application.Tests | 4 |
| Infrastructure.Tests | 7 |
| Gateway.Tests | 0 (no Plugin tests) |
| SDK.Tests | 0 (no Plugin tests) |
| ArchitectureTests | 0 (no Plugin tests) |
| Api.Tests | 0 (no Plugin tests) |
| IntegrationTests | 0 (no Plugin tests) |

This confirms the current coverage is limited to the configuration contribution,
loading, use-case, and snapshot-reporting paths; the public SDK, Gateway Runtime,
capability composition, Plugin-aware Snapshot, and third-party e2e paths are not
covered yet.

## 8. Migration and compatibility risks

1. **Contract extraction:** moving `IOcelotPlugin` out of Domain will break the
   sample plugin and the loader's type-identity assumption. A compatibility
   adapter and a migration plan are required (PE-02.01, PE-15.1 in the
   blueprint).
2. **Redis records:** existing installed Plugin records contain manifest-derived
   name/version/scope/capabilities/configuration but no package, lock, or
   deployment state. Migration must preserve readable records (PE-06.07).
3. **API/Dashboard semantics:** install/upgrade/uninstall currently mean
   Control Plane registration; renaming or changing behavior is a breaking
   product change (PE-06.02, PE-06.03).
4. **Snapshot format:** adding plugin locks/artifacts changes Snapshot content,
   hashing, integrity, and rollback. Existing Ocelot-only snapshots must remain
   readable (PE-05.01–PE-05.07).
5. **Gateway registration contract:** adding Plugin inventory/capability fields
   to registration/heartbeat is additive but requires coordinated API/DTO and
   node changes (PE-03.07).
6. **Ocelot 18 extension points:** runtime contracts must be based on verified
   18.0.0 APIs, not newer Ocelot documentation (PE-00.03, PE-03.02).

## 9. Acceptance criteria

- [x] A source-backed current-state report is attached to issue #767.
- [x] Each major architecture finding is marked `confirmed`, `already fixed`,
      `changed`, or `not reproducible`.
- [x] Relevant paths and types are listed.
- [x] No implementation code is changed by this issue.
- [x] A revised implementation dependency map is available.

## 10. Recommended next task

Proceed to **PE-00.02 (#768) — Define Plugin SDK package boundaries and
dependency graph**. It must produce the package responsibility matrix and
dependency direction before **PE-00.03 (#769)** verifies the Ocelot 18 extension
points and before **PE-01.01 (#771)** creates the first public package.

## Appendix A — Files inspected

Core Plugin paths:

- `src/BitWrite.OcelotConsole.Domain/Plugins/IOcelotPlugin.cs`
- `src/BitWrite.OcelotConsole.Domain/Plugins/PluginManifest.cs`
- `src/BitWrite.OcelotConsole.Domain/Plugins/PluginRouteContext.cs`
- `src/BitWrite.OcelotConsole.Domain/Plugins/IPluginRegistry.cs`
- `src/BitWrite.OcelotConsole.Domain/ValueObjects/Status/StatusValueObjects.cs`
- `src/BitWrite.OcelotConsole.Domain/Aggregates/Plugin/Plugin.cs`
- `src/BitWrite.OcelotConsole.Domain/Aggregates/Route/Route.cs`
- `src/BitWrite.OcelotConsole.Domain/Services/ConfigurationBuilder.cs`
- `src/BitWrite.OcelotConsole.Domain/Services/SnapshotComposition.cs`
- `src/BitWrite.OcelotConsole.Domain/Services/OcelotCapabilityResolver.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginAssemblyLoader.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginLoadContext.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginCatalog.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Plugins/PluginsOptions.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginRepository.cs`
- `src/BitWrite.OcelotConsole.Infrastructure/Redis/RedisKeyHelper.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Plugin/*.cs`
- `src/BitWrite.OcelotConsole.Application/UseCases/Snapshot/CreateSnapshotCommandHandler.cs`
- `src/BitWrite.OcelotConsole.Api/Controllers/PluginsController.cs`
- `src/BitWrite.OcelotConsole.Api/DTOs/PluginDtos.cs`
- `src/BitWrite.OcelotConsole.Api/Program.cs`
- `src/BitWrite.OcelotConsole.SDK/BitWrite.OcelotConsole.SDK.csproj`
- `src/BitWrite.OcelotConsole.Runtime/Adapters/RuntimeAdapter.cs`
- `src/BitWrite.OcelotConsole.Runtime/Adapters/OcelotConfigApplier.cs`
- `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/RateLimitingPlugin.cs`
- `Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/BitWrite.OcelotConsole.Plugin.RateLimiting.csproj`
- `nodes/ocelot.gateway.node-1/Program.cs`
- `nodes/ocelot.gateway.node-1/Configuration/GatewayRegistrar.cs`
- `nodes/ocelot.gateway.node-1/Configuration/ControlPlaneClient.cs`
- `nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj`
- `nodes/ocelot.gateway.node-2/ocelot.gateway.node-2.csproj`
- `nodes/ocelot.gateway.node-3/ocelot.gateway.node-3.csproj`
- `dashboard/src/features/plugins/plugin-page.tsx`
- `dashboard/src/features/routes-wizard/create-route-wizard.tsx`

Tests:

- `tests/BitWrite.OcelotConsole.Domain.Tests/Services/PluginContributionTests.cs`
- `tests/BitWrite.OcelotConsole.Domain.Tests/Services/SnapshotCompositionTests.cs`
- `tests/BitWrite.OcelotConsole.Infrastructure.Tests/Plugins/PluginAssemblyLoaderTests.cs`
- `tests/BitWrite.OcelotConsole.Infrastructure.Tests/Plugins/PluginEndToEndTests.cs`
- `tests/BitWrite.OcelotConsole.Application.Tests/UseCases/Plugins/PluginUseCaseTests.cs`

## Appendix B — Test log

The full test log for this run is at `/tmp/opencode/baseline-tests.log`
(environment-local, not committed).
