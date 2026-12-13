# BitWrite Ocelot Console

> **An extensible Control Plane for Ocelot API Gateway.**
>
> Design, validate, snapshot, publish, and operate Gateway configuration and trusted Runtime Plugins through one environment-aware control plane.

[![CI](https://github.com/bitwrite-dev/BitWrite-Ocelot-Console/actions/workflows/ci-cd.yml/badge.svg)](https://github.com/bitwrite-dev/BitWrite-Ocelot-Console/actions/workflows/ci-cd.yml)
[![.NET](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![Ocelot](https://img.shields.io/badge/Ocelot-20.0.0-0A7EA4)](https://github.com/ThreeMammals/Ocelot)
[![React](https://img.shields.io/badge/React-19-149ECA)](https://react.dev/)
[![License](https://img.shields.io/badge/License-Apache--2.0-blue.svg)](LICENSE)

**Project status: Under active development.** The repository contains an evolving implementation of the Control Plane, Gateway Runtime, Plugin SDK foundations, and release lifecycle. Architecture and implementation status are documented separately; this README describes the current product direction and repository structure, not a stable-production release commitment.

---

## Table of contents

- [1. Introduction](#1-introduction)
- [2. Vision and goals](#2-vision-and-goals)
- [3. Product boundaries](#3-product-boundaries)
- [4. System architecture](#4-system-architecture)
  - [4.1 Control Plane and Gateway Data Plane](#41-control-plane-and-gateway-data-plane)
  - [4.2 Backend architecture](#42-backend-architecture)
  - [4.3 Repository components](#43-repository-components)
- [5. Core domain concepts](#5-core-domain-concepts)
- [6. Configuration and release lifecycle](#6-configuration-and-release-lifecycle)
  - [6.1 Draft to Snapshot](#61-draft-to-snapshot)
  - [6.2 Environment-wide Publication](#62-environment-wide-publication)
  - [6.3 Gateway reconciliation and activation](#63-gateway-reconciliation-and-activation)
  - [6.4 Rollback](#64-rollback)
- [7. Plugin Ecosystem](#7-plugin-ecosystem)
  - [7.1 Plugin package model](#71-plugin-package-model)
  - [7.2 Plugin groups and activation scopes](#72-plugin-groups-and-activation-scopes)
  - [7.3 Configuration and execution plans](#73-configuration-and-execution-plans)
  - [7.4 Plugin installation, activation, and removal](#74-plugin-installation-activation-and-removal)
- [8. Gateway Runtime and request processing](#8-gateway-runtime-and-request-processing)
- [9. Architectural guarantees](#9-architectural-guarantees)
- [10. Technology stack](#10-technology-stack)
- [11. Repository layout](#11-repository-layout)
- [12. Getting started](#12-getting-started)
- [13. Build, test, and quality checks](#13-build-test-and-quality-checks)
- [14. Documentation and project references](#14-documentation-and-project-references)
- [15. Development principles and contribution workflow](#15-development-principles-and-contribution-workflow)
- [16. Roadmap and release readiness](#16-roadmap-and-release-readiness)
- [17. License](#17-license)

---

## 1. Introduction

Ocelot is a .NET API Gateway that uses configuration to describe routes, downstream services, authentication, rate limiting, quality-of-service behavior, and other Gateway concerns. As a system grows, managing that configuration across environments and multiple Gateway instances becomes an operational and governance challenge.

BitWrite Ocelot Console addresses that challenge by providing a dedicated **Control Plane** for the Ocelot Gateway ecosystem. It gives operators a central place to manage desired configuration, validate changes, create immutable Snapshots, publish Releases to Environments, observe Gateway activation, and restore a previously published state.

The platform also introduces a **Plugin Ecosystem**. Plugins extend the Gateway with independently packaged Runtime behavior and configuration contributions. The Control Plane manages Plugin identity, package versions, activation, configuration, and publication. Gateway Nodes retrieve and execute only the exact Plugin packages and configuration selected by a published Snapshot.

The central separation is:

- The **Control Plane** owns desired state and release orchestration.
- A **Snapshot** captures an immutable, validated version of that desired state.
- A **Publication** registers one immutable Release for an Environment.
- The **Gateway Runtime** applies that Release and serves requests.
- **Redis** provides the shared coordination and persistence mechanisms used by the current implementation.

A Gateway Node never treats an editable Draft as live configuration. It converges on the exact Publication selected for its Environment.

## 2. Vision and goals

### Product vision

Make Ocelot Gateway configuration and Runtime extension a controlled, reproducible, observable lifecycle rather than a collection of manually edited files and independently managed servers.

### Primary goals

1. **Centralized configuration management** — manage Routes, Services, Gateway settings, and Plugin configuration from a consistent Control Plane.
2. **Validation before publication** — detect invalid configuration, incompatible Plugin packages, and inconsistent release artifacts before they become a desired Gateway Release.
3. **Immutable release artifacts** — preserve the exact Ocelot configuration and Plugin execution metadata required to reproduce a published state.
4. **Environment isolation** — maintain an independent desired Publication for each Environment.
5. **Fleet-wide convergence** — ensure every Gateway Node in an Environment eventually applies the Environment's authoritative CurrentVersion.
6. **Extensible Runtime** — allow trusted, independently packaged Plugins to extend Gateway behavior without rebuilding the Gateway Host for every Plugin installation or update.
7. **Operational safety** — apply a Release atomically from the perspective of request processing and retain the Last Known-Good state when activation fails.
8. **Traceability** — make configuration changes, Snapshots, Publications, activation outcomes, and rollback operations diagnosable.
9. **Automation** — expose backend operations through an HTTP API and a .NET SDK so that deployment pipelines and external tools can use the same lifecycle.

### What success looks like

An operator can understand what is configured, what has been published to an Environment, which exact Publication each Gateway Node is expected to run, which Plugin packages and configuration are part of that Release, and whether each Node has activated it successfully.

## 3. Product boundaries

BitWrite Ocelot Console is a purpose-built management and Runtime platform for **Ocelot API Gateway**. It is not a generic control plane for unrelated Gateway products.

| Responsibility | Owned by |
| --- | --- |
| Desired Routes, Services, Gateway settings, and Plugin configuration | Control Plane |
| Configuration resolution and validation | Control Plane domain/application services |
| Immutable Snapshot and Plugin Lock creation | Control Plane |
| Publication identity and Environment CurrentVersion | Control Plane persistence and publication workflow |
| Plugin package storage and distribution | Plugin Repository / configured package source |
| Package verification, loading, initialization, and execution | Gateway Runtime |
| Ocelot request routing and Gateway pipeline | Ocelot running inside each Gateway Node |
| Applying the selected Environment Release | Each Gateway Node, through the shared activation flow |

The following are explicit architectural boundaries:

- The standard generated `ocelot.json` remains valid Ocelot configuration. BitWrite-specific Plugin metadata and Runtime configuration are stored in separate Snapshot artifacts.
- Plugin code executes **in-process** in the Gateway and is treated as trusted code. The platform does not claim that a Plugin is sandboxed.
- A Sidecar or Agent process is not the Plugin execution model.
- Installing a Plugin package does not activate it.
- A Gateway Node's local inventory is useful operational information, but it does not replace the published Plugin Execution Plan or act as a Publication preflight requirement.
- Plugin Runtime activation is distinct from Snapshot/Publication release activation.

## 4. System architecture

### 4.1 Control Plane and Gateway Data Plane

The platform separates management traffic from application request traffic.

```mermaid
flowchart TB
    subgraph Clients["Management clients"]
        Dashboard["React Dashboard"]
        SDK[".NET SDK / Automation"]
        Operator["Platform Operator"]
    end

    subgraph CP["BitWrite Control Plane"]
        API["ASP.NET Core API"]
        App["Application Use Cases"]
        Domain["Domain Model and Validation"]
        Store[("Redis-backed Persistence")]
        API --> App
        App --> Domain
        App <--> Store
    end

    subgraph EnvA["Environment: Production"]
        G1["Gateway Node A"]
        G2["Gateway Node B"]
        G3["Gateway Node C"]
    end

    subgraph EnvB["Environment: Staging"]
        G4["Gateway Node"]
    end

    Repo[("Plugin Package Repository")]
    Dashboard --> API
    SDK --> API
    Operator --> Dashboard
    G1 <--> Store
    G2 <--> Store
    G3 <--> Store
    G4 <--> Store
    G1 <--> Repo
    G2 <--> Repo
    G3 <--> Repo
    G4 <--> Repo

    classDef control fill:#1f6feb,color:#fff,stroke:#1f6feb
    classDef storage fill:#b7791f,color:#fff,stroke:#b7791f
    classDef gateway fill:#238636,color:#fff,stroke:#238636
    class API,App,Domain control
    class Store,Repo storage
    class G1,G2,G3,G4 gateway
```

**Management path:** Dashboard or SDK clients call the Control Plane API. Application use cases validate and persist desired state, create Snapshots, and register Publications.

**Runtime path:** Gateway Nodes serve application requests through Ocelot. They independently retrieve the Publication selected by their Environment's CurrentVersion, verify its artifacts, and activate it. Management requests are not in the application request path.

**Coordination path:** Redis is used by the current implementation for shared state and Gateway coordination, including publication/reconciliation signaling and activation-result processing. Notifications are wake-up signals; the authoritative desired state is the Environment's CurrentVersion, not the contents or order of notifications.

### 4.2 Backend architecture

The backend follows a layered, domain-oriented structure. Dependencies point inward toward the Domain; infrastructure and delivery mechanisms implement application-facing contracts.

```mermaid
flowchart TB
    Dashboard["Dashboard"]
    SDK[".NET SDK"]
    API["Api<br/>HTTP endpoints and contracts"]
    App["Application<br/>Use cases and orchestration"]
    Domain["Domain<br/>Business rules and invariants"]
    Infra["Infrastructure<br/>Redis and external adapters"]
    Runtime["Runtime<br/>Control Plane runtime services"]
    GatewayAbs["Gateway.Abstractions<br/>Gateway-facing contracts"]
    GatewayOcelot["Gateway.Ocelot<br/>Ocelot 20 integration"]
    PluginAbs["Plugin.Abstractions<br/>Plugin developer contracts"]
    PluginConfig["Plugin.Configuration<br/>Configuration contracts"]
    Node["Gateway Node Host"]

    Dashboard --> API
    SDK --> API
    API --> App
    App --> Domain
    Infra --> App
    Runtime --> Infra
    Node --> GatewayOcelot
    GatewayOcelot --> GatewayAbs
    Node --> PluginAbs
    Node --> PluginConfig
    GatewayOcelot --> PluginAbs

    classDef core fill:#8250df,color:#fff,stroke:#8250df
    classDef edge fill:#1f6feb,color:#fff,stroke:#1f6feb
    class Domain,App core
    class API,Infra,Runtime,GatewayOcelot,GatewayAbs,PluginAbs,PluginConfig edge
```

- **Domain** contains business concepts, invariants, and rules. It should not depend on HTTP, Redis, or Dashboard implementation details.
- **Application** coordinates use cases and defines the workflows that the API exposes.
- **Infrastructure** implements persistence and external integration concerns.
- **API** is the HTTP boundary; it translates requests into application operations and returns API contracts.
- **Gateway abstractions and integration packages** define the contracts and Ocelot-specific integration used by Gateway Hosts.
- **Plugin abstractions and configuration contracts** provide the public-facing building blocks for Plugin authors.
- **Runtime** contains Runtime-related services used by the Control Plane implementation; it is not the Gateway request-processing process.

### 4.3 Repository components

| Path | Responsibility |
| --- | --- |
| `src/BitWrite.OcelotConsole.Api` | ASP.NET Core API, HTTP endpoints, authentication integration, request/response contracts, and API composition. |
| `src/BitWrite.OcelotConsole.Application` | Application use cases, orchestration, and application-facing contracts. |
| `src/BitWrite.OcelotConsole.Domain` | Domain model, business rules, and invariants. |
| `src/BitWrite.OcelotConsole.Infrastructure` | Redis persistence and infrastructure adapters. |
| `src/BitWrite.OcelotConsole.Runtime` | Control Plane Runtime services and integration support. |
| `src/BitWrite.OcelotConsole.Gateway.Abstractions` | Contracts shared with Gateway integration and Runtime components, including the immutable Plugin Execution Plan contract. |
| `src/BitWrite.OcelotConsole.Gateway.Ocelot` | Integration with the verified Ocelot 20.0.0 API and pipeline. |
| `src/BitWrite.OcelotConsole.Plugin.Abstractions` | Public Plugin SDK abstractions. |
| `src/BitWrite.OcelotConsole.Plugin.Configuration` | Plugin configuration contracts and related support. |
| `src/BitWrite.OcelotConsole.SDK` | .NET client for automating Control Plane operations. |
| `src/BitWrite.OcelotConsole.Migration` | Explicit migration and maintenance tooling. |
| `nodes/ocelot.gateway.node-1` | Gateway Node Host used by the current solution and CI container workflow. |
| `nodes/ocelot.gateway.node-2`, `node-3` | Additional Gateway Node project/fleet locations. |
| `Plugins/` | First-party Plugin implementation projects. |
| `dashboard/` | React operator Dashboard. |
| `samples/` | Third-party Plugin and SDK-oriented sample projects. |
| `tests/` | Unit, architecture, Gateway, API, SDK, and integration test projects. |
| `documents/plugins/` | Canonical Plugin Ecosystem architecture and implementation backlog. |
| `eng/` | Engineering and package validation scripts. |
| `BitWrite.OcelotConsole.slnx` | .NET solution entry point. |

The repository layout evolves as implementation progresses. This table describes the major current areas, not a guarantee that every listed project has reached stable release.

## 5. Core domain concepts

| Concept | Meaning |
| --- | --- |
| **Route** | Defines how an incoming request is matched and routed through Ocelot. |
| **Service** | Represents downstream service configuration that can be referenced by Routes. |
| **Gateway configuration** | Shared Ocelot and Gateway-level settings used to build the standard Ocelot artifact. |
| **Draft** | Mutable desired configuration before it is captured in a Snapshot. |
| **Snapshot** | Immutable, validated description of the desired Gateway Release. |
| **Plugin** | Independently manageable package and primary unit of Plugin installation, activation, configuration, and publication. |
| **Plugin Manifest** | Declares Plugin identity, package metadata, compatibility, configuration, and Runtime requirements/contributions. |
| **Plugin Lock** | Records exact Plugin package versions and content digests required by a Snapshot. |
| **Plugin Execution Plan** | Immutable, validated description of the active Plugins and their effective execution configuration/order. |
| **Environment** | An isolated deployment scope with one authoritative CurrentVersion pointer. |
| **Publication** | The immutable registration of one Snapshot as a Release for one Environment. |
| **CurrentVersion** | The authoritative pointer to the exact Publication selected as the Environment's desired Gateway state. |
| **Latest Publication** | The most recently created Publication in an Environment's history; it is not necessarily CurrentVersion. |
| **Gateway Node** | A running Ocelot process that retrieves, verifies, activates, and serves the selected Release. |
| **Activation result** | A Gateway-reported outcome correlated with the Environment, Snapshot, Publication, and Gateway Node. |

A Snapshot contains the desired runtime artifacts, not every package installed in the ecosystem. Only active Plugins are included. Plugin binaries are stored and distributed separately from Snapshot artifacts.

## 6. Configuration and release lifecycle

The lifecycle separates mutable configuration, immutable release creation, Environment-wide Publication, and per-Node activation.

```mermaid
flowchart TD
    Draft["Draft configuration<br/>Routes · Services · Gateway · Plugins"]
    Validate["Resolve and validate"]
    Snapshot["Create immutable Snapshot<br/>Ocelot artifact + Plugin artifacts + Lock"]
    Publish["Register Publication<br/>for one Environment"]
    Current["Set Environment CurrentVersion<br/>to exact PublicationId"]
    Signal["Notification / startup recovery / periodic reconciliation"]
    Activate["Gateway retrieves and verifies exact artifacts"]
    Gate["Close Request Gate and drain admitted requests"]
    Apply["Apply Ocelot config + exact Plugin Execution Plan"]
    Ack["Acknowledge activation and reopen Gate"]
    Observe["Observe per-Gateway activation results"]

    Draft --> Validate
    Validate -->|valid| Snapshot
    Validate -->|invalid| Draft
    Snapshot --> Publish
    Publish --> Current
    Current --> Signal
    Signal --> Activate
    Activate --> Gate
    Gate --> Apply
    Apply --> Ack
    Ack --> Observe
```

### 6.1 Draft to Snapshot

1. Operators create or update Routes, Services, Gateway settings, and Plugin configuration through the Dashboard or API.
2. The Control Plane resolves the effective configuration and validates its structure, references, Ocelot compatibility, Plugin configuration, package identity, and execution-plan consistency.
3. A valid Snapshot captures the exact desired Release as immutable artifacts.
4. The generated Ocelot document remains standard Ocelot configuration. Plugin-specific Runtime configuration and the Plugin Execution Plan are represented in separate artifacts.
5. The Plugin Lock identifies the exact package version and content digest required by each active Plugin.
6. Snapshot artifacts are hashed and retained as immutable release inputs.

A Snapshot is not a live configuration update. Creating it does not, by itself, change what any Gateway Node serves.

### 6.2 Environment-wide Publication

A Publication registers one immutable Release for one Environment. Publication and Gateway activation are separate operations.

Important identity rules:

- A Snapshot may be published **at most once per Environment**. The pair `(EnvironmentId, SnapshotId)` is permanently unique for publication admission.
- The same or equivalent Snapshot content may be published in a different Environment as a separate Environment-scoped identity.
- A Publication retains its Environment and Snapshot association.
- `CurrentVersion` stores a direct `PublicationId` reference. Snapshot version, Snapshot ID, and Publication ID are distinct identities and must not be substituted for one another.
- A newly created Publication normally becomes both the Latest Publication and CurrentVersion.
- CurrentVersion is authoritative and does not expire. Its retention is independent of historical Snapshot retention.
- Publication completion does not wait for Gateway Nodes to be online or successfully activated.
- Gateway inventory and manually selected Node lists do not define the operational activation scope.

```mermaid
flowchart LR
    subgraph History["Environment Publication history"]
        P1["Publication A<br/>Snapshot A"]
        P2["Publication B<br/>Snapshot B"]
        P3["Publication C<br/>Snapshot C<br/>(Latest)"]
    end
    CV["CurrentVersion<br/>PublicationId"]
    P3 -. "normal publication" .-> CV
    P1 -. "may be selected by rollback" .-> CV
    CV --> Fleet["Every Gateway Node<br/>in the Environment"]
```

The diagram illustrates an important distinction: after a rollback, an older Publication can be CurrentVersion while a newer Publication remains the Latest Publication in history. Gateway reconciliation always follows CurrentVersion.

### 6.3 Gateway reconciliation and activation

Every Gateway Node in an Environment must converge to the exact Publication referenced by that Environment's CurrentVersion. This applies to existing, restarted, replaced, and newly added Nodes.

The current architecture uses three convergence triggers:

1. **Startup recovery** — a Node checks the authoritative CurrentVersion when it starts.
2. **Publication notification** — a notification wakes the Node to check the desired state.
3. **Periodic reconciliation** — a Node checks CurrentVersion periodically, recovering from missed notifications or temporary outages.

All triggers resolve the same exact Publication and share one concurrency-safe activation path. A notification is not itself the source of truth; stale, duplicated, or reordered notifications must not cause a Node to apply an obsolete Release.

Gateway activation status is reported independently from Publication status. An offline Node or a failed activation does not retroactively turn a successfully registered Publication into a failed Publication.

### 6.4 Rollback

Rollback selects an **existing, valid historical Publication** for the same Environment and moves CurrentVersion to that Publication.

Rollback rules:

- The target must already have been published to that Environment.
- A Snapshot that has never been published to that Environment is not an eligible rollback target.
- Rollback does not create a new Publication or a duplicate Publication.
- Rollback does not select individual Gateway Nodes; the entire Environment converges through the normal activation path.
- The historical Snapshot's exact Ocelot artifact, Plugin Execution Plan, Plugin Lock, package versions, and content digests are restored. Historical artifacts must not be reinterpreted using current Plugin metadata or package versions.
- The selected historical Publication becomes CurrentVersion even if a newer Publication remains Latest.
- If rollback-operation history is needed, it is recorded separately from the immutable Publication record.

## 7. Plugin Ecosystem

The Plugin Ecosystem extends Ocelot while keeping Plugin management and execution aligned with the Snapshot and Publication lifecycle.

### 7.1 Plugin package model

A Plugin is the primary independently installable and manageable unit. A Plugin package may contain:

- Runtime implementation (Middleware, Handlers, services, and supporting components).
- Plugin Manifest and package identity.
- Configuration schema and defaults.
- Declared Runtime requirements and contributions.
- Resources and dependencies needed by the Plugin.

A Plugin may internally compose multiple Middleware components, Handlers, or services. These remain implementation details owned by that Plugin; they are not separately installable or activatable product entities.

Plugins execute in-process in the Gateway. The model assumes trusted package sources and trusted Plugin code. Assembly loading is not a security sandbox.

### 7.2 Plugin groups and activation scopes

Each Plugin belongs to exactly one group:

| Group | Purpose | Configuration scope |
| --- | --- | --- |
| **Gateway Plugin** | Gateway-wide infrastructure or behavior, such as telemetry or logging. | Global → Gateway |
| **ServiceRoute Plugin** | Behavior associated with Services and Routes, such as authentication or rate limiting. | Global → Gateway → Service → Route |

Activation and configuration are related but independent:

- Activation decides whether a Plugin is enabled at an applicable scope.
- Configuration provides the values consumed by an enabled Plugin.
- The nearest explicit activation decision in the applicable hierarchy wins.
- For a ServiceRoute Plugin, Route configuration inherits Service configuration when no Route configuration exists. A Route-level configuration fully replaces the Service-level configuration for the same Plugin; it is not a partial merge.
- A Plugin's installation status does not activate it.
- Gateway Nodes do not maintain independent Plugin activation overrides.

### 7.3 Configuration and execution plans

The Control Plane validates the selected Plugin order and produces an immutable, versioned **PluginExecutionPlan**.

The plan contains two independent execution sections:

1. An ordered list of active Gateway Plugins.
2. A Route.Key-keyed map of fully materialized ServiceRoute Plugin plans. Each Route has its own ordered plan; an empty plan means no ServiceRoute Plugins execute for that Route.

The Control Plane resolves activation, effective configuration, and ordering before publication. Gateway request processing does not rebuild plans, merge configuration, or independently sort Plugins.

Plugin Manifest `Provides` and `Requires` declarations describe generic Runtime facts and requirements. They are metadata used to validate an administrator-selected order; they do not create an independent Provider/Consumer graph or hard-code dependencies on other Plugin IDs. Missing or ambiguous providers and invalid ordering prevent a valid plan from being produced.

**Ocelot and Plugin artifacts remain separate:**

```mermaid
flowchart TB
    Source["Desired Gateway and Plugin configuration"]
    Resolve["Control Plane resolution and validation"]
    Snapshot["Immutable Snapshot"]
    Ocelot["Standard ocelot.json"]
    Plan["PluginExecutionPlan<br/>effective Plugin configuration and order"]
    Lock["Plugin Lock<br/>exact package versions and digests"]
    Repository[("Plugin Package Repository")]
    Node["Gateway Runtime"]

    Source --> Resolve --> Snapshot
    Snapshot --> Ocelot
    Snapshot --> Plan
    Snapshot --> Lock
    Lock -->|identifies exact package bytes| Repository
    Ocelot --> Node
    Plan --> Node
    Repository -->|verified packages| Node
```

The Snapshot identifies exact package content; it does not embed Plugin binaries. Gateway Nodes retrieve packages from the configured repository or distribution source and verify their content against the immutable lock before loading them.

### 7.4 Plugin installation, activation, and removal

Installation makes a package version available for configuration. It does not activate or execute the Plugin.

A Plugin becomes part of a Snapshot only when it is active in the effective configuration and appears in the validated Plugin Execution Plan. An installed but inactive Plugin must not appear in the Snapshot or be loaded merely because it is installed or cached.

A package cannot be removed while it is referenced by a Draft or by any retained Snapshot that must remain usable for rollback. Package retention and Snapshot retention therefore need to be managed together.

## 8. Gateway Runtime and request processing

The Gateway Runtime is responsible for retrieving, verifying, loading, initializing, and executing the exact Plugin packages selected by a published Snapshot. It also integrates the generated standard Ocelot configuration with the approved Plugin Execution Plan.

### Atomic Release activation

A Release is the immutable pair of:

- The standard Ocelot configuration generated from one Snapshot.
- The exact Plugin Execution Plan serialized from that same Snapshot.

The Gateway uses a **Request Gate** in front of the Ocelot request-processing pipeline to ensure a request does not observe a mixed Release.

```mermaid
sequenceDiagram
    participant Trigger as Startup / Notification / Reconciliation
    participant Node as Gateway Node
    participant Gate as Request Gate
    participant Ocelot as Ocelot + Plugin Runtime
    participant Store as Redis / Artifact Store

    Trigger->>Node: Reconcile desired CurrentVersion
    Node->>Store: Retrieve exact Publication and Snapshot artifacts
    Store-->>Node: Ocelot artifact, Execution Plan, Plugin Lock
    Node->>Node: Verify artifact hashes and exact package identity
    Node->>Store: Retrieve and verify required Plugin packages
    Node->>Gate: Close admission gate
    Gate->>Gate: Queue new requests within bounded limits
    Gate->>Gate: Drain admitted in-flight requests
    Node->>Ocelot: Apply Ocelot configuration and exact Execution Plan
    Ocelot-->>Node: Apply / consistency acknowledgement
    alt Activation succeeds
        Node->>Gate: Reopen gate
        Gate-->>Node: Resume queued requests
    else Activation fails
        Node->>Ocelot: Restore Last Known-Good Ocelot configuration and plan
        Ocelot-->>Node: Restoration acknowledgement
        Node->>Gate: Reopen only after confirmed restoration
    end
    Node-->>Trigger: Report activation result
```

The safety sequence is:

1. Retrieve and verify the Snapshot artifacts and required Plugin packages before changing active state whenever possible.
2. Close the Request Gate before modifying active Ocelot or Plugin Runtime state.
3. Queue new requests within a bounded capacity and timeout policy.
4. Drain requests already admitted under the previous Release.
5. Apply the Ocelot configuration and the matching immutable Plugin Execution Plan.
6. Verify that both represent the same Snapshot identity.
7. Reopen the Gate only after successful activation or confirmed restoration of the previous Last Known-Good Release.

If activation fails, the Gateway retains or restores the previous Release. If restoration cannot be confirmed, the Gate remains closed and the Node reports a critical recovery failure. Streaming and WebSocket connections require an explicit bounded operational policy.

For ServiceRoute Plugins, the Runtime uses the matched Ocelot `Route.Key` to select the already materialized plan for that Route. The existing Route key is the stable dispatch identity; Runtime must not invent a replacement from a Route ID, path, or method. Ocelot Aggregate/parallel processing behavior must be handled safely at the dispatch boundary.

## 9. Architectural guarantees

The following are core architectural invariants. Individual implementation details and completion status are tracked in the canonical architecture and backlog documents.

| Guarantee | Expected behavior |
| --- | --- |
| **Draft isolation** | Gateway Nodes never serve mutable Draft configuration. |
| **Immutable Snapshot** | A Snapshot's artifacts and hashes identify the exact desired Release. |
| **Ocelot compatibility** | Generated `ocelot.json` contains standard Ocelot configuration, not BitWrite-only Plugin metadata. |
| **Exact Plugin identity** | Plugin Lock identifies package versions and content digests; a version string alone is insufficient. |
| **Environment isolation** | Every Gateway Node follows the CurrentVersion of its own Environment. |
| **Publication uniqueness** | One Snapshot can have at most one Publication in a given Environment, even after historical artifact retention cleanup. |
| **Authoritative CurrentVersion** | CurrentVersion points directly to a Publication ID and does not expire. |
| **Latest/current distinction** | A historical Publication can be current after rollback while a newer Publication remains Latest. |
| **Fleet-wide convergence** | Every Node converges through startup recovery, notification, and periodic reconciliation; no manual target selection is required. |
| **Shared activation path** | Concurrent triggers do not perform overlapping unsafe activation. |
| **Atomic request behavior** | A request is processed against one consistent Ocelot/Plugin Release. |
| **Last Known-Good protection** | A failed activation does not leave a mixed Release or replace the previous active state with an unverified one. |
| **Independent activation health** | A Gateway activation failure does not retroactively fail a successfully registered Publication. |
| **Reliable result processing** | Activation results are correlated to Environment, Snapshot, Publication, and Gateway and support retry/idempotent processing. |
| **Plugin trust boundary** | Plugins are trusted in-process code; the platform does not claim sandbox isolation. |

## 10. Technology stack

The following versions are taken from the current repository configuration and CI workflow. They may change as the project evolves.

| Area | Technology |
| --- | --- |
| Backend and Gateway Host | .NET 10 / C# |
| API | ASP.NET Core |
| Gateway engine | Ocelot **20.0.0** |
| Gateway integration | `BitWrite.OcelotConsole.Gateway.Ocelot` |
| Shared coordination and persistence | Redis 7 / StackExchange.Redis |
| Dashboard | React 19, TypeScript, Vite |
| Dashboard data and routing | TanStack Query, React Router |
| Dashboard styling and UI | Tailwind CSS 4, Radix UI |
| .NET tests | xUnit-based test projects in the solution |
| Dashboard tests | Vitest and Testing Library |
| CI | GitHub Actions |
| Containers | Docker / GitHub Container Registry workflow |

**Compatibility note:** Ocelot 20.0.0 is the exact Ocelot package version currently referenced by the Gateway integration and node projects. Do not infer support for other Ocelot releases from this README. Consult the compatibility evidence and architecture documentation before changing the version.

## 11. Repository layout

```text
.
├── .github/
│   └── workflows/                 # CI/CD workflows
├── BitWrite.OcelotConsole.slnx    # .NET solution
├── Directory.Build.props          # Shared build/package properties
├── src/
│   ├── BitWrite.OcelotConsole.Api/
│   ├── BitWrite.OcelotConsole.Application/
│   ├── BitWrite.OcelotConsole.Domain/
│   ├── BitWrite.OcelotConsole.Infrastructure/
│   ├── BitWrite.OcelotConsole.Runtime/
│   ├── BitWrite.OcelotConsole.Gateway.Abstractions/
│   ├── BitWrite.OcelotConsole.Gateway.Ocelot/
│   ├── BitWrite.OcelotConsole.Plugin.Abstractions/
│   ├── BitWrite.OcelotConsole.Plugin.Configuration/
│   ├── BitWrite.OcelotConsole.SDK/
│   └── BitWrite.OcelotConsole.Migration/
├── nodes/
│   ├── ocelot.gateway.node-1/
│   ├── ocelot.gateway.node-2/
│   ├── ocelot.gateway.node-3/
│   └── README.md
├── Plugins/                       # First-party Plugin projects
├── dashboard/                     # React operator Dashboard
├── samples/                        # Plugin and SDK samples
├── tests/                          # Unit, architecture, and integration tests
├── documents/
│   └── plugins/
│       ├── BitWrite-Plugin-Ecosystem-Architecture-EN.md
│       ├── BitWrite-Plugin-Ecosystem-Architecture-FA.md
│       └── BitWrite-Plugin-Ecosystem-Backlog.md
├── eng/                            # Engineering scripts
└── LICENSE
```

## 12. Getting started

### Prerequisites

- .NET 10 SDK.
- Node.js 22 (the version used by the repository CI workflow).
- npm.
- Docker, or a locally installed Redis 7 instance.
- Git.

### 12.1 Clone the repository

```bash
git clone https://github.com/bitwrite-dev/BitWrite-Ocelot-Console.git
cd BitWrite-Ocelot-Console
```

For day-to-day development, use the repository's active development branch and follow the team's feature-branch workflow.

### 12.2 Start Redis

Using Docker:

```bash
docker run --name bitwrite-redis -p 6379:6379 -d redis:7-alpine
```

The API and Gateway Node must be configured to use the same Redis deployment. Do not reuse production Redis data for local development or automated tests.

### 12.3 Restore and build the .NET solution

```bash
dotnet restore BitWrite.OcelotConsole.slnx
dotnet build BitWrite.OcelotConsole.slnx
```

### 12.4 Run the Control Plane API

```bash
dotnet run --project src/BitWrite.OcelotConsole.Api --launch-profile http
```

The current HTTP launch profile is configured for local development at `http://localhost:5039`. When available in the active environment, the API's Swagger UI can be opened at:

```text
http://localhost:5039/swagger
```

Configure the Redis connection through the application's supported configuration provider (for local development, .NET User Secrets or environment variables are recommended). Never commit credentials or connection secrets.

### 12.5 Run the Dashboard

In a second terminal:

```bash
cd dashboard
cp .env.example .env.local
npm ci
npm run dev
```

The Vite development server uses the API proxy configuration documented in `dashboard/.env.example`. The current example targets the local API at `http://localhost:5039` and uses `development` as the Dashboard Environment.

Open the local Vite URL printed by the development server (normally `http://localhost:5173`).

### 12.6 Run a Gateway Node

In another terminal:

```bash
dotnet run --project nodes/ocelot.gateway.node-1
```

The Node must use the same Redis deployment as the Control Plane and be configured for the intended Environment. Review `nodes/README.md` and the Node's appsettings/launch configuration before running multiple local Nodes; each Node needs a unique identity and, when sharing a host, a distinct listening port.

A Node with no published Release for its Environment may have no active application configuration. Create and validate the desired configuration, create a Snapshot, and publish it to the Environment before expecting the Node to serve the intended routes.

## 13. Build, test, and quality checks

### .NET

Restore and build:

```bash
dotnet restore BitWrite.OcelotConsole.slnx
dotnet build BitWrite.OcelotConsole.slnx --configuration Release
```

Run the complete .NET test suite:

```bash
dotnet test BitWrite.OcelotConsole.slnx --configuration Release
```

The solution includes focused test projects for API, Application, Domain, Infrastructure, Gateway abstractions, Ocelot integration, Gateway behavior, Plugin abstractions/configuration, SDK, architecture rules, and end-to-end integration.

### Dashboard

From the `dashboard/` directory:

```bash
npm ci
npm run lint
npm run test
npm run build
```

Or run the combined local check:

```bash
npm run check
```

### CI pipeline

The GitHub Actions workflow currently performs the following categories of checks:

1. .NET formatting, analyzers, and build checks.
2. Dashboard linting.
3. .NET build and automated tests, with Redis available to integration tests.
4. Dashboard tests and production build.
5. Security and dependency scanning.
6. Docker image build/publish on the configured main-branch workflow.
7. NuGet package validation and publishing on version tags, subject to release workflow requirements.

A documentation-only change does not require inventing a test result. For code changes, run the focused tests first and the relevant full CI-equivalent checks before opening a PR.

## 14. Documentation and project references

The README is an entry point, not the normative source for every detailed design decision.

| Document | Purpose |
| --- | --- |
| [Plugin Ecosystem Architecture (English)](documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-EN.md) | Canonical Plugin architecture, lifecycle, activation scopes, Snapshot artifacts, Gateway Runtime, and approved design decisions. |
| [Plugin Ecosystem Architecture (Persian)](documents/plugins/BitWrite-Plugin-Ecosystem-Architecture-FA.md) | Persian version of the Plugin Ecosystem architecture. |
| [Plugin Ecosystem Backlog](documents/plugins/BitWrite-Plugin-Ecosystem-Backlog.md) | Implementation epics, task ownership, dependencies, acceptance criteria, and sequencing. |
| [Gateway Node Fleet Guide](nodes/README.md) | Current Gateway Node project layout and local fleet guidance. |
| [Dashboard README](dashboard/README.md) | Dashboard-specific setup and development commands. |
| [Solution](BitWrite.OcelotConsole.slnx) | .NET solution project membership. |
| [CI/CD Workflow](.github/workflows/ci-cd.yml) | Automated build, test, security, and release workflow. |

When implementation details conflict with an older issue description or historical report, use the current canonical architecture/backlog and the accepted implementation decisions. Do not revive superseded abstractions or compatibility paths simply because they appear in older material.

## 15. Development principles and contribution workflow

The project uses explicit feature scope and reviewable changes. Contributors should:

1. Read the relevant architecture section and current Backlog task before implementation.
2. Verify the associated GitHub issue and its dependencies; use the canonical Backlog when an older issue body has not yet been synchronized.
3. Create a focused feature or documentation branch from the intended base branch. Do not implement directly on `develop`.
4. Keep changes within the task's ownership boundary. Reuse completed foundations rather than implementing a parallel lifecycle or activation path.
5. Add or update tests for behavior and invariants affected by code changes.
6. Run the relevant formatting, build, and test checks.
7. Commit with a clear, scoped message and push the branch.
8. Open a Pull Request targeting `develop`, describing the scope, design decisions, verification, and any known limitations.

### Documentation contribution rules

- Keep the English and Persian Plugin architecture documents aligned when an architectural decision changes.
- Update the canonical Backlog when task scope, ownership, dependencies, or acceptance criteria change.
- Distinguish approved decisions from open technical design topics.
- Do not claim a feature is complete solely because its architecture is documented.
- Avoid adding version compatibility claims, operational guarantees, or performance numbers without implementation/test evidence.

## 16. Roadmap and release readiness

The project is being delivered incrementally. Its current major workstreams include:

- Completing the Plugin package, Manifest, configuration, and SDK foundations.
- Completing Gateway Runtime Plugin loading, lifecycle, execution, and diagnostics.
- Completing immutable Snapshot artifact and Plugin Lock handling.
- Completing Environment-wide Publication, CurrentVersion, Gateway reconciliation, activation results, and historical rollback.
- Expanding integration coverage across failure, retry, retention, multi-Environment, and multi-Node scenarios.
- Building operator-facing Plugin management and activation observability in the Dashboard.
- Completing security, package provenance, compatibility documentation, third-party samples, and release automation.

The Plugin Ecosystem backlog defines the authoritative sequencing and acceptance criteria. A feature should be described as production-ready only after its implementation, integration tests, security posture, operational behavior, and release evidence have been reviewed.

## 17. License

This project is licensed under the [Apache License 2.0](LICENSE).
