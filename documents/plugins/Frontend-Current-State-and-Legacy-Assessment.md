# Frontend Current State and Legacy Assessment

**Repository:** `bitwrite-dev/BitWrite-Ocelot-Console`
**Assessed branch:** `develop` at `66cb9fa`
**Scope:** Read-only Dashboard assessment before PE-06.03
**Authoritative references:** Plugin Ecosystem Architecture EN, PE-06.02 implementation plan, current backend controllers and SDK on `develop`

## 1. Executive Summary

The Dashboard is a React 19 / Vite application under `dashboard/`. Its Platform Plugin UI is still built on the retired `/api/v1/plugins` lifecycle surface: plugin-wide install, enable/disable, uninstall and configuration. That model no longer matches the current architecture, where Plugin registration, Environment-wide Gateway settings, Service/Route bindings and per-Gateway observations are distinct resources.

The most important consequence is that retirement of the legacy Plugin controller will break the current Plugins page and the Plugin step of the Route wizard. The Dashboard has no UI yet for the new Plugin catalog, registration, Environment settings, Gateway configuration/order, Service/Route binding, or Plugin observation APIs.

The existing HTTP client, environment selector, authentication injection, UI primitives and Route wizard shell are reusable. The Plugin data model, API resources, hooks and Plugins page require replacement rather than incremental adaptation.

## 2. Frontend Architecture Inventory

### Application structure

- `dashboard/package.json`: React 19, React Router 7, TanStack Query 5, Radix UI, Tailwind 4, Vitest.
- `dashboard/src/main.tsx`: browser entry point.
- `dashboard/src/App.tsx`: application shell.
- `dashboard/src/router.tsx`: route table and page composition.
- `dashboard/src/navigation.ts`: sidebar sections and role-based visibility.
- `dashboard/src/route-table.ts`: declared implemented, placeholder and dynamic paths.
- `dashboard/src/app-providers.tsx`: Query client, authentication guard and API provider.
- `dashboard/src/components/app-layout.tsx`, `sidebar.tsx`, `navbar.tsx`: application shell.

### Plugin-related pages and components

- `dashboard/src/features/plugins/plugin-page.tsx`
  - `PluginPage`
  - `toInstallBody`
  - The only Plugin management screen.
- `dashboard/src/features/routes-wizard/create-route-wizard.tsx`
  - `CreateRouteWizardPage`
  - `EditRouteWizardPage`
  - Plugin selection and configuration step.
- `dashboard/src/features/routes-wizard/wizard-model.ts`
  - `PluginBindingDraft`
  - `WizardDraft`
  - `toCreateRequest`
  - `fromRoute`
- `dashboard/src/components/status-badge.tsx`
  - `EnabledBadge`, used for Plugin enablement and other boolean states.
- `dashboard/src/features/runtime/RuntimePage.tsx`
  - Runtime/inventory view; still uses the phrase "Plugin and Capability state".

### Frontend models and API layer

- `dashboard/src/api/types.ts`
  - Hand-maintained, generated-style TypeScript mirror of API DTOs.
  - Legacy Plugin types: `PluginListResponse`, `PluginResponse`, `AvailablePluginListResponse`, `AvailablePluginResponse`, `PluginBindingResponse`.
- `dashboard/src/api/resources.ts`
  - `createResources(http)`.
  - Legacy Plugin resource group at `const plugins`.
- `dashboard/src/api/http.ts`
  - `createHttpClient`, environment header injection, bearer token injection, `ApiError` normalization.
- `dashboard/src/api/auth.ts`
  - Access-token provider contract.
- `dashboard/src/api/config.ts`
  - API base URL and environment options.
- `dashboard/src/lib/environment.ts`
  - `ENVIRONMENTS`, `readSelectedEnvironment`, `storeSelectedEnvironment`.
- `dashboard/src/components/environment-selector.tsx`
  - Environment selection in the shell.
- `dashboard/src/api/errors.ts`
  - `ApiError`, field-error normalization.
- `dashboard/src/features/services/queries.ts`
  - Plugin query keys and hooks live beside Service queries: `pluginKeys`, `usePlugins`, `useAvailablePlugins`, `usePlugin`, `usePluginMutations`, `InstallPluginBody`.

### Existing frontend tests

Plugin-specific tests are absent. There is no `dashboard/src/test/plugin-page.test.tsx` or equivalent. Plugin behavior is only indirectly covered by Route wizard tests:

- `dashboard/src/test/create-route-wizard.test.tsx`
- `dashboard/src/test/edit-route-wizard.test.tsx`
- `dashboard/src/features/routes-wizard/__tests__/wizard-model.test.ts`

The wizard model test asserts Plugin binding serialization, including the missing Activation field.

## 3. Legacy and Obsolete Code Inventory

| File / symbol | Current behavior | Why legacy / incompatible | Current architecture or API | Impact | Action |
|---|---|---|---|---|---|
| `dashboard/src/api/resources.ts` — `plugins` resource group (`const plugins`) | Calls `/api/v1/plugins`, `/plugins/available`, `PATCH /plugins/{id}/enable`, `/disable`, `PUT /upgrade`, `/configuration`, `DELETE /plugins/{id}` | These endpoints encode install/enable/disable/uninstall and Plugin-wide configuration, not the Plugin-first model | `/api/v1/plugin-catalog`, `/plugin-registrations`, `/plugin-settings`, Service/Route binding endpoints, observation endpoints | High | Replace |
| `dashboard/src/api/types.ts` — `PluginResponse` | Carries `scope`, `isEnabled`, `installedAt`, `lastEnabled`, `lastDisabled`, Plugin-wide `configuration` | Mixes registration, activation, package/runtime state and scoped configuration into one record | `PluginRegistrationResponse`; `PluginSettingsResponse`; `PluginObservationResponse` | High | Replace |
| `dashboard/src/api/types.ts` — `AvailablePluginResponse` | Carries legacy `scope`, schema/default configuration from `/plugins/available` | Describes a lifecycle-era "available Plugin" rather than catalog discovery state | `PluginCatalogEntryResponse` with `pluginId`, `manifest`, `discoveryState`, `registered`, `diagnostics` | High | Replace |
| `dashboard/src/api/types.ts` — `PluginListResponse`, `AvailablePluginListResponse` | Legacy list wrappers | Correspond to retired list resources | `PluginRegistrationListResponse`, `PluginCatalogResponse` | Medium | Adapt |
| `dashboard/src/features/services/queries.ts` — `pluginKeys`, `usePlugins`, `useAvailablePlugins`, `usePlugin`, `usePluginMutations`, `InstallPluginBody` | Reads and mutates the legacy lifecycle | Hook names and cache keys assume one Plugin lifecycle aggregate | New query keys for catalog, registrations, settings, bindings, observations | High | Replace |
| `dashboard/src/features/plugins/plugin-page.tsx` — `PluginPage`, `toInstallBody` | Installs discovered Plugins, enables/disables, uninstalls, edits Plugin-wide JSON | Treats registration as installation and activation as a Plugin-wide boolean | Registration; Environment-wide Gateway settings; Service/Route bindings; observations | High | Replace |
| `dashboard/src/features/routes-wizard/create-route-wizard.tsx` — Plugin step (`usePlugins`, `plugin.isEnabled`, `plugin.configuration`) | Chooses from legacy installed Plugin list and seeds route override from Plugin-wide configuration | Uses retired activation/config model and cannot distinguish registration, Gateway settings or ServiceRoute binding | Registration + `PluginGroup.ServiceRoute`; Route binding with `Activation`; catalog metadata | Medium | Adapt |
| `dashboard/src/features/routes-wizard/wizard-model.ts` — `PluginBindingDraft`, `toCreateRequest` | Sends `pluginId`, `required`, optional `configuration` only | Drops the current `Activation` field supported by Route binding contracts | `PluginBindingRequest` includes `Activation` | Medium | Adapt |
| `dashboard/src/api/types.ts` — `PluginBindingResponse` | Declares `pluginId`, `required`, `configuration` only | Does not mirror the API response, which includes `activation` | Backend `PluginBindingResponse` includes `Activation` | Medium | Adapt |
| `dashboard/src/components/status-badge.tsx` — `EnabledBadge` | Renders a boolean enabled state for Plugins | Legacy Plugin lifecycle status conflates activation, registration and runtime state | Separate registration state, activation state and observation freshness badges | Medium | Adapt |
| `dashboard/src/features/runtime/RuntimePage.tsx:188` | Text: "Gateway-reported Plugin and Capability state" | Reintroduces the removed Capability concept in UI wording | Plugin is the managed unit; no Capability concept | Low | Replace text |
| `dashboard/src/features/runtime/RuntimePage.tsx` and `dashboard/src/features/runtime/queries.ts` | Uses `/api/v1/runtime/gateways` and legacy runtime inventory fields | Runtime inventory is advisory and does not expose the new Plugin observation contracts | `/api/v1/plugin-observations`, `/api/v1/gateways/{gatewayId}/plugin-observations` | Medium | Investigate / Adapt |
| `dashboard/src/features/snapshots/create-snapshot-page.tsx` | Describes capturing "enabled plugin configuration" | Wording reflects the old enablement model | Snapshot captures the Plugin execution plan and immutable Plugin lock | Low | Adapt wording |

## 4. Backend / Frontend API Compatibility Matrix

| Area | Current backend contract on `develop` | Existing frontend integration | Compatible? | Missing frontend work | Missing backend capability |
|---|---|---|---|---|---|
| Plugin catalog | `GET /api/v1/plugin-catalog`; `GET /api/v1/plugin-catalog/{pluginId}` | `AvailablePluginResponse` via `GET /api/v1/plugins/available` | No | Catalog types, resource client, catalog UI | No |
| Plugin registration | `GET/POST /api/v1/plugin-registrations`; `GET/PUT/DELETE /{pluginId}` with lifecycle `If-Match` | Legacy `/api/v1/plugins` list/get/install/uninstall | No | Registration list/detail/register/replace/unregister UI and ETag handling | No |
| Environment Plugin settings | `GET /api/v1/plugin-settings`; Activation/configuration/order mutations with revision `If-Match` | Legacy enable/disable and Plugin-wide configuration | No | Settings types, hooks, ETag handling, Gateway configuration/order UI | No |
| Gateway Plugin activation | `PUT/DELETE /api/v1/plugin-settings/activation/gateway/{pluginId}` | None | No | UI and hooks | No |
| Gateway Plugin configuration/order | `/configuration/gateway/{pluginId}`, `/order/gateway`, `/order/service-route` | None | No | UI and hooks | No |
| Service Plugin bindings | `GET/PUT/DELETE /api/v1/services/{serviceId}/plugins[/{pluginId}]` | None | No | Binding list/edit UI | No |
| Route Plugin bindings | `GET/PUT/DELETE /api/v1/routes/{routeId}/plugins[/{pluginId}]` | Route wizard sends `pluginBindings` on create/replace | Partial | Activation-aware binding UI; direct binding management | No |
| Plugin observations | `GET /api/v1/plugin-observations?pluginId=`; `GET /api/v1/gateways/{gatewayId}/plugin-observations` | None; Runtime page uses older runtime endpoints | No | Observation types and UI | No |
| Snapshot / Publication | Existing Snapshot and Publication APIs | Snapshots and Publications pages | Mostly | Refresh Plugin-specific display semantics | No |
| Legacy Plugin lifecycle | `/api/v1/plugins` still present but deprecated with replacement headers | The Dashboard depends on it | Legacy-compatible only | Remove dependency before Sunset | No |

### Proven backend gap

The new catalog response exposes `PluginManifest` and diagnostics, but not the Gateway/Service/Route configuration schemas or default configuration. The legacy `/api/v1/plugins/available` response does expose `configurationSchemaJson` and `defaultConfiguration`. If the legacy endpoint is retired, the Dashboard loses the schema information it needs to edit Plugin configuration safely. A current catalog or dedicated schema contract must be added before legacy retirement.

## 5. Architecture Compliance Findings

### Confirmed violations

1. **Plugin is treated as an install/enable unit.**
   - `dashboard/src/features/plugins/plugin-page.tsx` uses "Available plugins", "Install", "Enable", "Disable" and "Uninstall".
   - This contradicts the rule that registration does not mean package installation or Gateway deployment, and that activation is separate.

2. **Plugin-wide configuration and enablement are still modeled.**
   - `PluginResponse.configuration`, `isEnabled`, `scope` in `dashboard/src/api/types.ts`.
   - Current configuration belongs to Environment-wide Gateway settings or Service/Route bindings.

3. **Gateway settings are not represented as Environment-wide resources.**
   - No Dashboard UI reads or writes `PluginSettingsResponse` or the Gateway activation/configuration/order endpoints.

4. **Service/Route binding ownership is not represented.**
   - `dashboard/src/features/services/service-detail-page.tsx` has no Service Plugin binding section.
   - `dashboard/src/features/routes/route-details-page.tsx` has no Route Plugin binding section.

5. **Route binding UI omits Activation.**
   - `PluginBindingDraft` and `PluginBindingResponse` omit the field, though the API supports it.

6. **Capability terminology remains.**
   - `dashboard/src/features/runtime/RuntimePage.tsx:188` says "Plugin and Capability state".

### Confirmed compliant areas

- Environment selection exists and every request sends `X-Environment` (`dashboard/src/api/http.ts`, `dashboard/src/lib/environment.ts`).
- Gateway identity remains `GatewayId` in the frontend types.
- Route configuration is represented as a Route override; no frontend code merges Route and Service Plugin configuration.
- The frontend does not expose package installation or removal as a separate product capability beyond the legacy Plugin page wording.

## 6. Reusable Components and Models

### Reusable without redesign

- `dashboard/src/api/http.ts`
- `dashboard/src/api/errors.ts`
- `dashboard/src/api/auth.ts`
- `dashboard/src/lib/environment.ts`
- `dashboard/src/components/environment-selector.tsx`
- `dashboard/src/app-providers.tsx`
- UI primitives under `dashboard/src/components/ui/`
- `dashboard/src/components/data-table.tsx`
- `dashboard/src/components/json-code.tsx`
- `dashboard/src/components/json-highlight.tsx`
- `dashboard/src/components/page-state.tsx`
- `dashboard/src/components/query-error-state.tsx`
- Route wizard shell and validation structure in `dashboard/src/features/routes-wizard/`

### Requires adaptation

- `PluginBindingDraft` and Route create/replace serialization.
- `PluginBindingResponse`.
- `EnabledBadge` usage for Plugins.
- Runtime Plugin wording and observation mapping.
- Snapshot Plugin version presentation.

### Requires replacement

- Legacy Plugin resource group and TypeScript types.
- Plugin query hooks in `dashboard/src/features/services/queries.ts`.
- `PluginPage` data and mutation model.

## 7. Confirmed Gaps and Risks

1. **High:** The Dashboard Plugin UI depends entirely on a deprecated API surface.
2. **High:** No Plugin settings UI exists for Environment-wide Gateway activation, configuration or ordering.
3. **High:** No Plugin binding UI exists for Services; Route binding UI is only partial through the wizard.
4. **Medium:** Route binding Activation is dropped by the frontend model.
5. **Medium:** No Plugin observation UI exists.
6. **Medium:** Catalog schema/default configuration is absent from the new catalog contract.
7. **Medium:** No focused Plugin page tests exist.
8. **Low:** Remaining Capability wording in Runtime.

### Open questions

- Whether Plugin registration management belongs in the Dashboard or remains API/SDK-only.
- Whether the Gateway settings resource should be one page or split into activation, configuration and order pages.
- How Plugin observations should be presented without implying live health from advisory inventory.

## 8. Prioritized Migration Roadmap

1. **Add current Plugin API types and resources.**
   - Catalog, registration, settings, bindings, observations.
   - Preserve `If-Match` revision and lifecycle values.
2. **Replace the Plugin page data layer.**
   - Separate catalog discovery from registration.
   - Remove install/enable/uninstall semantics from the Plugin page.
3. **Build Environment Plugin settings UI.**
   - Global/Gateway activation.
   - Gateway configuration and order.
   - Gateway and ServiceRoute order lists.
4. **Add Service and Route binding management.**
   - Include Activation, Required and configuration.
   - Adapt the Route wizard to use the current registration/catalog contracts.
5. **Add Plugin observation views.**
   - Per Plugin and per Gateway.
   - Clearly mark advisory/stale/never-reported states.
6. **Adapt Runtime and Snapshot Plugin wording.**
7. **Remove legacy Plugin hooks, types and page code.**
8. **Add frontend Plugin tests.**
   - Page rendering, ETag/If-Match, stale conflict, binding activation, observation states.

## 9. Recommended Next Implementation Task

Implement the frontend Plugin API foundation first: current TypeScript contracts and resource methods for catalog, registration, settings, bindings and observations, with focused HTTP-client tests. The Plugin page should then be rebuilt on that foundation before touching visual design.

## Evidence and Limits

- Inspected actual Dashboard source under `dashboard/src`, backend Plugin controllers under `src/BitWrite.OcelotConsole.Api/Controllers`, current SDK Plugin client, and the approved architecture/fencing documents.
- The Dashboard was not run interactively; findings are from source inspection.
- No backend endpoint was assumed beyond those present in the current controllers.
- No files outside this assessment document were changed.
