# BitWrite Ocelot Console — Frontend Architecture

**Status:** Initial implementation architecture for the new Dashboard  
**Repository baseline:** `develop` at `e5fc35b4b81725faf118870666ae001b124e64e0`  
**New frontend root:** `dashboard/bitwrite-ocelot-ui/`  
**Legacy frontend:** `dashboard/bitwrite-ocelot-ui-0/` (preserved; not the implementation target)  
**Visual authority:** [DESIGN-SYSTEM.md](./DESIGN-SYSTEM.md)

---

## 1. Purpose and implementation boundary

Build a new, production-quality Dashboard against the backend that exists on the audited `develop` baseline. The new project is a clean frontend implementation in `dashboard/bitwrite-ocelot-ui/`.

This document defines the application structure, API integration, data ownership, page responsibilities and implementation boundaries. It does not authorize backend changes or silently assume APIs that are not present.

The old Dashboard is a reference for discovering existing API client patterns, form coverage and operational edge cases. It is not a source of architecture or Plugin lifecycle truth. In particular, its legacy Plugin page and legacy `/api/v1/plugins` resource wrapper must not be copied as the new Plugin experience.

### 1.1 Evidence categories

- **Verified backend contract:** present in API controllers/DTOs on the baseline commit.
- **Verified repository convention:** present in the old Dashboard source or repository configuration.
- **Frontend design decision:** proposed organization or behavior for the new application.
- **Open dependency:** cannot be implemented truthfully until an API or product decision exists.

The backend controller and DTO source is authoritative for request and response shape. The approved Plugin architecture is authoritative for the product semantics. This document does not override either.

## 2. Repository and technology baseline

### 2.1 Repository layout

The new frontend is bootstrapped in `dashboard/bitwrite-ocelot-ui/`. The previous Dashboard lives in `dashboard/bitwrite-ocelot-ui-0/`.

Target layout:

```text
dashboard/
  bitwrite-ocelot-ui/                 # New application
    public/
    src/
      app/                            # Providers and app composition
      api/                            # HTTP client, errors and query keys
      components/
      features/
      hooks/
      lib/
      styles/
      main.tsx
    index.html
    package.json
    tsconfig*.json
    vite.config.ts
    ...
  bitwrite-ocelot-ui-0/               # Preserved legacy application
```

The exact feature folder structure may be refined as pages are implemented, but keep API transport, feature workflows, shared components and app composition separate.

### 2.2 Technology

The existing Dashboard package establishes a repository-proven stack:

- React 19
- TypeScript (strict application-level type checking)
- Vite
- Tailwind CSS v4
- React Router
- TanStack Query
- Radix UI primitives / shadcn component conventions
- Lucide icons
- Vitest, jsdom and React Testing Library
- oxlint

**Design decision:** Reuse this proven stack for the new project unless a concrete compatibility issue appears. Do not introduce a second UI framework, state library, CSS system or data-fetching library without a demonstrated requirement.

Fonts and visual tokens follow DESIGN-SYSTEM.md, not the legacy Dashboard's existing CSS palette.

### 2.3 Separation

- New app package scripts, dependencies, source and build output belong under `dashboard/bitwrite-ocelot-ui/`.
- Keep the existing CI workflow's separate Dashboard project targeting the new directory in view; do not silently repoint it to the legacy project.
- Do not edit or delete the legacy project as part of new UI implementation.
- Do not modify backend source or authoritative Plugin architecture documents under a Dashboard-only task.

## 3. Backend architecture and request context

### 3.1 API base

The backend exposes versioned REST endpoints under `/api/v1`. The old Dashboard uses a same-origin `/api` Vite proxy in development, with an optional `VITE_DEV_API_TARGET` override. The API base URL should be environment-configurable and must not be hardcoded into feature components.

The API uses JSON request/response bodies and bearer-token authentication for protected endpoints. The API also returns structured validation and domain errors with correlation IDs in several paths.

### 3.2 Environment is a request header

For Environment-scoped Control Plane operations, the backend resolves the Environment from the `X-Environment` request header. A request without it is rejected with `ENVIRONMENT_NOT_SELECTED`; the backend does not silently substitute a configured Environment for an HTTP request.

The configured `Environment` setting is used by background work that has no HTTP request. It is not a list endpoint and is not the browser's selected Environment.

Frontend requirements:

1. One application-level Environment context owns the selected Environment.
2. The HTTP client adds `X-Environment` to every Environment-scoped request.
3. Environment-scoped TanStack Query keys include the selected Environment.
4. Switching Environment invalidates/removes old Environment-scoped cache entries and refetches the active screen.
5. If no Environment is selected, block Environment-scoped queries and explain how to select/configure one.
6. Do not infer the selected Environment from `ASPNETCORE_ENVIRONMENT`.
7. Do not hardcode a Development/Staging/Production list as if the backend returned it. The current backend tree has no Environment catalog/list endpoint. Initial allowed choices must come from explicit deployment configuration or an agreed UI configuration source; otherwise the selector must support a deliberately supplied Environment name without pretending to discover all names.

Publication request bodies that name an Environment must match the `X-Environment` header. The API rejects mismatches. Construct both from the same application context; do not let an individual form independently choose a second Environment.

### 3.3 Authentication and first-run

Verified API endpoints include:

- `POST /api/v1/auth/login` — local username/password login; returns access token, refresh token, expiry and user identity fields.
- `POST /api/v1/auth/logout` — authenticated logout.
- `POST /api/v1/identity/tokens/refresh` — refresh-token flow.
- `POST /api/v1/identity/tokens/rotate` — refresh-token rotation.
- `POST /api/v1/identity/tokens/revoke` — revoke refresh token.
- `POST /api/v1/bootstrap/initial-admin` — anonymous initial administrator bootstrap using deployment-supplied secrets/configuration; the request does not submit credentials.
- `GET /api/v1/settings` — system settings and first-run status.
- `POST /api/v1/settings/first-run` — one-time Ocelot version choice and first-run completion.

Authentication implementation requirements:

- Build a single auth provider and token lifecycle service.
- Keep token handling out of page components.
- Handle access-token expiry/refresh centrally and avoid concurrent refresh races.
- On 401, attempt the approved refresh flow once where appropriate; if refresh fails, clear the session and return to login.
- Handle 403 separately from 401.
- Never put credentials or tokens in logs, URLs, query keys, diagnostics or error messages.
- Do not assume the old Dashboard's existing auth behavior is correct. Its source contains conflicting comments and storage behavior; implement from the actual backend contract and a reviewed security decision.
- The backend JWT validation authority/configuration must be checked against deployment configuration before selecting a browser storage strategy. Do not assume a refresh token can safely be persisted in localStorage. Prefer a secure, reviewed token storage approach; this may require a backend BFF/HttpOnly-cookie decision that is not established by the current API controllers.

The first-run experience must be an explicit setup flow, not a normal authenticated settings page. Read current settings, show the immutable Ocelot version choice and only the settings the first-run endpoint accepts. After completion, re-read settings and continue to bootstrap/login as the backend flow requires. The exact bootstrap/login sequence must be confirmed from deployment configuration and backend behavior; do not invent an initial username/password from the browser.

## 4. Application architecture

### 4.1 Layers

```text
React Pages / Feature Components
            |
Feature Hooks and View Models
            |
Typed API Resources (endpoint-specific)
            |
Shared HTTP Client + Auth + Environment Context
            |
ASP.NET Core API (/api/v1)
```

Responsibilities:

**App layer**
- Router, global providers, auth guard, first-run guard, Environment context, app shell and error boundary.

**Feature layer**
- Page composition, feature-specific query/mutation hooks, forms, local view models and user workflows.

**API layer**
- Typed request/response contracts, resource functions, HTTP client, error normalization, auth and Environment headers.

**Shared components**
- Design-system primitives and reusable patterns: tables, page headers, status labels, JSON viewer/editor, field errors, empty/loading/error states, confirmation dialogs and lifecycle views.

Keep domain-specific rules in the feature that owns them or in small pure functions with unit tests. Do not create a frontend mirror of the entire backend Domain model.

### 4.2 Routing

Use React Router with a protected application shell. Suggested route map:

| Route | Feature |
|---|---|
| `/setup` | First-run setup |
| `/login` | Authentication |
| `/` | Overview |
| `/gateways` | Gateway inventory |
| `/gateways/:gatewayId` | Gateway detail and observations |
| `/services` | Service list |
| `/services/new` | Create Service |
| `/services/:serviceId` | Service detail and endpoints/bindings |
| `/routes` | Route list |
| `/routes/new` | Create Route |
| `/routes/:routeId` | Route detail |
| `/routes/:routeId/edit` | Edit Route |
| `/global-configuration` | Ocelot Global Configuration |
| `/plugins/catalog` | Plugin catalog |
| `/plugins/registrations` | Plugin registrations |
| `/plugins/:pluginId` | Plugin details and registration |
| `/plugin-settings` | Environment-wide Gateway Plugin settings |
| `/plugin-observations` | Plugin observations |
| `/snapshots` | Snapshot list |
| `/snapshots/new` | Snapshot creation/review |
| `/snapshots/:version` | Snapshot detail, export and compare |
| `/publications` | Publication history |
| `/publications/:publicationId` | Publication detail and progress |
| `/runtime` | Gateway Runtime status |
| `/delivery-metrics` | Configuration delivery metrics |
| `/audit` | Audit log |
| `/settings` | System settings |
| `/users`, `/users/:id` | User administration |
| `/roles`, `/roles/:id` | Role and permission administration |
| `/licenses` | License management |

This is a route proposal, not a requirement to implement every screen in the first milestone. Route availability and action visibility must follow actual endpoint and permission support. Avoid placeholder links in the production navigation.

There is no Environment management route because no Environment CRUD/list API was found.

### 4.3 Feature folder pattern

A feature should contain only the pieces it owns. Example:

```text
features/
  routes/
    pages/
    components/
    queries.ts
    mutations.ts
    schema.ts
    model.ts
    index.ts
  plugins/
    catalog/
    registrations/
    settings/
    observations/
  publications/
  snapshots/
  gateways/
  services/
  global-configuration/
  runtime/
  delivery-metrics/
  audit/
  identity/
  settings/
```

Use a feature barrel only where it improves imports. Avoid one giant resource file or one giant page component.

## 5. API client design

### 5.1 HTTP client

Create one typed HTTP client responsible for:

- Base URL and URL construction.
- JSON serialization and response parsing.
- Bearer token injection.
- `X-Environment` injection for Environment-scoped calls.
- AbortSignal propagation.
- Correlation ID extraction.
- Error normalization.
- 401 refresh coordination.
- 204/empty response handling.
- Safe handling of non-JSON responses.

Feature code must not call `fetch` directly.

### 5.2 API resource modules

Keep endpoint functions grouped by backend resource:

```text
api/
  client.ts
  errors.ts
  auth.ts
  environment.ts
  contracts/
  resources/
    gateways.ts
    services.ts
    routes.ts
    global-configuration.ts
    plugin-catalog.ts
    plugin-registrations.ts
    plugin-settings.ts
    plugin-bindings.ts
    plugin-observations.ts
    snapshots.ts
    publications.ts
    runtime.ts
    audit.ts
    settings.ts
    users.ts
    roles.ts
    licenses.ts
```

Each resource function should have a single responsibility and use the exact backend method, path, query and body. Request/response types should be sourced from backend DTOs and kept explicit; do not reuse response DTOs as request DTOs where the API defines different shapes.

### 5.3 Query cache

Use TanStack Query for server state:

- Stable query-key factories per feature.
- Include Environment for Environment-scoped resources.
- Include pagination, filters and search values in keys.
- Use server pagination where endpoints are paged.
- Cancel obsolete requests when filters, route IDs or Environment change.
- Invalidate only the resources affected by a mutation.
- Preserve stale data during background refresh, but visibly indicate stale state when freshness matters.
- Never use client-side fabricated counters as if they were server totals.

Use React state for transient UI state such as open dialogs, current wizard step and unsaved editor buffers. Avoid duplicating server records into a global client store.

### 5.4 Error contract

Normalize errors into a shared shape containing:

- HTTP status.
- Stable error code where supplied.
- Human-readable message.
- Correlation ID.
- Field-level validation details.
- Retryability classification.

Map validation errors to the field/step that owns the API field. Do not discard server warnings. Do not retry non-idempotent mutations automatically.

## 6. Verified API surface

The following inventory was checked against API controllers on the baseline commit. It is the integration map for the new frontend.

### 6.1 Gateways

Controller: `GatewaysController` — `/api/v1/gateways`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/gateways?page=&pageSize=` | Paged Gateway Node records |
| GET | `/api/v1/gateways/{id}` | One Gateway record |
| POST | `/api/v1/gateways` | Register Gateway identity |
| PUT | `/api/v1/gateways/{id}` | Update name/description |
| DELETE | `/api/v1/gateways/{id}` | Decommission; retained identity/history, subject to eligibility |
| GET | `/api/v1/gateways/{id}/deletion-eligibility` | Explain decommission eligibility |
| PUT/DELETE | `/api/v1/gateways/{id}/bootstrap-secret` | Manage Gateway bootstrap secret |
| POST | `/api/v1/gateways/{id}/sessions` | Gateway session acquisition; not a human UI action |

The list and creation endpoints are currently marked anonymous in the controller; detail and management actions have permission policies. Do not assume all Gateway routes share the same authorization policy. Never expose or echo a bootstrap secret after submission.

A Gateway is one provisioned Node identity identified by `GatewayId`. Do not add a separate logical Gateway/Node layer or per-Node desired Plugin configuration.

### 6.2 Services

Controller: `ServicesController` — `/api/v1/services`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/services?page=&pageSize=` | Paged Service list |
| GET | `/api/v1/services/{id}` | Service detail |
| POST | `/api/v1/services` | Create Service |
| PUT | `/api/v1/services/{id}` | Update Service |
| DELETE | `/api/v1/services/{id}` | Delete Service |
| GET | `/api/v1/services/{id}/routes` | Route summaries for a Service |

Service endpoint DTO contains Host, Port and Weight on write; response additionally contains IsActive. It does not accept a scheme or path. Do not present Service endpoints as if they accepted Route downstream target fields.

### 6.3 Routes

Controller: `RoutesController` — `/api/v1/routes`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/routes?page=&pageSize=&serviceId=&isEnabled=&search=` | Paged Route list |
| GET | `/api/v1/routes/{id}` | Route detail |
| POST | `/api/v1/routes` | Create Route |
| PUT | `/api/v1/routes/{id}` | Replace complete Route configuration |
| DELETE | `/api/v1/routes/{id}` | Delete Route |
| PATCH | `/api/v1/routes/{id}/enable` | Enable Route |
| PATCH | `/api/v1/routes/{id}/disable` | Disable Route |
| POST | `/api/v1/routes/validate` | Validate unsaved Route draft |
| POST | `/api/v1/routes/{id}/validate` | Validate saved Route |
| GET | `/api/v1/routes/{id}/preview` | Saved Route Ocelot JSON preview |
| GET | `/api/v1/routes/{id}/effective` | Effective Route Ocelot JSON |
| GET | `/api/v1/routes/{id}/history` | Route change history |

Important contract rules:

- Create Route requires Key, Method, UpstreamPath, ServiceId and DownstreamTargets.
- Route DTO includes PluginBindings on create/replace and response.
- Replace is a full replacement, not a partial merge. Fields omitted/cleared according to the request contract are not silently preserved.
- Unsaved Route validation accepts the CreateRouteRequest shape and returns IsValid, Errors and Warnings with field/code/message.
- A draft validation response is not a saved preview. The saved preview/effective endpoints require a Route ID.
- The UI may show a local projection of an unsaved draft, but must label it as local and must not call it the server's canonical generated Ocelot JSON.
- Do not assume that every property in the Ocelot domain model is accepted by the HTTP DTO. The DTO is the contract.

### 6.4 Global Ocelot Configuration

Controller: `GlobalConfigurationController` — `/api/v1/global-configuration`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/global-configuration` | Read Global Ocelot Configuration |
| PUT | `/api/v1/global-configuration` | Replace supported Global Configuration values |

This is Gateway configuration output, not the Control Plane's own operational settings and not Plugin Activation's `Global` scope.

### 6.5 Plugin ecosystem — target endpoints

The new UI must use the Plugin-first API, not the legacy Plugin endpoints.

#### Catalog

Controller: `PluginCatalogController`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/plugin-catalog?page=&pageSize=&state=&registered=` | Discover Manifest catalog entries |
| GET | `/api/v1/plugin-catalog/{pluginId}` | Catalog entry detail |

Catalog discovery is read-only. It does not create a registration or prove package presence.

#### Registrations

Controller: `PluginRegistrationsController`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/plugin-registrations?page=&pageSize=` | Registered Plugin list |
| GET | `/api/v1/plugin-registrations/{pluginId}` | Registration detail and strong lifecycle ETag |
| POST | `/api/v1/plugin-registrations` | Register by exact PluginId |
| PUT | `/api/v1/plugin-registrations/{pluginId}` | Replace registration under If-Match |
| DELETE | `/api/v1/plugin-registrations/{pluginId}` | Unregister under If-Match; may return conflict if referenced |

Registration is not package installation, deployment, runtime loading, initialization, compatibility, health or activation. Preserve the exact case-sensitive Plugin ID. For replacement and unregister, send the strong lifecycle ETag from the latest registration response in `If-Match`. Handle 428/400/412/409 explicitly and reload current state on conflict.

#### Environment Plugin settings

Controller: `PluginSettingsController`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/plugin-settings` | Read the Environment Plugin Activation profile and revision |
| PUT/DELETE | `/api/v1/plugin-settings/activation/global/{pluginId}` | Set/remove Global Activation |
| PUT/DELETE | `/api/v1/plugin-settings/activation/gateway/{pluginId}` | Set/remove Gateway Activation |
| PUT/DELETE | `/api/v1/plugin-settings/configuration/gateway/{pluginId}` | Set/remove Gateway Plugin configuration |
| PUT | `/api/v1/plugin-settings/order/gateway` | Set Gateway Plugin order |
| PUT | `/api/v1/plugin-settings/order/service-route` | Set ServiceRoute Plugin order |

Mutations require the latest Plugin Settings revision via `If-Match`. Refresh the profile/ETag after each successful mutation. A stale revision must be presented as a concurrency conflict, not silently retried with a newer revision.

Gateway Activation, Gateway Plugin configuration and both Plugin order lists are Environment-wide and identical for all Gateway Nodes. There is no per-Gateway settings endpoint.

#### Service and Route Plugin bindings

Controller: `PluginBindingsController`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/services/{serviceId}/plugins` | Read Service Plugin bindings |
| PUT | `/api/v1/services/{serviceId}/plugins/{pluginId}` | Set Service binding |
| DELETE | `/api/v1/services/{serviceId}/plugins/{pluginId}` | Remove Service binding |
| GET | `/api/v1/routes/{routeId}/plugins` | Read Route Plugin bindings |
| PUT | `/api/v1/routes/{routeId}/plugins/{pluginId}` | Set Route binding |
| DELETE | `/api/v1/routes/{routeId}/plugins/{pluginId}` | Remove Route binding |

Bindings are owned by the Service or Route. The binding request includes Required, Configuration and Activation. Route override replaces Service configuration for the Plugin; it does not merge. Activation is independently resolved from configuration.

#### Plugin observations

Controller: `PluginObservationsController`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/plugin-observations?pluginId=` | Plugin observations across Gateway Nodes |
| GET | `/api/v1/gateways/{gatewayId}/plugin-observations` | Plugin observations for one Gateway Node |

Gateway inventory is also exposed through Runtime detail and includes Plugin observation dimensions such as package presence, registration, initialization, compatibility, health and active state, plus active Route keys and diagnostic codes. These dimensions are independent. Display unknown/stale observations honestly and correlate them with the exact active Publication/Snapshot where provided.

#### Legacy Plugin endpoints — do not use

The old Dashboard calls `/api/v1/plugins`, `/api/v1/plugins/available`, and legacy enable/disable/install/upgrade/configuration paths. These do not represent the current Plugin-first UI contract. Do not use them for the new Plugin screens, even if a legacy controller still exists in the backend.

### 6.6 Snapshots

Controller: `SnapshotsController` — `/api/v1/snapshots`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/snapshots?page=&pageSize=` | Snapshot list |
| POST | `/api/v1/snapshots` | Create immutable Snapshot |
| POST | `/api/v1/snapshots/preview` | Preview whole Environment Snapshot without storing |
| POST | `/api/v1/snapshots/validate` | Validate supplied Snapshot content |
| GET | `/api/v1/snapshots/{version}` | Snapshot detail |
| GET | `/api/v1/snapshots/{version}/compare?compareWith=` | Compare Snapshots |
| POST | `/api/v1/snapshots/{version}/clone` | Clone Snapshot |
| GET | `/api/v1/snapshots/{version}/export` | Export complete artifact set |
| POST | `/api/v1/snapshots/{version}/publish` | Compatibility publication entry point |
| POST | `/api/v1/snapshots/{version}/rollback` | Roll back to an eligible prior Publication |
| GET | `/api/v1/snapshots/{version}/deployment` | Deployment result |

Snapshot preview is the whole Environment's canonical server-generated artifact preview. It returns content, hash, route/service counts, Plugin versions, validation results, validity, Ocelot version and a proposed next version without consuming it.

Snapshot export contains the immutable artifact set: `ocelot.json`, `bitwrite.extensions.json`, and `manifest.json`, with per-artifact and aggregate hash information.

A Snapshot is immutable. Do not build an editor that mutates an existing Snapshot in place.

### 6.7 Publications

Controller: `PublicationsController` — `/api/v1/publications`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/publications?page=&pageSize=` | Publication list |
| GET | `/api/v1/publications/current` | Current Publication and history |
| GET | `/api/v1/publications/history?page=&pageSize=` | Publication history |
| GET | `/api/v1/publications/{id}` | Publication detail |
| POST | `/api/v1/publications/create` | Create Environment Publication |
| POST | `/api/v1/publications/{id}/execute` | Execute Publication |
| POST | `/api/v1/publications/{id}/cancel` | Cancel eligible Publication |
| GET | `/api/v1/publications/{id}/progress` | Publication progress |
| GET | `/api/v1/publications/diff?targetSnapshotVersion=&currentSnapshotVersion=&environment=` | Snapshot difference |

The backend also retains `POST /api/v1/snapshots/{version}/publish` and rollback compatibility routes. Prefer the explicit Publication lifecycle for the new UI where it matches the intended workflow, and keep the older Snapshot endpoints only where they expose a distinct operation such as preview, export, compare or rollback.

Publication is Environment-wide. Do not show a Node checklist or a “publish to selected Gateways” feature. The DTO may retain `TargetGatewayIds` for compatibility/audit metadata, but the approved architecture says activation scope is Environment CurrentVersion, not a manually selected Node set.

Distinguish:
- Latest Publication: most recently created historical record.
- Current Publication/CurrentVersion: Environment's selected desired state.
- Per-Node activation: independent Gateway convergence/observation.

Rollback may make an older Publication current. Never infer CurrentVersion from the highest Snapshot version or newest Publication timestamp.

### 6.8 Runtime and delivery metrics

Controller: `RuntimeController`

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/v1/runtime/status?gatewayId=` | Runtime status for one Gateway |
| GET | `/api/v1/runtime/gateways` | Runtime status for all Gateways |
| GET | `/api/v1/runtime/gateways/{id}` | Gateway Runtime detail and inventory |
| POST | `/api/v1/runtime/reconcile` | Request reconciliation for a Gateway |
| GET | `/api/v1/runtime/delivery-metrics?from=&to=&limit=` | Configuration delivery attempts and outcomes |

Delivery metrics measure configuration delivery attempts, successes, failures and error frequencies. They do **not** measure request traffic, throughput, latency, HTTP request error rate or user traffic. Do not add those charts until an API explicitly provides those measurements.

Runtime status is reported/observed data. Show heartbeat, last synchronization, last configuration applied, versions and inventory freshness separately. Do not treat a stored status label as proof of a recent healthy heartbeat.

### 6.9 Audit, settings, identity, roles and licenses

Verified controllers also expose:

- Audit: `GET /api/v1/audit`, `GET /api/v1/audit/{id}`, `GET /api/v1/audit/stats`.
- Settings: `GET /api/v1/settings`, `POST /api/v1/settings/first-run`, `PUT /api/v1/settings`.
- Users: `/api/v1/users` list/detail/create/update/enable/disable/role assignment.
- Roles: `/api/v1/roles` list/detail/create/update/activate/deactivate, `/permissions/catalog`, permission assignment/removal.
- Identity: sessions, refresh, rotate and revoke operations under `/api/v1/identity`.
- Licenses: `/api/v1/licenses` and lifecycle actions.

Before implementing these pages, inspect their complete DTOs, permission policies and workflow constraints. Do not infer license states, audit filters, IAM policy semantics or hidden pagination parameters from the route names alone.

## 7. Feature workflows

### 7.1 Overview

The Overview should summarize verified API data, not invent telemetry. Candidate sections:

- Current Publication and Snapshot identity.
- Gateway Node fleet and freshness.
- Services and Routes counts using server `totalCount`.
- Pending Draft indicators using explicit `isDraft` fields where exposed.
- Recent Snapshot/Publication activity.
- Configuration delivery outcomes and recent errors.
- Attention-required list for stale inventory, failed delivery or incomplete activation evidence.

A metric is visible only when the query returned enough data to calculate it correctly. Do not count only the first page and present it as a total. Do not show a fabricated “healthy percentage” from a mixture of unknown states.

### 7.2 Gateway Management

Separate:
- Gateway record (identity, name, description, retained lifecycle).
- Runtime observation (status, heartbeat, synchronization and applied version).
- Plugin inventory (independent observation dimensions).
- Decommission eligibility and action.

The UI must explain that decommissioning retains the identity/history and can be refused once publication references make it ineligible. A Gateway Node is not an independent desired configuration target.

### 7.3 Services and Routes

Service owns its endpoint records and groups Routes. Route owns upstream matching and downstream routing behavior.

Route editor behavior:
1. Load Services and registered ServiceRoute Plugins from current APIs.
2. Maintain an explicit typed unsaved draft.
3. Validate local required fields for immediate feedback.
4. Call `POST /api/v1/routes/validate` for server validation and map errors/warnings to owning fields/steps.
5. Save with POST for new Route or PUT for existing Route.
6. Refetch the saved Route and its related Service/Plugin binding views.
7. For saved Route only, offer server preview/effective JSON endpoints.
8. Keep the whole Environment Snapshot preview separate from Route preview.

The editor should support only fields present in `CreateRouteRequest`/`UpdateRouteRequest`. If a domain feature is absent from the DTO, it is not a UI field until the backend contract changes.

### 7.4 Plugin management

Use four distinct experiences:

1. Catalog — what Manifest metadata the Control Plane has discovered.
2. Registrations — which Plugins have a Control Plane registration record.
3. Environment Plugin settings — Global/Gateway Activation, Gateway configuration and order lists.
4. Service/Route bindings — configuration and Activation at the owning resource.
5. Observations — what Gateway Nodes have reported about package/runtime state.

The number above is five surfaces; the important boundary is that none is collapsed into a Plugin-wide Installed/Enabled flag.

Use schema/Manifest information only where the actual catalog response exposes it. If the schema contract is unavailable or incomplete, show raw validated metadata and do not invent a schema-driven form. The architecture backlog's schema-driven editor is a separate deliverable and should be implemented only when the catalog response actually supplies the required schema fields.

### 7.5 Snapshot and Publication workflow

Recommended operator flow:

1. Review current Environment Draft changes.
2. Request whole-Environment Snapshot preview.
3. Show validation results and blocking errors.
4. Create immutable Snapshot only after explicit confirmation.
5. Review Snapshot artifacts/hash and validation.
6. Create Environment Publication for that Snapshot.
7. Execute Publication.
8. Poll progress endpoint or refresh on a measured interval.
9. Show per-Node convergence separately from Publication record status.
10. For rollback, require an eligible existing published Snapshot and an explicit reason.

Do not imply that creating a Snapshot publishes it. Do not imply that creating a Publication immediately means all Gateway Nodes have activated it.

## 8. State ownership and data contracts

### 8.1 Server state

TanStack Query owns:
- Gateway, Service, Route and Global Configuration reads.
- Plugin catalog, registrations, settings, bindings and observations.
- Snapshot, Publication and Runtime reads.
- Audit, Settings, Users, Roles and License reads.

### 8.2 Local state

React component/feature state owns:
- Open dialogs/drawers.
- Current wizard step.
- Unsaved Route/Service/Plugin form buffer.
- JSON editor buffer and formatting state.
- Table column visibility and temporary filter input (if not server-backed).
- Confirmation text and transient notification state.

Do not persist unsaved editor buffers as if they were backend Draft resources. The current Route/Service/Global Configuration endpoints expose saved records and `isDraft` indicators; this does not establish a general-purpose Draft document API.

### 8.3 Type strategy

- Define wire DTOs close to the API resource layer.
- Keep request and response interfaces separate.
- Keep IDs as strings at the wire boundary; do not assume all IDs are interchangeable.
- Preserve case-sensitive Plugin IDs exactly.
- Preserve nullable values as nullable; do not convert null to zero, empty string or false without an explicit view-model rule.
- Keep dates as ISO strings in wire types and parse at display boundaries.
- Keep JSON configuration values as validated JSON text/unknown until the Plugin schema contract supports typed fields.
- Do not copy backend Domain aggregates wholesale into TypeScript.

## 9. Authorization and route guards

Backend authorization policies are the security boundary. UI visibility is only a usability layer.

- Read the authenticated user's effective permission/role information from the supported identity APIs before deriving visible navigation.
- Hide or disable actions the user cannot perform when permission evidence is available.
- Always handle 401 and 403 from the API even if a button was visible.
- Do not copy the legacy Dashboard's hardcoded role-to-navigation matrix as a final permission model.
- Treat anonymous endpoints individually; do not infer policy from a controller's neighbors.
- A route guard must distinguish unauthenticated, forbidden, setup-required and Environment-not-selected states.

The current controllers expose permission policy strings on many endpoints. A complete endpoint-to-permission matrix should be generated from controller attributes and reconciled with the actual permission catalog before the Administration UX is finalized.

## 10. Refresh and operational freshness

- Use endpoint-specific stale times. Operational observations and Publication progress need shorter refresh windows than immutable Snapshot details.
- Poll Publication progress only while a Publication is active or the operator is viewing its live progress.
- Stop polling when the page is hidden or the operation reaches a terminal state.
- Do not poll high-volume lists continuously.
- Use server timestamps for freshness indicators.
- Distinguish no report, stale report, partial inventory and explicit failed collection.
- Do not turn absent data into a zero-value chart.

## 11. Error and mutation behavior

Every mutation should follow this sequence:

1. Validate local input.
2. Disable duplicate submission while the request is pending.
3. Send the exact request contract and required concurrency headers.
4. Show field-level server validation or a structured domain error.
5. On success, invalidate/refetch affected query keys.
6. Show a concise confirmation and keep important resulting identifiers/status visible.
7. On conflict, refresh the current resource and explain what changed; do not automatically overwrite.

Important conflict classes include:
- Environment missing/mismatch.
- Plugin registration ETag conflict.
- Plugin Settings revision conflict.
- Plugin referenced by retained Snapshot or other resource.
- Gateway decommission ineligibility.
- Snapshot invalidity or artifact/Publication eligibility.
- Publication state conflict.

## 12. Implementation sequence

Build the new Dashboard incrementally in this order:

### Phase 1 — Foundation
- Project skeleton and package configuration.
- Design tokens, typography and responsive app shell.
- Router and providers.
- HTTP client, error normalization, Environment context.
- Authentication and first-run flow after storage/refresh behavior is verified.
- Shared loading/error/empty/forbidden/stale components.

### Phase 2 — Core operator experience
- Overview based only on real API data.
- Gateway list/detail and Runtime observations.
- Services list/detail and Route relationships.
- Routes list/detail and full Route editor with server validation.
- Global Ocelot Configuration editor.

### Phase 3 — Plugin-first experience
- Plugin Catalog and Registration list/detail.
- ETag-aware registration lifecycle.
- Environment Plugin settings with revision-aware writes.
- Service/Route Plugin bindings.
- Plugin observations by Plugin and Gateway Node.

### Phase 4 — Release lifecycle
- Snapshot preview/create/list/detail/export/compare.
- Publication create/execute/progress/history/detail.
- Current Publication distinction and rollback workflow.
- Gateway convergence view.

### Phase 5 — Operations and administration
- Delivery metrics.
- Audit.
- Users, Roles and permissions.
- Licenses and System Settings.

This is an implementation order, not a promise that every module is equally mature or that the first release must include all phases. Each phase should be completed against its API contracts before the next one is broadened.

## 13. Quality requirements

- Strict TypeScript; no broad `any` escape hatches for API payloads.
- Components should have one clear responsibility.
- Feature-specific API hooks and query keys should live with the feature.
- API resource functions must be independently testable.
- Test error normalization, Environment header behavior, query-key isolation, permission states and mutation invalidation.
- Test Route draft serialization and server field-error mapping.
- Test Plugin ETag/If-Match and Settings revision conflicts.
- Test that stale/unknown observations are not rendered as healthy.
- Test that Current Publication is not inferred from latest timestamp or version.
- Test that no unsupported traffic metrics or package installation actions appear.
- Test keyboard interaction, focus visibility and reduced motion.
- Keep the old Dashboard build/test workflow independent.

Browser execution and local test execution are implementation/verification tasks; they are not prerequisites for writing this architecture document.

## 14. Known gaps and explicit non-goals

The following are not established by the audited API surface and must not be invented in the UI:

1. Environment list/create/update/delete API.
2. Public Plugin marketplace or third-party repository discovery. The current Control Plane API does support importing signed `.nupkg` files into immutable package storage and listing stored package versions. Import is not Gateway installation, Plugin registration, activation, deployment or upgrade; those lifecycle states must remain distinct in the UI.
3. Schema-driven Plugin configuration form unless the catalog response exposes a usable schema contract.
4. Request traffic metrics such as requests per second, latency percentiles and HTTP request error rate.
5. Per-Gateway desired Plugin Activation/configuration or per-Gateway Publication target selection.
6. A general-purpose persistent Draft document API for unsaved frontend forms.
7. A browser-safe refresh-token storage strategy; deployment/JWT authority and token security must be resolved.
8. A fully verified endpoint-to-permission matrix for every administration action.
10. Any new backend contract required solely to preserve a legacy Dashboard interaction.

When the UI needs a missing capability, record it as an explicit backend/product dependency. Do not simulate it with fake data or a local-only action that looks persisted.

## 15. Baseline source map

The audit used the following repository areas on `develop`:

### Approved architecture and planning
- `documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-EN.md`
- `documents/plugins/BitWrite-Plugin-Ecosystem-Backlog.md`
- `documents/plugins/implementation-designs/PE-06.01-Implementation-Plan.md`
- `documents/plugins/implementation-designs/PE-06.02-Implementation-Plan.md`

### API controllers and DTOs
- `src/BitWrite.OcelotConsole.Api/Controllers/`
- `src/BitWrite.OcelotConsole.Api/DTOs/`
- `src/BitWrite.OcelotConsole.Api/Middleware/RequestEnvironmentContext.cs`
- `src/BitWrite.OcelotConsole.Api/Middleware/EnvironmentContextRegistration.cs`
- `src/BitWrite.OcelotConsole.Api/Program.cs`

### Legacy frontend inspected as implementation reference only
- `dashboard/bitwrite-ocelot-ui-0/package.json`
- `dashboard/bitwrite-ocelot-ui-0/src/api/`
- `dashboard/bitwrite-ocelot-ui-0/src/navigation.ts`
- `dashboard/bitwrite-ocelot-ui-0/src/route-table.ts`
- `dashboard/bitwrite-ocelot-ui-0/src/features/overview/`
- `dashboard/bitwrite-ocelot-ui-0/src/features/routes-wizard/`
- `dashboard/bitwrite-ocelot-ui-0/src/components/`

### User-provided UI reference
- `Dashboard.dc.html` — overall Dashboard visual language.
- `CreateRoute.dc.html` — Route editor interaction and lifecycle reference.

---

**Implementation rule:** Build the new Dashboard from these contracts and decisions. If a backend behavior is unclear, inspect its controller, DTO, handler and tests before designing the interaction. Do not preserve a legacy UI behavior merely because it exists in the old frontend.


## 12. Foundation implementation status

The frontend foundation and Environment selection slice are implemented in the new application:

- `src/api/client.ts`: one JSON-aware HTTP boundary, base URL handling, optional Environment header, abort-signal support, empty/non-JSON response handling and normalized failures. Environment-scoped calls set `environmentScoped: true`; the client reads the active selection and adds `X-Environment`.
- `src/api/errors.ts`: shared API error type with HTTP status, backend code, correlation ID, field errors and retryability.
- `src/api/query-keys.ts`: stable Environment-scoped query-key helpers. Environment is part of every key produced by this factory.
- `src/app/environment-storage.ts`: the fixed UI list (Development, Production, Staging, Uat, Test), validated localStorage persistence and the `bitwrite.activeEnvironment` key.
- `src/app/environment-context.tsx`: application Environment state restored from localStorage. Environment changes remove cached data belonging to the previous Environment.
- `src/features/settings/SettingsPage.tsx`: the single Environment selection UI. The global header does not contain an Environment selector.
- `src/app/providers.tsx`: shared TanStack Query client and provider composition.
- `src/main.tsx`: application providers are mounted once at the root.

The API client deliberately does not persist or refresh tokens. Authentication remains gated on a reviewed browser token-storage/session design. Protected API resources should be added only after that decision; this foundation does not claim that authentication is complete.

Environment-scoped requests must opt into Environment scoping. The shared client rejects a scoped request when no Environment is selected rather than sending an ambiguous request. The Gateway inventory page directs the operator to Settings when the selection is missing. No Environment is selected automatically.

This slice connects the Gateway inventory API to the selected Environment and does not introduce sample operational data.
