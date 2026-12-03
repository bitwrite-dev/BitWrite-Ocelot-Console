# ADR-0002: Ocelot 18.0.0 Gateway Extension Points and Ordering Constraints

| Field | Value |
| --- | --- |
| Status | **Proposed — verified against Ocelot 18.0.0; awaiting review** |
| Date | 2026-12-02 |
| Issue | #769 (PE-00.03), parent Epic #759 |
| Owners | Gateway Integration (`Gateway.Ocelot`), Plugin Platform (`Gateway.Abstractions`) |
| Related | ADR-0001, Blueprint §7.1–§7.5, §8.1–§8.2; PE-00.01 report `documents/plugin-ecosystem-baseline-revalidation.md`; PE-00.04 (#770) |
| Supersedes | None |
| Evidence | Ocelot `18.0.0` NuGet package + source tag `18.0.0` + 7 executable proofs (`/tmp/opencode/ocelot18-spike`) |

## 1. Context

Epic 00 requires the Gateway integration to be built on **Ocelot 18.0.0** and to expose a stable, host-neutral Plugin contract. Before PE-03.02 (#786) creates `BitWrite.OcelotConsole.Gateway.Ocelot`, the team must know exactly which Ocelot 18 extension points are safe, which are unsafe, and what ordering guarantees the integration can rely on.

This ADR is deliberately version-specific. Ocelot's middleware pipeline is an internal implementation with a small documented extension surface; its public API is broader than its supported extension contract. The decisions below are based on:

- The `Ocelot` `18.0.0` NuGet package (`lib/net6.0/Ocelot.dll`, assembly version `18.0.0.0`).
- Ocelot source at tag `18.0.0`.
- Reflection over 96 selected public types.
- A disposable xUnit/TestServer proof project that executes the extension points against Ocelot 18.0.0.

The current gateway nodes already reference Ocelot `18.0.0` (`nodes/ocelot.gateway.node-1/ocelot.gateway.node-1.csproj:28`) and load configuration through a mix of `config.AddOcelot(contentRoot, env)` and `services.AddOcelot(explicitConfig)` (`nodes/ocelot.gateway.node-1/Program.cs:45`, `:66`). Those existing calls are not the integration contract; PE-03.02 will replace/absorb them.

## 2. Decision

Adopt a **version-specific adapter** in `BitWrite.OcelotConsole.Gateway.Ocelot` for Ocelot 18.x. The adapter maps host-neutral capabilities from `Gateway.Abstractions` onto the following Ocelot 18 surface.

### 2.1 Supported extension points

| Extension point | Ocelot 18 API | Use in the adapter | Proof |
| --- | --- | --- | --- |
| Pre-error-responder hook | `OcelotPipelineConfiguration.PreErrorResponderMiddleware` | Global request logic before Ocelot route resolution. Can short-circuit safely because it runs before the responder. | `MiddlewareHooks_RunInDocumentedOrder` |
| Pre-authentication hook | `OcelotPipelineConfiguration.PreAuthenticationMiddleware` | Additive logic after route resolution and before authentication. Has `DownstreamRoute`; no authenticated user yet. | `MiddlewareHooks_RunInDocumentedOrder` |
| Pre-authorization hook | `OcelotPipelineConfiguration.PreAuthorizationMiddleware` | Additive logic after authentication/claims-to-claims and before authorization. `HttpContext.User` is populated for authenticated routes. | `MiddlewareHooks_RunInDocumentedOrder` |
| Pre-query-string hook | `OcelotPipelineConfiguration.PreQueryStringBuilderMiddleware` | Additive request manipulation after claims-to-headers and before claims-to-query-string/downstream path. `HttpContext.User` is populated for authenticated routes. | `MiddlewareHooks_RunInDocumentedOrder` |
| Global delegating handler | `IOcelotBuilder.AddDelegatingHandler<T>(global: true)` | Downstream HTTP pipeline behavior applied to all routes, unless moved into a route's ordered list. | `DelegatingHandlers_GlobalOnly_UseRegistrationOrder` |
| Route delegating handler | `IOcelotBuilder.AddDelegatingHandler<T>(global: false)` | Downstream HTTP pipeline behavior selected by a route's `DelegatingHandlers` list. | `DelegatingHandlers_AreSelectedAndOrdered` |
| Authentication scheme registration | ASP.NET Core `AddAuthentication().AddScheme<T>()` | Register schemes before Ocelot startup; Ocelot validates route provider keys at startup. | `AuthenticationOverride_SkipsBuiltInAuthentication` (scheme registration + override proof) |
| Explicit Ocelot configuration | `services.AddOcelot(IConfiguration)` | Load an explicit snapshot; no file writes, no CWD dependency. | All pipeline proofs |
| Ocelot pipeline construction | `app.UseOcelot(OcelotPipelineConfiguration)` | Build the pipeline with the adapter's configuration. | All pipeline proofs |

### 2.2 Conditional / advanced extension points

These are available in Ocelot 18.0.0 but must **not** be exposed as ordinary Plugin capabilities.

| Extension point | Condition | Reason |
| --- | --- | --- |
| `AuthenticationMiddleware` override | Only for a capability that explicitly declares "replace Ocelot authentication"; off by default; requires startup warning and conflict detection. | It is a full replacement, not additive; it can silently disable built-in authentication. Proof: `AuthenticationOverride_SkipsBuiltInAuthentication`. |
| `AuthorizationMiddleware` override | Same condition as authentication override. | Full replacement of built-in authorization. Proof: `AuthorizationOverride_SkipsBuiltInAuthorization`. |
| `MapWhenOcelotPipeline` | Only for an explicit alternative pipeline; predicates must be deterministic; use an ordered list, never rely on dictionary enumeration order. | It is a branch, not an insertion point. Once the predicate matches, the rest of the Ocelot pipeline is not executed. Dictionary order is not a contract. |
| `UseOcelot(Action<IApplicationBuilder, OcelotPipelineConfiguration>)` | Do not use in the adapter. If ever needed, the caller must invoke `BuildOcelotPipeline` explicitly. | The overload does not build the Ocelot pipeline; it only creates configuration and invokes the builder action (`OcelotMiddlewareExtensions.cs:47–57`). |
| Middleware added after `UseOcelot()` | Do not use as a supported extension mechanism. | Ocelot 18.0.0 source calls `_next` from `HttpRequesterMiddleware` (`HttpRequesterMiddleware.cs:46`), contradicting the 18.x docs that say it does not call next. The behavior is an unstable implementation detail. Proof: `PostUseOcelotMiddleware_IsInvokedInOcelot18`. |

### 2.3 Forbidden extension points

1. **Arbitrary insertion into Ocelot's private middleware sequence.** Ocelot exposes fixed pre-hooks and full overrides, not a general insertion API.
2. **Default use of `AuthenticationMiddleware`/`AuthorizationMiddleware` overrides.** They replace built-in behavior and are unsafe as a general plugin mechanism.
3. **Relying on `MapWhenOcelotPipeline` dictionary enumeration order.** `Dictionary<Func<HttpContext,bool>, Action<IApplicationBuilder>>` does not guarantee order (`OcelotPipelineConfiguration.cs:74`; `OcelotPipelineExtensions.cs:67–73`).
4. **Relying on DI registration order for security-sensitive global delegating handlers.** Global handlers not named in a route run in DI registration order (`DelegatingHandlerHandlerFactory.cs:32–54`).
5. **Type-name-only delegating-handler selection without uniqueness validation.** Ocelot matches by `GetType().Name` (`DelegatingHandlerHandlerFactory.cs:89–104`); duplicate class names in different namespaces are ambiguous, and unknown names are silently ignored.
6. **`config.AddOcelot(folder, env)` in the integration package.** It excludes the current environment file, skips `ocelot.json` when multiple files exist, and writes a merged `ocelot.json` to the **current working directory** (`ConfigurationBuilderExtensions.cs:37–82`). This caused empty routes/404 in the spike. Use an explicit `IConfiguration` and `services.AddOcelot(config)`.
7. **Short-circuiting after the responder without a `DownstreamResponse` or an Ocelot error.** `ResponderMiddleware` calls `_next`, then reads `DownstreamResponse()` when there are no errors (`ResponderMiddleware.cs:36–52`); a short-circuit that writes directly or returns without a downstream response can produce a 500. Observed in the spike.
8. **Exposing Ocelot types in `Gateway.Abstractions`.** ADR-0001 already forbids Ocelot/ASP.NET Core types in authoring packages. This ADR confirms it for the runtime contract.

### 2.4 Adapter rules

`BitWrite.OcelotConsole.Gateway.Ocelot` must:

1. Be the **only** package that references Ocelot `18.0.0`.
2. Map `Gateway.Abstractions` capabilities onto the supported surface in §2.1.
3. Build a deterministic activation plan before touching Ocelot:
   - capability order from PE-04.01 (#792);
   - stable order within a slot;
   - explicit conflict detection for duplicate hooks, duplicate handler names, duplicate global handlers, and incompatible overrides;
   - fail startup with structured diagnostics instead of silently ignoring conflicts.
4. Validate at startup:
   - every configured route handler name is registered and unambiguous;
   - every authentication provider key used by a route has a registered scheme;
   - no plugin registers a global handler without an explicit ordering/selection policy;
   - no two capabilities claim the same exclusive override.
5. Use `IHostEnvironment.ContentRootPath` (or an explicit path), never `Directory.GetCurrentDirectory()`, when resolving configuration files.
6. Never write or rewrite Ocelot configuration files.
7. Clone/validate `OcelotPipelineConfiguration`; never expose the mutable Ocelot type to plugins.
8. Treat `Gateway.Ocelot` `1.x` as the Ocelot `18.x` adapter. Ocelot `19.x` requires a new major version and a new ADR.

## 3. Verified pipeline order

Ocelot 18.0.0 builds this order (`OcelotPipelineExtensions.cs:29–148`):

| # | Middleware / hook | Route context | Authenticated user | Notes |
| --- | --- | --- | --- | --- |
| 1 | Downstream context | No | No | Loads configuration. |
| 2 | Exception handler | No | No | Global exception handling. |
| 3 | WebSocket branch | No | No | `MapWhen` on `WebSockets.IsWebSocketRequest`; separate pipeline. |
| 4 | **PreErrorResponder** hook | **No** | No | Before responder and route finder; safe to short-circuit directly. |
| 5 | Responder | No | No | Calls `_next`, then writes downstream response or error. |
| 6 | Downstream route finder | Yes (after) | No | Populates `DownstreamRoute`. |
| 7 | Multiplexing | Yes | No | |
| 8 | Security | Yes | No | IP whitelist/blacklist. |
| 9 | **MapWhenOcelotPipeline** branches | Yes | No | Branch terminates; does not rejoin the main pipeline. |
| 10 | HTTP headers transformation | Yes | No | |
| 11 | Downstream request initialiser | Yes | No | |
| 12 | Rate limiting | Yes | No | |
| 13 | Request ID | Yes | No | |
| 14 | **PreAuthentication** hook | Yes | **No** | Additive; before built-in/override authentication. |
| 15 | Authentication (built-in or override) | Yes | **Yes (after)** | Built-in uses `AuthenticateAsync(providerKey)`; override replaces it. |
| 16 | Claims-to-claims | Yes | Yes | |
| 17 | **PreAuthorization** hook | Yes | For authenticated routes | Additive; before built-in/override authorization. |
| 18 | Authorization (built-in or override) | Yes | Yes | Built-in checks scopes and route claims; override replaces it. |
| 19 | Claims-to-headers | Yes | Yes | |
| 20 | **PreQueryStringBuilder** hook | Yes | For authenticated routes | Additive; before query-string/path transformation. |
| 21 | Claims-to-query-string | Yes | Yes | |
| 22 | Claims-to-downstream-path | Yes | Yes | |
| 23 | Load balancing | Yes | Yes | |
| 24 | Downstream URL creator | Yes | Yes | |
| 25 | Output cache | Yes | Yes | |
| 26 | HTTP requester | Yes | Yes | Terminal Ocelot middleware; calls `_next` after setting the downstream response (`HttpRequesterMiddleware.cs:30–46`). |

### 3.1 Short-circuit safety

- **PreErrorResponder**: safe to write a response and not call `next`; the responder is downstream and will not run.
- **PreAuthentication / PreAuthorization / PreQueryStringBuilder**: they run inside the responder's `_next`. If they short-circuit:
  - set an Ocelot error via `httpContext.Items.SetError(...)` and return; the responder will map it; or
  - set `httpContext.Items.UpsertDownstreamResponse(new DownstreamResponse(...))` and return; the responder will write it.
  - Do **not** write the response directly and return; the responder will still run and may fail with a 500 because no downstream response exists. This was observed in the spike.
- **Authentication/Authorization overrides**: prefer setting Ocelot errors. The built-in middleware sets errors and returns without calling next (`AuthenticationMiddleware.cs:46`, `AuthorizationMiddleware.cs:54/82`); the responder then writes the error response. A custom override that writes directly must also satisfy the responder contract.
- **Post-`UseOcelot` middleware**: do not rely on it. In 18.0.0 it is invoked because `HttpRequesterMiddleware` calls `_next`, but this contradicts the documentation and is not a stable contract.

## 4. Delegating handler selection and ordering

`AddDelegatingHandler<T>(global: bool)` (`OcelotBuilder.cs:222–262`):

- `global: false` registers `T` as `DelegatingHandler`.
- `global: true` registers `T` and a `GlobalDelegatingHandler` wrapper.

`DelegatingHandlerHandlerFactory.Get` (`DelegatingHandlerHandlerFactory.cs:32–85`) resolves:

1. All `GlobalDelegatingHandler` registrations.
2. All `DelegatingHandler` registrations.
3. For each global handler:
   - if its type name is in `DownstreamRoute.DelegatingHandlers`, add it to the route-specific list;
   - otherwise add it to the ordered result immediately (DI registration order).
4. If the route has any `DelegatingHandlers`, sort the route-specific list by `DownstreamRoute.DelegatingHandlers.IndexOf(type.Name)` (`:89–100`).
5. Append tracing (if enabled), then QoS (if enabled), then the HTTP client.

Consequences:

- Effective order: **global handlers not in route config (DI order) → route-specific + globals in config order → tracing → QoS → HTTP client**.
- Selection is by **type name only**; names must be unique across the loaded assemblies.
- Unknown names in a route's `DelegatingHandlers` are silently ignored.
- A global handler whose type name appears in a route's list moves from the global prefix into the route-ordered list.
- There is no built-in conflict detection, duplicate detection, or stable capability ordering.

Adapter requirements:

1. Maintain a registry keyed by a **stable handler ID** (not raw type name), with the CLR type name as metadata.
2. Validate uniqueness of type names and IDs at startup; fail on collision.
3. Validate that every configured route handler name exists; fail on unknown names.
4. Define explicit order metadata for global and route handlers; do not rely on DI registration order for security-sensitive behavior.
5. Reject global handlers from plugins unless the capability explicitly opts in and declares ordering/selection.
6. Keep tracing/QoS ordering in mind: plugin handlers run before tracing/QoS, which is usually correct for auth/signing but must be documented per capability.

## 5. Authentication and authorization findings

- Ocelot determines "authenticated route" from a non-empty `AuthenticationOptions.AuthenticationProviderKey` (`RouteOptionsCreator.cs:32–35`) and "authorized route" from a non-empty `RouteClaimsRequirement` (`:37–40`).
- `AuthenticationMiddleware` calls `httpContext.AuthenticateAsync(providerKey)` (`AuthenticationMiddleware.cs:30`). The key must resolve to a registered ASP.NET Core authentication scheme.
- Ocelot validates provider keys at startup through `RouteFluentValidator` (`RouteFluentValidator.cs:71–73`); an unsupported key stops startup with `"unsupported authentication provider"`. The spike reproduced this.
- `AuthorizationMiddleware` uses `IScopesAuthorizer` for `AllowedScopes` and `IClaimsAuthorizer` for `RouteClaimsRequirement` (`AuthorizationMiddleware.cs:32–88`).
- The pre-hooks are additive; the overrides are full replacements. The adapter must default to additive hooks and require an explicit advanced capability for overrides.

Adapter requirements:

1. Plugins register authentication schemes via standard ASP.NET Core DI, before Ocelot startup validation.
2. The adapter validates that every route provider key used by the published configuration has a registered scheme; fail startup with the route and key in the diagnostic.
3. The adapter does not override authentication/authorization by default.
4. If an override capability is enabled, the adapter:
   - marks it exclusive;
   - rejects more than one override for the same slot;
   - emits a startup warning;
   - documents that built-in authentication/authorization is skipped.

## 6. Configuration loading findings

`ConfigurationBuilderExtensions.AddOcelot(folder, env)` (`ConfigurationBuilderExtensions.cs:37–82`):

1. Enumerates `ocelot.*.json` in `folder`.
2. Excludes `ocelot.{EnvironmentName}.json`.
3. When more than one matching file exists, skips `ocelot.json` and merges the remaining files.
4. Writes the merged `FileConfiguration` to `ocelot.json` in the **current working directory**.
5. Adds that `ocelot.json` to the configuration builder.

Risks observed in the spike:

- The spike observed empty routes/404s after using this loader. The source shows why this is possible: the environment file is excluded, and `ocelot.json` is skipped when multiple files exist, so the merged result can be empty.
- The write is a CWD side effect; it can overwrite a file the host did not intend to modify.
- The merged file is a separate source from the file the host may pass to `services.AddOcelot(config)`.

Decision:

- `Gateway.Ocelot` must not call `config.AddOcelot(folder, env)`.
- The host must supply an explicit `IConfiguration` to `services.AddOcelot(config)`.
- File resolution uses `IHostEnvironment.ContentRootPath` or an explicit path, never `Directory.GetCurrentDirectory()`.
- The integration package never writes configuration files.
- Existing node calls (`nodes/ocelot.gateway.node-1/Program.cs:45`, `:66`) are migration targets for PE-03.02; they must not be copied into the package.

## 7. Executable proofs

Project: `/tmp/opencode/ocelot18-spike` (xUnit, `Ocelot` `18.0.0`, `Microsoft.AspNetCore.TestHost` `10.0.0`).

Command:

```bash
dotnet test /tmp/opencode/ocelot18-spike/Ocelot18Spike.csproj
```

Result (2026-12-02):

```text
Passed! - Failed: 0, Passed: 7, Skipped: 0, Total: 7, Duration: 1 s - Ocelot18Spike.dll (net10.0)
```

Tests:

| Test | What it proves |
| --- | --- |
| `Ocelot18_ApiShape_IsVerified` | Assembly `18.0.0.0`; hooks; `MapWhenOcelotPipeline` dictionary; `UseOcelot` overloads; `AddDelegatingHandler<T>(bool)`. |
| `MiddlewareHooks_RunInDocumentedOrder` | Hook order: `PreErrorResponder` → `PreAuthentication` → `PreAuthorization` → `PreQueryStringBuilder`. |
| `AuthenticationOverride_SkipsBuiltInAuthentication` | The authentication override replaces built-in authentication; a route with an unauthenticated request reaches the override. |
| `AuthorizationOverride_SkipsBuiltInAuthorization` | The authorization override replaces built-in authorization. |
| `DelegatingHandlers_AreSelectedAndOrdered` | Global handler not in route config runs first; route-specific + global-in-config run in config order: `GlobalB, RouteB, GlobalA, RouteA`. |
| `DelegatingHandlers_GlobalOnly_UseRegistrationOrder` | Global-only handlers run in DI registration order: `GlobalA, GlobalB`. |
| `PostUseOcelotMiddleware_IsInvokedInOcelot18` | Middleware added after `UseOcelot` is invoked in 18.0.0, contradicting the 18.x docs; therefore it is not a stable extension contract. |

Key proof excerpt (post-`UseOcelot` behavior):

```csharp
app.UseRouting();
var pipeline = new OcelotPipelineConfiguration
{
    PreQueryStringBuilderMiddleware = async (ctx, next) =>
    {
        order.Add("PreQueryStringBuilder");
        await next();
    }
};
app.UseOcelot(pipeline).GetAwaiter().GetResult();
app.Use(async (ctx, next) =>
{
    order.Add("AfterOcelot");
    await next();
});
```

With a successful fake `IHttpRequester`, the response is `200` and `order` is `["PreQueryStringBuilder", "AfterOcelot"]`. The docs claim post-`UseOcelot` middleware is not called; the source calls `_next` from `HttpRequesterMiddleware`. This is recorded as an unstable implementation detail, not a supported hook.

The proof project is intentionally outside the repository: PE-00.03 is a spike, and permanent integration tests belong to PE-03.02 (#786). The key excerpt is included above; the full test source is in the spike project.

## 8. Consequences

### 8.1 Positive

- `Gateway.Ocelot` can be built on a small, verified surface instead of private middleware.
- The adapter can provide deterministic capability ordering and fail-fast validation, which Ocelot does not provide.
- The host-neutral `Gateway.Abstractions` contract remains independent of Ocelot types.
- The known traps (empty routes, CWD writes, responder 500s, handler name collisions, auth scheme validation) are documented before implementation.

### 8.2 Negative / constraints

- The adapter cannot insert arbitrary middleware between Ocelot's private steps; capability authors must use the four pre-hooks or delegating handlers.
- Full authentication/authorization replacement is an advanced, exclusive capability, not a normal plugin feature.
- `MapWhenOcelotPipeline` cannot be used as an ordered "add a step" mechanism; it is an alternative pipeline.
- The adapter must own validation and conflict detection that Ocelot lacks.
- Ocelot 18.0.0 targets `net6.0`; the product targets `net10.0`. This is compatible at runtime (the spike passes), but the adapter must pin `18.0.0` and re-verify on every Ocelot upgrade.

### 8.3 Follow-ups

| Task | Issue | What it must use from this ADR |
| --- | --- | --- |
| Lifecycle/compatibility ADR | PE-00.04 (#770) | Version-specific adapter rule; Ocelot 18.x vs 19.x major versioning; startup validation. |
| `Gateway.Abstractions` | PE-03.01 (#785) | Host-neutral capability slots; no Ocelot/ASP.NET Core types; ordering metadata. |
| `Gateway.Ocelot` | PE-03.02 (#786) | Supported surface §2.1; adapter rules §2.4; configuration rules §6. |
| Compile-time registration | PE-03.03 (#787) | Handler registry keyed by stable ID; uniqueness validation. |
| Extension context/lifecycle | PE-03.04 (#788) | Hook context availability per §3. |
| Middleware pipeline composition | PE-03.05 (#789) | Deterministic order; conflict detection; no `MapWhen` dictionary order. |
| Auth/authz/delegating-handler registration | PE-03.06 (#790) | Additive hooks by default; exclusive overrides; scheme validation; handler ordering. |
| Runtime inventory | PE-03.07 (#791) | Report the resolved activation plan and handler order. |
| Capability dependency graph/order | PE-04.01 (#792) | Stable order input for the adapter plan. |
| Compatibility matrix | PE-07.04 (#815) | Ocelot 18.0.0 ↔ `Gateway.Ocelot` 1.x. |

## 9. References

### 9.1 Ocelot 18.0.0 source

Paths are relative to the Ocelot repository at tag `18.0.0`.

- `src/Ocelot/Middleware/OcelotPipelineConfiguration.cs:21,31,39,49,57,65,74` — hooks and `MapWhenOcelotPipeline`.
- `src/Ocelot/Middleware/OcelotPipelineExtensions.cs:29–148` — pipeline order; `:52` PreErrorResponder; `:91` PreAuthentication; `:98` auth; `:109` PreAuthorization; `:117` authz; `:128` PreQueryStringBuilder; `:146` HTTP requester.
- `src/Ocelot/Middleware/OcelotMiddlewareExtensions.cs:22–58` — `UseOcelot` overloads; `:47–57` builder-action overload does not build the pipeline; `:60–62` `CreateOcelotPipeline`.
- `src/Ocelot/DependencyInjection/OcelotBuilder.cs:222–262` — `AddDelegatingHandler` global/route registration.
- `src/Ocelot/Requester/DelegatingHandlerHandlerFactory.cs:32–104` — selection and ordering.
- `src/Ocelot/Requester/GlobalDelegatingHandler.cs` — global wrapper.
- `src/Ocelot/Requester/Middleware/HttpRequesterMiddleware.cs:30–46` — sets downstream response and calls `_next`.
- `src/Ocelot/Responder/Middleware/ResponderMiddleware.cs:36–52` — calls `_next`, then reads `DownstreamResponse()`.
- `src/Ocelot/Authentication/Middleware/AuthenticationMiddleware.cs:26–53` — `AuthenticateAsync(providerKey)`, error on unauthenticated.
- `src/Ocelot/Authorization/Middleware/AuthorizationMiddleware.cs:32–88` — scopes and claims authorization.
- `src/Ocelot/Configuration/Creator/RouteOptionsCreator.cs:32–40` — authenticated/authorized route derivation.
- `src/Ocelot/Configuration/Validator/RouteFluentValidator.cs:71–73` — unsupported authentication provider validation.
- `src/Ocelot/DependencyInjection/ConfigurationBuilderExtensions.cs:37–82` — `AddOcelot(folder, env)` merge/write behavior.
- `docs/features/middlewareinjection.rst` — documented hooks and the (inaccurate for 18.0.0) claim that post-`UseOcelot` middleware is not called.
- `docs/features/delegatinghandlers.rst` — documented delegating-handler behavior.

### 9.2 Repository documents

- `documents/adr/0001-plugin-sdk-package-boundaries.md` — package boundaries and the ban on Ocelot types in authoring packages.
- `documents/plugin-ecosystem-baseline-revalidation.md` — PE-00.01 baseline, Ocelot version, gateway node state.
- `documents/BitWrite-Plugin-Ecosystem-Architecture-and-Implementation-Blueprint.md` §7.1–§7.5, §8.1–§8.2 — Ocelot integration and versioning.
- `documents/BitWrite-Plugin-Ecosystem-GitHub-Issue-Backlog.md` — Epic 00/03 task definitions.

### 9.3 Spike artifacts

- `/tmp/opencode/ocelot18-spike/Ocelot18ProofTests.cs` — 7 proofs.
- `/tmp/opencode/ocelot18-spike/ocelot.json` — routes `/plain`, `/auth` (`TestScheme`), `/authz` (`role: admin`).
- `/tmp/opencode/ocelot18-spike-test.log` — final test log.
- `/tmp/opencode/ocelot-src` — Ocelot source clone at tag `18.0.0`.
- `/tmp/opencode/ocelot-api.txt` — reflection inventory (534 lines, 96 selected public types).

## 10. Acceptance mapping

| PE-00.03 acceptance criterion | Evidence |
| --- | --- |
| Identify supported Ocelot 18 extension points. | §2.1; §3; §4; §5; §6. |
| Identify unsafe/unsupported extension points. | §2.2; §2.3. |
| Verify ordering constraints. | §3 (pipeline order), §4 (handler order), §3.1 (short-circuit safety). |
| Provide a small executable proof for each supported extension point. | §7: 7 passing tests; each supported point is covered by at least one test. |
| Produce a version-specific technical decision record. | This ADR, pinned to Ocelot `18.0.0`, with source references and follow-ups. |

## 11. Approval

This ADR is proposed for PE-00.03. Technical verification is complete against the Ocelot 18.0.0 source and the 7 executable proofs above. Approval is requested before PE-03.02 implementation. Any change to the supported surface, ordering rules, or adapter rules requires a new ADR and re-running the proof suite against the exact Ocelot version in use.
