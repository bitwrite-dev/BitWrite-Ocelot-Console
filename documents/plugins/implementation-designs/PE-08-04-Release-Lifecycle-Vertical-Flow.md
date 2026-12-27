# PE-08.04 — Release Lifecycle Vertical Flow

## Purpose

Prove that a Plugin delivered as an independent NuGet package can be selected by a published Snapshot and executed by already-built Gateway Hosts. PE-08.04 reuses the PE-05.05 activation lifecycle; it does not introduce another activation mechanism, per-Gateway configuration, or package discovery at request time.

## Existing activation path

For one desired Environment Publication, each Gateway Node follows the existing CurrentVersion / PublicationId path:

1. Resolve the exact Publication and Snapshot for the Environment.
2. Read and verify the Snapshot artifacts, execution plan, and Plugin Lock.
3. Retrieve the exact package bytes named by each unique Plugin Lock entry through the current Gateway Runtime Session.
4. Verify the SHA-256 digest and NuGet author signature against the trusted-publisher fingerprints returned by the Control Plane.
5. Inspect package metadata and the Runtime descriptor, then load only the declared entry assembly and type into its package-specific collectible AssemblyLoadContext.
6. Prepare the candidate Runtime and run Plugin configuration before changing active state.
7. Close and drain the existing Request Gate, revalidate Gateway lifecycle/session authorization, and run Plugin startup.
8. Write the candidate Ocelot configuration and wait for Ocelot's active internal configuration acknowledgement.
9. Atomically replace the ActiveReleaseExecution in ReleaseDispatchCache, keeping its Release, precomposed dispatch chains, and Runtime owner together.
10. Revalidate lifecycle authorization and reopen the Request Gate. The previous execution remains Last Known-Good until it is no longer needed.

The same ConfigurationSubscriber path is used by startup recovery, Pub/Sub notifications, periodic reconciliation, and a rollback that selects an earlier immutable Publication. A rollback therefore resolves the historical Snapshot's exact Plugin Lock and uses the same package retrieval and verification path.

## Failure behavior

Package retrieval, digest/signature verification, package compatibility, or Runtime preparation failures occur before the active Release is switched. The candidate is disposed and the active Release remains unchanged.

After draining, a Plugin start failure occurs before the Ocelot file write and active cache swap. If a later configuration write or Ocelot acknowledgement fails, the subscriber restores and confirms the previous Ocelot configuration and restores the exact previous active and Last Known-Good execution pointers. If restoration cannot be confirmed, the Request Gate remains closed. A candidate still referenced by the dispatch cache is not disposed.

The normal package path does not restart or rebuild the Gateway Host. Runtime middleware extension points must already be installed by the Host. Authentication Scheme and Delegating Handler registrations cannot be added after the Host's startup registrations have been built; the current Runtime rejects such a candidate before activation.

## Official sample package

samples/BitWrite.Official.RuntimePlugin is a standalone consumer project. The Gateway Host and all three Node projects do not reference it. It declares its Plugin Manifest and Runtime entry point in the package, and implements the existing Runtime configure/start/stop contract with a small PreErrorResponder Middleware marker.

The project consumes the published BitWrite.OcelotConsole.Gateway.Abstractions SDK package. The package must be signed with the BitWrite Official Publisher private key in the secured release-signing environment before import. No production private key is stored in this repository. The sample README describes pack, inspect, sign, and import.

## Automated coverage

ConfigurationSubscriberPackageLifecycleTests builds and signs a temporary test package from the official sample assembly using an ephemeral Code Signing certificate. It then runs two independent ConfigurationSubscriber instances against the same immutable Publication/Snapshot and exact package bytes. The assertions cover:

- Exact Publication and Snapshot identity on both Gateway Nodes.
- Exact Plugin ID, package version, and SHA-256 digest.
- Separate package load contexts on both Nodes, without changing their Host binaries.
- Plugin configure/start and dynamic Middleware execution.
- Successful Request Gate reopening and the expected Ocelot configuration write.
- Per-Node package retrieval through the existing session-aware Control Plane client contract.

The test uses mocked Redis, Ocelot acknowledgement, lifecycle authorization, and Control Plane transport so it remains deterministic in CI. The temporary certificate proves package signature-verification mechanics; it is not the production Official Publisher identity.

The automated proof is deliberately split at the Control Plane / Gateway process boundary:

- `PluginReleaseLifecycleHttpTests` uses the real API host and Redis-backed repositories to import a signed package, approve its publisher, register the Plugin, enable and order it, create a Snapshot, inspect the exact Plugin Lock, publish the Snapshot, and download the exact immutable package bytes through the package API.
- `ConfigurationSubscriberPackageLifecycleTests` exercises the Gateway Runtime path independently: two Gateway Nodes retrieve and activate the same exact package identity through the session-aware Runtime contract, execute the sample Middleware, and roll back to the exact historical package bytes through the same activation path.
- Existing PE-08.01/PE-08.02/PE-08.03 tests cover package storage integrity, publisher trust, signature verification, isolated loading, and fail-closed behavior.

The HTTP test does not claim to run Gateway Runtime inside the Control Plane process; the two-node Runtime test remains a separate process-boundary test, as it is in production. Together, the tests cover the Control Plane HTTP/Redis lifecycle and the Gateway activation lifecycle without introducing a parallel runtime or an additional deployment framework.
