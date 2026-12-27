# BitWrite Ocelot Console — Design System

**Status:** Initial design foundation for the new Dashboard  
**Baseline:** `develop` at `e5fc35b4b81725faf118870666ae001b124e64e0` (2026-12-23)  
**Product area:** `dashboard/bitwrite-ocelot-ui`  
**Companion:** [FRONTEND-ARCHITECTURE.md](./FRONTEND-ARCHITECTURE.md)

---

## 1. Purpose

This document defines the visual and interaction language for the new BitWrite Ocelot Console Dashboard. It is a product UI system for an infrastructure Control Plane, not a generic SaaS admin template.

The UI must make three things immediately understandable:

1. **Desired configuration** — what the Control Plane currently stores for the selected Environment.
2. **Published desired state** — which immutable Snapshot/Publication is selected as the Environment's CurrentVersion.
3. **Observed Gateway state** — what each Gateway Node has actually reported about activation, synchronization, Plugin inventory and health.

These dimensions must remain visually distinct. A saved Draft is not live Gateway configuration. A successful Environment Publication does not prove that every Node has already activated it. A missing or stale observation is Unknown/Stale, not a fabricated healthy or unhealthy state.

## 2. Reference material and design decisions

### 2.1 Primary Dashboard reference

The supplied Dashboard HTML is the primary reference for the overall visual language:

- Light, calm, high-clarity workspace over a very pale blue canvas.
- A subtle, evenly spaced square grid (fine horizontal and vertical lines) across the content workspace, visible behind page content but subdued enough not to compete with cards.
- White surfaces with restrained pale-blue secondary surfaces.
- Fine borders, subtle elevation and carefully controlled corner radii.
- Clear typography and compact technical metadata.
- A persistent, categorized sidebar and a strong page header.
- Information-dense operational cards and tables without visual clutter.
- Restrained status colors and small, purposeful motion.
- Inter for interface typography and JetBrains Mono for identifiers, versions and code.

The new UI should preserve the reference's character, not reproduce its markup or copy its exact page layout. The visual system should be consistent across the Overview, list/detail pages, complex editors and operational workflows.

### 2.2 Create Route reference

The supplied Create Route page is a complementary interaction reference, not a second global shell. Its useful patterns are:

- A numbered, step-based editor with clear ownership of each step.
- Service selection separated from Upstream and Downstream routing details.
- A focused Plugin configuration area.
- Inline JSON editing with an explicit validity state.
- A readable Ocelot configuration preview.
- A clear save-as-Draft action.
- A lifecycle explanation connecting Draft, Validation, Snapshot, Publication and Runtime.

Adapt the reference to the real API and current Plugin architecture. In particular:

- Use **registered ServiceRoute Plugins** as the Control Plane selection source. Registration is not package installation.
- Do not display a public Plugin marketplace or imply that importing a package installs it on a Gateway. The Control Plane supports importing a signed `.nupkg` into immutable package storage. Import verifies publisher trust and package integrity; it does not register or activate the Plugin, nor does it change Gateway state. Keep package storage, Control Plane registration, Environment activation, and Gateway-reported package/Runtime observations visibly distinct.
- Show Gateway Runtime package/health observations only when the observation API reports them, with freshness and Unknown states.
- A Route Plugin configuration fully replaces the Service-level configuration for that Plugin. It is not a field-level merge.
- Route Activation and Route Plugin configuration are independent settings.
- Do not present a local preview as if it were the server-generated canonical Snapshot artifact.

### 2.3 Decision labels

Throughout this document:

- **Reference observation** means a characteristic visible in the supplied HTML reference.
- **Product constraint** means a behavior required by the current backend or approved Plugin architecture.
- **Design decision** means a proposed UI convention for the new frontend.

## 3. Brand and visual principles

1. **Clarity before decoration.** Every color, line, icon, animation and card must communicate hierarchy, state or action.
2. **Quiet confidence.** The product should feel precise, stable and technically credible.
3. **Operational honesty.** Never make unknown, stale, inferred or unmeasured data look authoritative.
4. **Progressive disclosure.** Keep common tasks simple; reveal advanced Ocelot and Plugin settings when needed.
5. **Consistent density.** Use a compact but breathable layout appropriate for engineers and operators.
6. **Action proximity.** Put the primary action near the content it changes and keep destructive actions visually separate.
7. **Accessible by default.** Keyboard operation, semantic structure, focus visibility and sufficient contrast are mandatory.
8. **Responsive, not merely shrinkable.** On narrow screens, reorganize complex layouts rather than compressing desktop tables and editors.

## 4. Color system

The palette below is a proposed starting token set inspired by the light-blue/white reference. It is not claimed to be an exact extraction of the HTML source. Validate contrast when implementing components.

### 4.1 Light theme

The application canvas is pale blue rather than neutral white. The workspace uses a fine square grid texture made from low-contrast horizontal and vertical one-pixel lines. The grid is intentionally concentrated in the top portion of the workspace: it begins fading immediately, becomes very faint by roughly 15% of the workspace height, and is fully transparent by roughly 22%. In the Create Route reference, the grid should already be imperceptible around the Upstream card and must not remain visible through the lower form sections. Apply this short vertical fade to the grid layer only, never to content, cards or controls. Implement the fade on the grid layer itself (for example with a vertical CSS mask), never on the content, cards or controls. The grid belongs to the workspace background, not to cards or form controls; cards remain clean white surfaces. Keep the top bar opaque enough to read clearly above the grid. The sidebar is a deep navy surface, distinct from the lighter blue workspace.

| Token | Value | Intended use |
|---|---|---|
| `--canvas` | `#F4F7FC` | Pale blue workspace canvas |
| `--surface` | `#FFFFFF` | Cards, panels, menus and editor surfaces |
| `--surface-subtle` | `#EEF3FF` | Blue-tinted section and selected surfaces |
| `--surface-hover` | `#EAF0FF` | Hovered rows and controls |
| `--text-primary` | `#101D38` | Main headings and body text |
| `--text-secondary` | `#4A5A75` | Supporting copy and metadata |
| `--text-muted` | `#71809B` | Timestamps, hints and tertiary labels |
| `--border` | `#DCE5F5` | Default separators and component borders |
| `--border-strong` | `#C5D3EC` | Emphasized boundaries |
| `--accent` | `#2563EB` | Cobalt primary actions, links and selected navigation |
| `--accent-hover` | `#1D4ED8` | Hovered primary actions |
| `--accent-soft` | `#E3ECFF` | Selected/active background |
| `--focus-ring` | `#3B82F6` | Keyboard focus indicator |



### 4.1.1 Create Route visual language — adopted refinements

The Create Route reference uses a more expressive palette than the initial Dashboard foundation. Adopt these characteristics across the shared UI rather than limiting them to the Route editor:

- Use **cobalt blue** as the unmistakable primary action and selection color, with a restrained blue gradient for primary actions only.
- Give cards and major form sections stronger edge definition, a subtle blue-tinted elevation, and clean white content surfaces.
- Use pale blue section headers and icon tiles to make groups recognizable without filling entire cards with saturated color.
- Use distinct supporting accents where meaning benefits: violet for Plugin-related concepts, teal for runtime/observation concepts, and amber for attention or pending states. Semantic status colors remain governed by §4.2.
- Make selected controls, active navigation, focus rings, and hover states visibly different from their resting state.
- Preserve the workspace grid and short top fade. The grid must never show through white cards or lower form content.
- Do not turn every component into a gradient. Saturated color belongs to primary actions, selected states, small icon tiles and meaningful status indicators; body text and large surfaces remain calm and readable.

The revised visual system is a deliberate move away from the initial overly-neutral treatment while retaining the reference's technical clarity and operational restraint.

### 4.2 Semantic status colors

| Semantic token | Foreground | Soft background | Meaning |
|---|---|---|---|
| `--status-success` | `#18794E` | `#E8F5EE` | Explicitly successful/healthy/applied |
| `--status-warning` | `#98620B` | `#FFF5DF` | Attention needed, delayed or partial |
| `--status-danger` | `#B42332` | `#FDECEE` | Explicit failure or destructive risk |
| `--status-info` | `#236B9A` | `#E8F3FA` | Informational, pending or in progress |
| `--status-neutral` | `#5B6E7D` | `#EEF2F5` | Disabled, not applicable or no assertion |
| `--status-unknown` | `#667788` | `#F0F3F6` | Missing, stale or unavailable evidence |

Rules:

- Never encode a status by color alone. Pair it with a label and, where useful, an icon.
- Do not use green for a merely saved Draft or a registered Plugin.
- Do not label a Gateway healthy unless the relevant Runtime observation explicitly supports it.
- Unknown and Stale must remain visible as their own states.
- Use red sparingly; it is reserved for explicit failures and destructive actions.

### 4.3 Dark theme

Dark theme is a later enhancement, not a prerequisite for the first implementation. If implemented, it must use a separately reviewed token map. Do not invert the light palette mechanically or let theme work delay the first complete light UI.

## 5. Typography

| Role | Typeface | Guidance |
|---|---|---|
| Interface and headings | Inter | Neutral, readable, crisp at compact sizes |
| Technical values and code | JetBrains Mono | Plugin IDs, Gateway IDs, route keys, versions, hashes, JSON and timestamps where alignment matters |

Recommended implementation:

- Prefer locally bundled/self-hosted font assets so the UI does not depend on third-party font requests at runtime.
- Use a system sans-serif fallback and a standard monospace fallback.
- Use tabular numerals for counts, ports, versions, percentages and timestamps.
- Use monospace selectively. Do not render ordinary prose in a code font.
- Keep labels short and sentence case; avoid all-caps labels except tiny metadata where the reference uses them intentionally.

Suggested scale:

| Token | Size | Weight | Use |
|---|---:|---:|---|
| Page title | 26–30 px | 600 | One primary heading per page |
| Section title | 17–20 px | 600 | Main content sections |
| Card title | 14–16 px | 600 | Card and panel headings |
| Body | 14 px | 400 | Default interface copy |
| Supporting | 12–13 px | 400–500 | Hints, metadata and table secondary lines |
| Technical | 12–13 px | 400–500 | IDs, keys, versions and code |

Avoid oversized marketing-style headings. The Dashboard is a working tool.

## 6. Spacing, shape and elevation

Use a 4 px base spacing rhythm:

| Token | Value | Use |
|---|---:|---|
| `space-1` | 4 px | Icon/text alignment |
| `space-2` | 8 px | Tight control groups |
| `space-3` | 12 px | Compact component padding |
| `space-4` | 16 px | Standard component gap |
| `space-5` | 20 px | Small section separation |
| `space-6` | 24 px | Card padding and section gaps |
| `space-8` | 32 px | Major page separation |
| `space-10` | 40 px | Large workspace gaps |
| `space-12` | 48 px | Rare major grouping |

Shape and elevation:

- Inputs and compact buttons: 7–9 px radius.
- Cards and panels: 10–12 px radius.
- Large dialogs and drawers: 12–16 px radius.
- Prefer 1 px borders to shadows for structure.
- Use a very soft shadow only for floating surfaces, popovers, menus and drawers.
- Avoid nested cards inside cards unless the inner region has a clearly different responsibility.

## 7. Application shell

### 7.1 Desktop layout

- Fixed or sticky **deep-navy** left sidebar, approximately 248–264 px wide. The content workspace remains pale blue with a subtle square grid texture.
- Main workspace uses the remaining width and can scroll independently.
- Top header spans the workspace and contains page context and global actions. Environment selection lives in Settings.
- Main content maximum width should be generous enough for operational tables and split editors; avoid constraining the whole application to a narrow marketing-site column.
- Keep a consistent page gutter of approximately 28–36 px on large screens.

### 7.2 Sidebar

Use grouped, collapsible navigation with concise labels and restrained icons. Recommended groups:

1. **Workspace:** Overview.
2. **Gateway Management:** Gateways.
3. **Traffic Configuration:** Services, Routes, Global Ocelot Configuration.
4. **Plugin Ecosystem:** Plugin Catalog, Registrations, Gateway Settings, Runtime Observations.
5. **Release Management:** Snapshots, Publications.
6. **Operations:** Runtime, Delivery Metrics, Audit Log.
7. **Administration:** Users, Roles, Licenses, System Settings.

This is a navigation proposal, not permission to build unsupported pages. The final route inventory must be reconciled with the API matrix in FRONTEND-ARCHITECTURE.md. Do not create Environment CRUD: the current backend has an Environment request context, not an Environment management resource.

**The sidebar surface is deep navy**, as shown in the supplied Create Route reference. Keep the main workspace pale blue with the fine square grid visible in that reference; do not make the entire application dark. Sidebar navigation uses muted blue-gray labels and icons, a restrained lighter-blue hover surface, and a distinct medium-blue active surface with a narrow pale-blue accent indicator. Maintain readable high-contrast text and visible keyboard focus. Do not use large saturated blocks or oversized icon tiles.

### 7.3 Header

The header should provide:

- Breadcrumb or current page context.
- Environment selection is managed from the Settings page, not the global header.
- Optional global search/command launcher only after its search scope is real.
- User/account menu and session actions.
- Contextual page actions may appear in the page header rather than being duplicated globally.

The selected Environment must be unmistakable. If no Environment is selected, show a blocking selection state for Environment-scoped screens; never silently display data from a guessed default.

### 7.4 Responsive behavior

- At tablet widths, collapse the sidebar into a drawer; Environment selection remains available from Settings.
- At mobile widths, use a compact top bar and a navigation drawer.
- Replace multi-column data tables with horizontally scrollable tables or purpose-built stacked rows; do not hide critical columns silently.
- Stack Route editor and JSON preview vertically on narrow screens.
- Keep primary and destructive actions reachable without horizontal scrolling.

## 8. Core components

### 8.1 Page header

One H1 per page, optional concise description, breadcrumbs where hierarchy matters, and a single visually dominant primary action. Secondary actions should be quieter.

### 8.2 Cards and metric tiles

Cards should have a clear title, one main value or insight, and a concise explanation. Do not fill the Overview with identical KPI tiles. Mix summary metrics with operational context, recent activity and attention-required lists.

A metric is allowed only if its source endpoint actually measures it. There is no request throughput, request latency or request error-rate telemetry in the current backend.

### 8.3 Tables

- Clear column labels, predictable alignment and compact rows.
- Server-side pagination for paged endpoints.
- Search/filter controls only where the API supports them.
- Use monospace for IDs and technical keys, not every cell.
- Show loading, empty, error and stale states in the table region.
- Row actions should be discoverable but not compete with the row's primary identity.
- Preserve unknown values as “Unknown” or “Not reported”; do not replace them with zero, false or invented placeholders.

### 8.4 Status badges

Use small, low-emphasis badges with text labels. A badge should communicate a meaningful state, not decorate every metadata field. Distinguish at least:

- Draft / Saved
- Valid / Invalid / Warning
- Snapshot created / Archived
- Publication pending / executing / succeeded / failed / cancelled
- Gateway reported status
- Runtime inventory Fresh / Stale / Not reported
- Plugin registration / catalog availability
- Plugin package presence / compatibility / initialization / health / active observation

These are separate dimensions. Do not collapse them into one universal Plugin or Gateway status.

### 8.5 Forms and editors

- Label every field; include units and valid ranges where relevant.
- Put validation feedback beside the owning field and preserve server field paths.
- Separate common settings from advanced settings.
- For JSON, provide syntax highlighting, formatting, copy, validation and a readable empty state.
- Never silently drop a field that the API does not accept.
- For destructive or irreversible actions, explain the consequence before confirmation.

### 8.6 Wizard and step rail

Use a numbered step rail for multi-stage configuration such as Create Route. Each step has:

- A clear title and one-sentence purpose.
- A visible current/completed/blocked state.
- Step-local validation.
- Back/Continue actions.
- Server validation errors mapped to the step owning the API field.

Do not force a wizard for simple edits that can be handled in a focused form.

### 8.7 JSON preview

Use a split layout on wide screens:

- Left: form/editor.
- Right: sticky preview panel with a clear source label.
- Show syntax-highlighted JSON with line numbers, copy and expand controls.
- Distinguish “Local draft projection”, “Saved Route preview” and “Snapshot preview” explicitly.
- Only a response from the Snapshot preview endpoint may be described as the canonical whole-Environment Snapshot preview.
- Route preview endpoint is for a saved Route; draft Route validation is a separate endpoint.

### 8.8 Timeline and lifecycle

A compact lifecycle rail may explain:

**Draft → Validation → Snapshot → Publication → Runtime**

This is an explanatory model, not a claim that one API call automatically performs all stages. Show the current stage only when supported by backend evidence. Explain that Gateway Nodes execute published Snapshot state, never unsaved Drafts.

### 8.9 Dialogs, drawers and notifications

- Use dialogs for short decisions and destructive confirmation.
- Use drawers for contextual detail or focused editing that should preserve list context.
- Use toasts for brief success/failure acknowledgement, not for important validation details.
- Keep correlation IDs and actionable error detail visible in the page when a request fails.

## 9. Product-specific interaction patterns

### 9.1 Environment context

Environment is a request context, not a selectable Gateway Node. The selected Environment scopes routes, services, Global Ocelot Configuration, Plugin settings, Snapshots and Publications.

The backend requires the X-Environment request header for Environment-scoped work and does not currently expose an Environment-list endpoint. Therefore:

- The current product decision defines a fixed UI list: Development, Production, Staging, Uat and Test. These are UI configuration values, not data returned by the backend.
- Do not add an Environment-list API or Environment CRUD for this selection.
- Do not infer the Environment from ASPNETCORE_ENVIRONMENT.
- Persist the selection in browser localStorage and restore it after refresh.
- Keep Environment in query-cache keys so switching context cannot show cached data from the previous Environment.
- Clear Environment-scoped queries immediately on a switch.
- Do not silently fall back to a default if selection is missing.

### 9.2 Create Route

Recommended steps:

1. **Service:** select the existing Service that owns the Route.
2. **Upstream:** Route key, path template, HTTP method(s), host and matching behavior supported by the request DTO.
3. **Downstream:** target host/port/scheme/path and optional transport settings supported by the API.
4. **Route behavior:** authentication, authorization, rate limiting, QoS, cache, load balancing, transformations and advanced HTTP options supported by the actual DTO.
5. **Plugins:** registered ServiceRoute Plugins, binding requirement, Activation and Route configuration.
6. **Review:** field errors/warnings, draft summary and preview with an explicit source label.

The step grouping may be refined during implementation, but every input must map to a real API field or be clearly marked as a local-only convenience. The actual request DTO is the contract.

For a Route Plugin override, show a clear note: **This Route configuration replaces the Service configuration for this Plugin; it is not merged with it.** Activation and configuration must be edited independently.

### 9.3 Plugin experience

The UI must make the following separate:

- Catalog discovery: Manifest metadata and discovery state.
- Registration: Control Plane management record.
- Desired Activation/configuration: Environment-wide Gateway settings or Service/Route bindings.
- Gateway observations: package presence, Runtime registration, initialization, compatibility, health and active state reported per Gateway Node.

Do not call registration “Install”. Do not show a package download/deployment action. Do not expose a Plugin-wide Enabled switch.

### 9.4 Gateway and Runtime experience

A Gateway record identifies one provisioned Gateway Node. It is not a separate desired configuration target. All Nodes in one Environment converge to the same Environment Publication and Plugin configuration.

Show management record, reported status, heartbeat/freshness, current and target Snapshot version, last synchronization/application, and Plugin inventory as separate sections. A stale Node must not be presented as healthy because its last stored status says Active.

### 9.5 Snapshot and Publication experience

- Snapshot is immutable; show version, hash, validation results, route/service counts and Plugin versions.
- Publication is Environment-wide; do not offer a target Gateway selection workflow.
- Distinguish Latest Publication from CurrentVersion/Current Publication. Rollback may make an older Publication current.
- Show per-Node progress as activation observations, not as the definition of Publication success.
- A successful Publication can coexist with an offline or stale Node that has not yet converged.

## 10. Data-state language

Every data-driven page must have intentional states:

- **Initial loading:** skeletons shaped like the final content.
- **Refreshing:** preserve current data and show a subtle refresh indicator.
- **Empty:** explain why the collection is empty and provide a relevant action only if the user can actually perform one.
- **Error:** concise message, retry when safe, and correlation ID when supplied.
- **Forbidden:** explain that the current account cannot perform the operation.
- **Unknown:** evidence is absent; do not infer a value.
- **Stale:** show last accepted/report time and freshness warning.
- **Partial:** explain which part of the response is incomplete.
- **Not applicable:** distinct from false, zero or missing.

Avoid fake sample metrics in production UI. If prototype fixtures are used during development, mark them as fixtures and keep them behind a development-only data adapter.

## 11. Interaction, accessibility and motion

- All actions must work by keyboard.
- Focus indicators must be visible against both surface and accent backgrounds.
- Use semantic landmarks, accessible names and correct heading order.
- Use accessible labels for icon-only buttons and status indicators.
- Maintain WCAG AA contrast for normal text and meaningful controls.
- Support reduced-motion preferences.
- Motion should be brief and functional: drawer transitions, disclosure, loading and publication progress.
- Avoid parallax, ambient animation, animated gradients and decorative motion.
- Never use motion or color as the only indication of progress or state.

## 12. Design-system implementation checklist

- [ ] Define light-theme tokens centrally as CSS variables.
- [ ] Bundle Inter and JetBrains Mono locally or provide approved local font assets.
- [x] Build the shell and sidebar; Environment selection is provided by the Settings page.
- [ ] Establish typography, spacing, border, radius and elevation primitives.
- [ ] Build button, input, select, checkbox, tabs, dialog, drawer, tooltip and badge primitives.
- [ ] Build shared data-table, empty, loading, error, forbidden and stale states.
- [ ] Build JSON viewer/editor and field-level validation components.
- [ ] Build lifecycle rail and per-Gateway progress primitives.
- [ ] Verify keyboard behavior, reduced motion and contrast.
- [ ] Keep the legacy Dashboard visually and technically separate.

## 13. Explicit non-goals

This design system does not authorize:

- A Plugin marketplace or package repository UI.
- Package installation, upload, deployment or upgrade workflows.
- Environment creation/deletion/management screens.
- Per-Gateway desired Plugin configuration or independent Publication targets.
- Request-traffic analytics, latency charts or request error-rate charts without backend telemetry.
- A generic “Capabilities” product concept.
- A visual editor that emits configuration fields the backend does not accept.
- Rewriting or modifying the legacy Dashboard project.

