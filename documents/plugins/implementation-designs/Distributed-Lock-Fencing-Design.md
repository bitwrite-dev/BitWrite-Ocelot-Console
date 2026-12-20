# Distributed Lock Fencing Design

**Repository:** `bitwrite-dev/BitWrite-Ocelot-Console`  
**Related work:** PE-06.02 (#806), PR #871  
**Status:** Technical design only; not implemented  
**Authoritative inputs:** Plugin Ecosystem Architecture EN, Backlog, PE-06.02 Implementation Plan

## 1. Executive Summary

The current `IDistributedLock` provides mutual exclusion and ownership-checked release, but it does not provide fencing at the persistence boundary. A process whose lock expired can resume and commit a delayed Redis mutation after another process acquired the same resource.

The smallest safe design for the currently supported Redis topology is:

1. Extend the lock result with a fenced token.
2. Issue that token from an atomic Redis Lua script.
3. Require every Plugin-reference writer and Unregister to present the token to its final Redis mutation script.
4. Make that final script compare the token with the current lock value before mutating any data.

This establishes the required invariant on a standalone Redis deployment:

> For one exact Plugin ID, either the reference commits before Unregister and deletion is rejected, or Unregister commits first and the reference is rejected.

Redis Cluster cannot execute one Lua script across the Plugin lock, registration, Environment profile, Service/Route, and Snapshot keys because they occupy different hash slots. **Redis Cluster support is deferred to future project versions** and requires a separate architecture design and approval. The guarantee also assumes one authoritative Redis Primary; ordinary asynchronous failover and split-brain are not covered. See Section 11.

## 2. Current Infrastructure

### 2.1 Lock contract

- `src/BitWrite.OcelotConsole.Application/Interfaces/IDistributedLock.cs`
  - `IDistributedLock.AcquireAsync`
  - `IDistributedLock.ReleaseAsync`
  - `LockResult(Success, LockId, ErrorMessage)`

`LockId` is a random GUID. It is an ownership value, not a monotonic fencing token.

### 2.2 Redis implementation

- `src/BitWrite.OcelotConsole.Infrastructure/Redis/RedisDistributedLock.cs`
  - Lock key: `lock:{resource}` from `RedisKeyHelper.DistributedLock`.
  - Acquisition: `StringSetAsync(lockKey, lockId, expiry, When.NotExists)`.
  - Release: compare-and-delete Lua:
    - `GET lockKey == lockId`
    - `DEL lockKey`
  - No renewal API.
  - No token is returned to or validated by target persistence scripts.

### 2.3 Existing lock consumers

- `BootstrapInitialAdminCommandHandler` (`iam:bootstrap`)
- `AssignPermissionToRoleCommandHandler` (`role:{id}:permissions`)
- `RemovePermissionFromRoleCommandHandler` (`role:{id}:permissions`)
- Publication publish/execute/rollback handlers
- `GatewayActivationProcessor`

These consumers keep their existing behavior. Only Plugin-reference coordination needs the new fenced contract.

### 2.4 Relevant persistence boundaries

- Registration: `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginRepository.cs`
  - `CreatePluginScript`
  - `UpdatePluginScript`
  - `DeletePluginScript`
- Environment Plugin settings: `src/BitWrite.OcelotConsole.Infrastructure/Repositories/PluginActivationProfileRepository.cs`
  - `CompareAndSetScript`
- Service and Route records:
  - `RedisServiceRepository`
  - `RedisRouteRepository`
  - shared `RedisRepositoryBase.HashAndBumpScript`
- Snapshot persistence:
  - `src/BitWrite.OcelotConsole.Infrastructure/Repositories/SnapshotRepository.cs`
  - `AddAsync` currently writes the Snapshot string and index separately.
- Reference inspection:
  - `src/BitWrite.OcelotConsole.Infrastructure/Services/RedisPluginReferenceInspector.cs`

## 3. Reference-Writer Inventory

| ID | Operation | Application entry | Persistence path | Redis keys | Current protection |
|---|---|---|---|---|---|
| R1 | Plugin registration create | `RegisterPluginCommandHandler` | `RedisPluginRepository.AddAsync` / `CreatePluginScript` | `ocelot:plugin:{id}`, `ocelot:index:plugins`, config revision | Registration CAS only |
| R2 | Registration metadata replace | `ReplacePluginRegistrationCommandHandler` | `RedisPluginRepository.TryUpdateAsync` | registration hash, config revision | Revision CAS |
| R3 | Registration unregister | `UnregisterPluginCommandHandler` | `RedisPluginRepository.TryDeleteAsync` | registration hash, index, config revision | Revision CAS; reference scan is not coordinated |
| R4 | Global Activation | `PluginSettingsCommandHandler` | `PluginActivationProfileRepository.TryUpdateAsync` | `ocelot:plugin-activation:{env}`, config revision | Profile revision CAS |
| R5 | Gateway Activation | same | same | same | same |
| R6 | Gateway Plugin configuration | same | same | same | same |
| R7 | Gateway Plugin order | same | same | same | same |
| R8 | ServiceRoute order | same | same | same | same |
| R9 | Service Plugin binding | `ServicePluginBindingCommandHandler` | `RedisServiceRepository.UpdateAsync` | `ocelot:service:{env}:{id}`, indexes, config revision | Aggregate update, no Plugin fence |
| R10 | Route Plugin binding | `RoutePluginBindingCommandHandler` | `RedisRouteRepository.UpdateAsync` | `ocelot:route:{env}:{id}`, indexes, config revision | Aggregate update, no Plugin fence |
| R11 | Route create/replace carrying bindings | Route use cases | `RedisRouteRepository.AddAsync/UpdateAsync` | Route hash, indexes, config revision | No Plugin fence |
| R12 | Snapshot creation | `CreateSnapshotCommandHandler` | `RedisSnapshotRepository.AddAsync` | `ocelot:snapshot:{env}:{version}`, Snapshot index | No Plugin fence; write and index are separate |
| R13 | Snapshot clone | `CloneSnapshotCommandHandler` | `RedisSnapshotRepository.AddAsync` | same | No Plugin fence; **currently drops artifacts/Plugin lock** |
| R14 | Snapshot status update (publish/archive) | Snapshot/Publication use cases | `RedisSnapshotRepository.UpdateAsync` | same | No Plugin fence; must not change artifacts |
| R15 | Snapshot deletion/retention | No implementation exists | None | Snapshot keys/index | No current path; future retention must preserve the invariant |
| R16 | Activation result processing | `GatewayActivationProcessor` | Runtime instance / Publication | runtime and Publication keys | Separate Environment lock; not a Plugin reference creator |

R12 is the critical multi-Plugin writer. R11 also needs auditing because Route replacement can introduce bindings without using the dedicated binding endpoint.

No other Plugin-reference persistence path was found in the current repository search. A repository-wide search must be repeated during implementation.

## 4. Correctness Gaps

1. `LockId` is random and not monotonic.
2. Target scripts never validate lock ownership.
3. Unregister can scan references, lose its lock, and delete afterward.
4. A writer can validate registration existence and then write after Unregister’s scan.
5. Snapshot persistence is not atomic between the Snapshot document and its index.
6. Reference inspection can return an incomplete view if Redis topology is incomplete.
7. Redis Cluster cannot atomically execute the required cross-key scripts.

## 5. Proposed Fencing Protocol

### 5.1 Token

A fenced token is:

```text
<deployment-epoch>:<counter>:<owner-id>
```

- `deployment-epoch`: configured deployment generation, used to distinguish Redis datasets after a reset.
- `counter`: Redis `INCR` result for the resource.
- `owner-id`: random GUID unique to one acquisition.

The lock value stores the complete token.

Safety compares the complete token for exact equality. Numeric monotonicity is diagnostic and ordering evidence; exact token equality is the commit condition.

### 5.2 Acquisition script

In one Lua script:

```text
local token = ARGV[1] .. ':' .. redis.call('INCR', KEYS[2]) .. ':' .. ARGV[2]
if redis.call('SET', KEYS[1], token, 'PX', ARGV[3], 'NX') then
  return token
end
return false
```

- `KEYS[1]`: lock key.
- `KEYS[2]`: fencing counter key.
- Both keys must be in one hash slot.
- Failed acquisitions leave gaps in the counter. Gaps are harmless.

### 5.3 Release script

```text
if redis.call('GET', KEYS[1]) == ARGV[1] then
  return redis.call('DEL', KEYS[1])
end
return 0
```

An expired or superseded owner cannot release a newer owner’s lock.

### 5.4 Commit validation

Every protected mutation script begins with:

```text
if redis.call('GET', KEYS[1]) ~= ARGV[1] then
  return 'FENCED_OUT'
end
```

`KEYS[1]` is the lock key and `ARGV[1]` is the full token. The same script then performs the data mutation. Application-level checks before the script are insufficient.

### 5.5 Unregister

1. Acquire only the target Plugin’s lock.
2. Read the registration and capture `(PluginId, RegistrationIncarnation, RegistrationRevision)`.
3. Inspect references. Any incomplete inspection aborts.
4. Execute a delete script that validates in the same Redis operation:
   - lock token;
   - exact RegistrationIncarnation;
   - exact RegistrationRevision;
   - registration still exists.
5. The script deletes the registration and index entry and records the terminal state without deleting the incarnation key.
6. Release the single Plugin-scoped lock acquired in step 1 using ownership-checked release.

If references exist, the handler releases that single lock and returns `PLUGIN_REFERENCED`.

### 5.6 Reference writer

1. Acquire locks for every Plugin involved, in ordinal order. A single-Plugin binding takes one lock.
2. Capture each expected `(PluginId, RegistrationIncarnation, RegistrationRevision)` and required PluginGroup.
3. Execute the target mutation script with the same atomic script validating every lock token and every expected lifecycle identity.
4. Reject when any registration is absent, changed or has the wrong group.
5. Release locks in reverse order.

The target-write check cannot be an application-level read immediately before an unrelated Redis write.

### 5.7 Snapshot creation

1. Capture configuration revision `R` and build the candidate plan.
2. Determine the exact sorted Plugin ID set.
3. Capture each `(PluginId, RegistrationIncarnation, RegistrationRevision)` and canonical metadata fingerprint.
4. Acquire every lock in ordinal order.
5. Re-read configuration revision and restart complete capture if it is no longer `R`.
6. Revalidate every registration lifecycle identity and fingerprint; restart if any differs.
7. Persist the Snapshot document and index in one fenced Lua script that validates:
   - every lock token;
   - every RegistrationIncarnation/RegistrationRevision pair;
   - configuration revision equals `R`.
8. Release locks.

A partial acquisition releases all previously acquired locks.

## 6. Redis Key Layout and Hash Slots

Recommended standalone layout:

```text
lock:plugin-reference:{<exactPluginId>}
lock:plugin-reference:{<exactPluginId>}:fence
```

The braces make both lock keys share one hash slot. Plugin IDs cannot contain braces under the public contract.

Target keys remain as they are:

```text
ocelot:plugin:{id}
ocelot:plugin-activation:{environment}
ocelot:service:{environment}:{id}
ocelot:route:{environment}:{id}
ocelot:snapshot:{environment}:{version}
```

These target keys are in different hash slots. A Lua script containing lock keys and target keys is therefore valid on standalone Redis but not Redis Cluster.

## 7. Lua Script Responsibilities

| Script | Required final-boundary validations and mutation |
|---|---|
| `acquire-fenced` | Atomically `INCR` the counter and `SET NX PX` the full token |
| `release-fenced` | Compare exact token, then delete |
| `create-plugin-fenced` | Validate token; atomically `INCR` incarnation, write registration at revision 1, add index, increment configuration revision |
| `replace-plugin-fenced` | Validate token and expected incarnation/revision; CAS metadata; reject stale ETags; no-op keeps revision and ETag |
| `unregister-plugin-fenced` | Validate token, expected incarnation and revision; delete registration/index; retain incarnation |
| `update-plugin-settings-fenced` | Validate every involved token and lifecycle identity; CAS profile revision; write profile and configuration revision |
| `update-service-binding-fenced` | Validate token and lifecycle identities; update Service hash and indexes with configuration revision |
| `update-route-binding-fenced` | Validate token and lifecycle identities; update Route hash and indexes with configuration revision |
| `create-route-with-bindings-fenced` | Same as Route binding plus Route creation/replacement; validate every referenced Plugin |
| `create-snapshot-fenced` | Validate every token, lifecycle identity, configuration revision, CatalogGeneration and CatalogFingerprint against the accepted Active Catalog authority; write Snapshot document and index atomically |
| `clone-snapshot-fenced` | Validate all source tokens and lifecycle identities; validate the exact source SnapshotId/artifact aggregate hash; write the cloned document with identical Artifacts and index atomically |
| `update-snapshot-metadata-fenced` | No Plugin lock; CAS SnapshotId, expected MetadataRevision, status and artifact aggregate hash; increment MetadataRevision; write only status/timestamps |

## 8. Interface Changes

Add a separate contract rather than changing every existing consumer:

```csharp
public interface IFencedDistributedLock
{
    Task<FencedLockResult> AcquireAsync(
        string resource,
        TimeSpan expiry,
        TimeSpan? waitTimeout = null,
        CancellationToken cancellationToken = default);

    Task ReleaseAsync(
        string resource,
        FencedLockHandle handle,
        CancellationToken cancellationToken = default);
}

public sealed record FencedLockHandle(string Resource, string Token);
```

`RedisDistributedLock` can implement both `IDistributedLock` and `IFencedDistributedLock`. Existing consumers remain on `IDistributedLock`.

## 9. Writer Integration

| Writer | Required integration |
|---|---|
| R1 | Fenced registration creation because it races Unregister and reference writers for the same identity |
| R2 | Fenced metadata replacement because version/digest and plan-affecting metadata can change future Snapshot locks |
| R3 | Fenced delete script and reference inspection |
| R4–R8 | Fenced compare-and-set profile script |
| R9/R10 | Fenced aggregate update scripts |
| R11 | Route binding set participates in fenced update |
| R12–R14 | Fenced Snapshot write/index and immutable-artifact checks; Clone must preserve artifacts |
| R15 | No operation until an approved retention workflow exists |
| R16 | No Plugin reference semantics; unchanged |

## 10. Multi-Plugin Snapshot Coordination

- Sort Plugin IDs with `StringComparer.Ordinal`.
- Acquire one lock at a time.
- On failure, release acquired locks in reverse order.
- Validate all tokens in one Snapshot script on standalone Redis.
- Redis Cluster is deferred; see Section 11.

### 10.1 Registration metadata replacement

Registration replacement can change package version, digest, compatibility, Provides/Requires, dependencies and deprecation metadata. It cannot change `PluginId` or `PluginGroup`; those are immutable in the Domain aggregate.

Package version and digest are captured into Snapshot Plugin locks, so replacement can change the meaning of a future Snapshot even though it does not create a binding. It must therefore acquire the same Plugin lock and validate the token at its Redis commit boundary. It is a metadata mutation, not a reference creation, but it is serialized with Snapshot creation.

Reference-validity fields:

- Immutable: PluginId, PluginGroup.
- Mutable but plan-affecting: version, digest, compatibility, Provides/Requires, dependencies, deprecation.
- Mutable metadata: name, description, publisher, URLs, license.

Unregister must inspect both Activation/binding references and any retained Snapshot lock that names the Plugin.

### 10.2 Snapshot creation, clone and update

| Operation | Plugin set | Actual current behavior | Required coordination |
|---|---|---|---|
| Create | Active Plugins in the built Execution Plan | Persists a new artifact-bearing Snapshot | All Plugin locks, metadata revalidation, atomic document/index write |
| Clone | Source Snapshot Plugin lock | **Current clone drops `Artifacts`** by calling `Snapshot.Create` without them | Correct Clone to copy the exact immutable artifact set, acquire all source Plugin locks, and persist atomically |
| Update | Existing Snapshot Plugin lock | `UpdateAsync` calls `AddAsync` and can rewrite the complete document | Reject artifact/Plugin-lock/Plugin-set changes; allow only status/timestamp updates under SnapshotId/MetadataRevision/status/aggregate-hash CAS |
| Publish/Archive | Existing Snapshot Plugin lock | Status transition followed by `UpdateAsync` | Must not change artifacts or Plugin set; no new reference |
| Delete | Existing Snapshot Plugin lock | No Snapshot delete operation exists | None until an approved retention operation is added |
| Retention | Existing Snapshot Plugin lock | No retention expiry worker exists | A future retention operation must respect the Plugin reference invariant |

Source evidence:

- `CloneSnapshotCommandHandler` calls `DomainSnapshot.Create(...)` without artifacts.
- `RedisSnapshotRepository.UpdateAsync` delegates to `AddAsync`.
- `ISnapshotRepository` has no delete method.
- `Snapshot.Publish` and `Archive` change status/timestamps only.

Required repository split:

- `CreateAsync`: full artifact-bearing Snapshot plus index in one fenced script.
- `CloneAsync`: copies the exact source `Artifacts` and Plugin lock, under source Plugin locks, into one atomic write.
- `UpdateMetadataAsync`: status/timestamp only. Its Lua script validates SnapshotId, expected `SnapshotMetadataRevision`, expected status and expected artifact aggregate hash, then increments the metadata revision and writes only status/timestamps. It never writes content, artifacts, manifest or Plugin lock.
- Publish/Archive use `UpdateMetadataAsync` and therefore need no Plugin reference lock.
- No delete/retention method is designed until an actual operation exists.

Smallest compatible metadata concurrency change:

- Add `SnapshotMetadataRevision` to the Snapshot aggregate, initialized at Create and restored by Reconstitute.
- Increment it on every metadata mutation, including Publish and Archive.
- Persist it in the Snapshot document.
- Pass the expected value from the caller to the metadata-only Lua script.
- Concurrent updates with the same expected revision cannot both succeed.
- Required tests: two concurrent metadata updates with identical status and artifact hash prove exactly one succeeds; artifact/content/manifest/Plugin lock remain byte-identical.

The Plugin set for Create is derived from the fully built plan, not from catalog enumeration. It is validated again after all locks are acquired. The Snapshot document and its sorted-set index must be written by one Lua script on the supported topology. Cancellation before the script leaves no Snapshot; failure inside the script leaves no partial document/index.

### 10.3 Lease duration and renewal

Snapshot creation can exceed a fixed lease. Add an optional renewal operation to the fenced lock contract:

```text
if GET lockKey == token then
  PEXPIRE lockKey newExpiry
  return 1
end
return 0
```

Renewal validates exact ownership and is used only for liveness. Renewal failure aborts the operation. It never substitutes for the final commit-boundary token validation. If the lease is lost and reacquired, the old token cannot commit.

Renewal policy:

Deployment configuration:

- `PluginReferenceLock:LeaseSeconds`
- `PluginReferenceLock:RenewIntervalSeconds`
- `PluginReferenceLock:SafetyMarginSeconds`

Implementation constants:

- Renewal retry jitter and backoff.
- Maximum operation-specific retry count once ownership is unconfirmed.
- Clock source: Redis `TIME`, not a Node clock.

Validation constraints:

- `LeaseSeconds > 0`.
- `0 < RenewIntervalSeconds < LeaseSeconds / 2`.
- `0 < SafetyMarginSeconds` and `RenewIntervalSeconds <= SafetyMarginSeconds`.
- `LeaseSeconds - SafetyMarginSeconds > RenewIntervalSeconds`.

Invalid configuration fails startup.

Behavior:

- Renew at `RenewIntervalSeconds`; ownership must be confirmed by `LeaseSeconds - SafetyMarginSeconds`.
- Explicit rejection means ownership is lost: abort immediately, close local admission, attempt ownership-checked release, and report conflict.
- Timeout or ambiguous result is not success. Retry until the confirmation deadline. If ownership is still unconfirmed, abort.
- Cancellation stops renewal, attempts release with the exact token, and propagates cancellation.
- A successful renewal never authorizes the final write; the mutation script still compares the exact current token.

Multiple locks:

- Renew each lock with its own exact token; one renewal script touches one lock.
- Schedule renewals from the earliest Redis expiry among held locks.
- Redis `PTTL`/`TIME` is authoritative for lease state. A local `Stopwatch` only schedules work and measures elapsed time between confirmations; it never decides that a lease is valid.
- If any renewal is rejected, or remains ambiguous past the confirmation deadline, abort the entire operation. Do not continue with the remaining locks.
- On abort, stop new local work, close admission, and release every held lock in reverse order using its exact token.
- Successful renewal of some locks never authorizes the final mutation. The final script still validates every exact token.

The actual lease duration is a deployment decision because it depends on the maximum Snapshot capture duration. It cannot be finalized from the design alone.

Ambiguous final mutation:

- Registration CAS: after a lost response, read the registration. A different incarnation, newer revision, or terminal state proves whether the mutation applied. Retry only with the original lifecycle token.
- Activation profile CAS: read the stored profile revision and document. If it equals the intended result, treat as applied; otherwise retry or report conflict.
- Service/Route update: no operation-id idempotency exists. HSET is value-idempotent, but the revision bump may run twice on a blind retry. Read the stored aggregate after an ambiguous error; if it equals the intended result, do not retry. If it differs, retry only when the caller can establish it did not lose a concurrent update. Otherwise return conflict for operator reconciliation.
- Snapshot create: retry with the same allocated Snapshot version, SnapshotId and artifact hash. If the stored document matches, treat as applied; if a different document occupies the version, report conflict.
- The design does not claim exactly-once semantics beyond these read-after-error rules.

### 10.4 Registration Create coordination

Registration Create for Plugin P must acquire the same Plugin-scoped lock.

Without it, this interleaving is possible:

1. Unregister for P scans references and finds none.
2. Create registers P again.
3. A reference writer binds to the new registration.
4. The original Unregister deletes the registration, leaving a dangling reference.

With the lock, Create, Replace, Unregister and reference writers are totally ordered for P. The lock alone does not close ABA.

Current source shows the ABA risk:

- `Plugin.Register` starts a registration at `RegistrationRevision = 1`.
- Unregister deletes the registration hash.
- A later Create for the same PluginId also starts at revision 1.

A delayed Unregister request from the first lifecycle could therefore present revision 1 after the second lifecycle was created.

Required invariant:

```text
(PluginId, RegistrationIncarnation, RegistrationRevision)
```

`RegistrationIncarnation` is a monotonically increasing lifecycle generation stored in a durable per-Plugin key that Unregister does not delete. The registration hash stores the incarnation. Create atomically increments the incarnation key and writes it with revision 1. Unregister requires both the exact incarnation and revision supplied by its caller. The final delete script validates both.

The public registration token/ETag must therefore be an opaque value containing both parts, for example `inc-7:rev-3`, not a bare revision.

Required source changes:

- Domain Plugin gains `RegistrationIncarnation`.
- `CreatePluginScript` atomically `INCR`s the incarnation key and persists the value.
- `DeletePluginScript` validates expected incarnation and revision.
- Registration DTOs and ETags carry the opaque lifecycle token.
- Tests cover: old-lifecycle Unregister after new Create is rejected; current-lifecycle Unregister succeeds.

If the incarnation key is lost through Redis data loss, the cross-lifecycle guarantee cannot be claimed. This has the same durability limitation as the fencing counter.

### 10.5 Snapshot candidate consistency protocol

A Snapshot must not persist a plan built from Registration metadata that changed before the Snapshot commit.

Protocol:

1. Capture a stable configuration revision `R` and build the complete candidate plan.
2. Record the sorted exact Plugin ID set, the immutable catalog generation fingerprint, and, for each ID:
   - RegistrationIncarnation.
   - RegistrationRevision.
   - PluginGroup.
   - PackageVersion and ContentDigest.
   - Canonical validated Manifest metadata fingerprint.
3. Acquire all Plugin locks in ordinal order.
4. Re-read the committed configuration revision. If it differs from `R`, release all locks and restart complete capture/plan construction.
5. Re-read every registration. If any ID is missing, its revision differs, or its canonical fingerprint differs, release all locks and restart.
6. Confirm the sorted Plugin ID set is unchanged.
7. Persist the Snapshot with one script that validates:
   - every lock token;
   - every expected RegistrationIncarnation and RegistrationRevision;
   - the committed configuration revision still equals `R`;
   - the Catalog fingerprint equals the accepted deployment fingerprint;
   before writing the Snapshot document and index.
8. Bound restarts, for example three attempts, then fail with `SNAPSHOT_CAPTURE_UNSTABLE`.

The persisted Snapshot lock therefore reflects the exact Registration state protected by the acquired locks. An existence-only check is not used.

Writers that change the Environment configuration revision today:

- GlobalConfiguration update: `RedisGlobalConfigurationRepository`, revision-bumping script.
- Plugin registration create/replace/unregister: `RedisPluginRepository`, revision-bumping scripts.
- Plugin Activation/configuration/order: `RedisPluginActivationProfileRepository`, CAS script that increments the revision only on effective change.
- Service create/update/delete: `RedisServiceRepository`, revision-bumping script.
- Route create/update/delete/enable/disable: `RedisRouteRepository`, revision-bumping script.

SystemSettings is outside that revision protocol and must be corrected:

- `RedisSystemSettingsRepository.UpdateAsync` currently uses plain `StringSetAsync`.
- `TryCreateAsync` currently uses `StringSetIfNotExistsAsync`.
- The only application writers are `SystemSettingsCommandHandler` first-run completion and settings update.

Required correction:

- `UpdateAsync` must write the settings document and `INCR` the Environment configuration revision in one Lua invocation.
- `TryCreateAsync` must use one Lua invocation that performs `SET NX` and increments the revision only when the set succeeded.
- Snapshots then validate the captured revision in their final persistence script. A settings change before commit advances `R` and forces restart; a change after commit belongs to the next revision and remains pending for acknowledgement.

Catalog consistency across Snapshot-producing instances is not yet enforced.

Source facts:

- `Program.cs` builds one `ConfigurationPluginCatalog` per process from `ConfigurationPluginOptions.Directory`.
- There is no shared deployment Catalog fingerprint in the repository.
- There is no runtime reload path.
- Different API instances can still load different local directories or assembly contents.

Required enforceable rule:

1. Compute `CatalogFingerprint` deterministically as SHA-256 over the sorted:
   - exact PluginId;
   - canonical validated Manifest JSON;
   - discovery state and stable diagnostic codes;
   - SHA-256 of each accepted assembly file content.
   Do not include absolute file paths.
2. The expected fingerprint comes from approved deployment input, for example a required `Plugins:CatalogFingerprint` setting supplied by the release configuration. It is never selected by the first process to start.
3. Store shared authority in one Environment-scoped Redis record, for example `ocelot:plugin-catalog-authority:{environment}`, with `Generation`, `Fingerprint` and `State`.
4. Startup validates:
   - expected deployment fingerprint is present and valid;
   - local computed fingerprint equals expected;
   - Redis authority exists, is `Active`, and has the same fingerprint and generation.
   Any mismatch or missing value fails closed and the instance must not produce Snapshots.
5. Snapshot provenance records `(CatalogGeneration, CatalogFingerprint)`.
6. The final Snapshot script validates the authority record is still `Active` with the candidate generation and fingerprint atomically with the other commit checks.
7. An authorized Catalog change uses a release-managed procedure:
   - set authority state to `Retiring` so old instances can no longer commit;
   - wait for in-flight Snapshot work to finish or fail through normal reconciliation;
   - deploy the new Catalog and expected fingerprint;
   - set the new generation/fingerprint and return to `Active`.
   No API startup writes or overwrites the authority.

Recording the fingerprint in provenance alone does not prevent inconsistent Snapshots. The repository currently has no approved Catalog authority input or Redis authority record, so the cross-instance Catalog guarantee **requires implementation**.

## 11. Redis Cluster and Failover

### 11.1 Current supported topology and atomicity boundary

Redis Cluster executes a script only when all accessed keys share a hash slot. The lock keys can share a slot with each other, but not with registration, profile, Service, Route, and Snapshot keys.

Therefore the direct fencing design is **standalone-Redis only**.

Supported topology: one authoritative standalone Redis Primary for all participating keys.

Client reconnection is covered only when the same Primary remains authoritative and the relevant lock, counter and registration state is preserved. Reconnection to a promoted Primary, a restored dataset, or a different authority is outside the current guarantee. Ordinary client reconnection does not make failover safe.

Explicitly unsupported in this version: Redis Cluster for the cross-slot commit protocol, and failover/split-brain scenarios that require a stale Primary to stop accepting writes. Cluster support is deferred to a future architecture design.

### 11.2 Future-version consideration: Redis Cluster (deferred, not approved)

The previously proposed reservation protocol is rejected as a solution.

Concrete sequence:

1. Writer A acquires the Plugin lock and creates reservation marker `RA`.
2. A pauses until its lock expires.
3. Writer B acquires the lock, creates `RB`, writes its target reference and removes `RB`.
4. A resumes and executes its delayed target mutation.

The target key is in another hash slot. Its Lua script cannot atomically inspect `RA` or the current Plugin lock. If A checks its reservation in application code before writing, the lock can still change between that check and the target write. If `RA` is retained, Unregister is blocked, but A is still able to commit a stale reference; that does not satisfy the requirement that stale owners be rejected at the mutation boundary. If `RA` is removed by cleanup, A can write after cleanup with no reservation at all.

Therefore reservations prove at most conservative blocking of Unregister, not stale-writer rejection.

**Redis Cluster is deferred to future project versions.** It is not an open decision or an implementation target for the current version. Future support requires a separate architecture design and approval. This document does not introduce reservation markers, hash-tag migrations, cross-slot workarounds, or Cluster abstractions.

The reservation-marker analysis above is retained only as a warning for that future design: a reservation that merely blocks Unregister does not prove stale-writer rejection at the target mutation boundary.

### 11.3 Failover, split-brain and durability

Guarantee levels:

1. **Within one authoritative Redis Primary:** exact-token validation in the same Lua script gives the required ordering, assuming scripts execute serially on that Primary.
2. **Ordinary failover:** Redis replication is asynchronous by default. A replica can be promoted without the latest lock or counter write. `WAIT` reduces the probability of loss but does not prove it cannot happen; it is not a consensus protocol. `appendfsync always` protects a single node’s AOF, not a promoted replica that lacks the write.
3. **Network partition/split-brain:** an old Primary may continue accepting writes while a new Primary is promoted. Token checks can succeed independently in both partitions because each side can hold different lock state. The design cannot guarantee a single valid owner under this condition without an external epoch/authority enforced on the client side.
4. **Monotonic numeric ordering across data loss:** not guaranteed by Redis alone. Exact-token equality remains safer than numeric comparison, but a restored dataset can contain an old lock value.

Deployment epoch does not solve split-brain by itself unless it is durable, linearizably updated, and checked at every write. The smallest viable change for a strict guarantee is a linearizable external coordination authority or a deployment that explicitly excludes failover and partition during Plugin reference mutations. `WAIT`, AOF and Redis promotion mechanisms are documented as risk reduction, not proof of the fencing guarantee.

Until that decision is made, the design supports **standalone, single-authority Redis** with the documented durability assumptions and rejects Redis Cluster or split-brain-safe claims.

## 12. Concurrency Scenarios

### Scenario A — Unregister wins

1. Unregister acquires token T.
2. A writer waits for the lock.
3. Unregister scans, validates T, deletes registration.
4. Writer acquires T2, sees registration absent, rejects.

Final state: no registration, no new reference.

### Scenario B — Reference wins

1. Writer acquires T.
2. Writer persists reference with T validated.
3. Unregister acquires T2.
4. Inspection finds the reference.
5. Unregister aborts.

Final state: registration remains, reference remains.

### Scenario C — Expired owner resumes

1. A owns T1 and pauses.
2. T1 expires.
3. B acquires T2.
4. A resumes and submits a script with T1.
5. Script sees lock value T2 and returns `FENCED_OUT`.

Final state: A changes nothing.

### Scenario D — Multi-Plugin Snapshot

1. Snapshot acquires P1, P2, P3 in order.
2. Unregister of P2 waits.
3. Snapshot validates all tokens and persists.
4. Unregister inspects the new Snapshot and aborts.

Or Snapshot fails to acquire P2 and releases P1.

### Scenario E — Cross-Environment

The coordination key is Plugin-scoped, not Environment-scoped. Both Environments use the same lock identity for the same exact Plugin ID.

### Scenario F — Redis failure

Inspection failure aborts Unregister. Commit script failure writes nothing. Recovery repeats the operation through normal reconciliation. No fallback to best-effort deletion is allowed.

## 13. Test Matrix

| Test | Type | Redis required |
|---|---|---|
| Token increments monotonically under concurrent acquisition | Integration | Yes |
| Expired owner cannot commit with T1 after T2 | Integration | Yes |
| Current owner commits successfully | Integration | Yes |
| Release with stale token does not delete T2 | Integration | Yes |
| Unregister versus Service binding | Integration | Yes |
| Unregister versus Route binding | Integration | Yes |
| Unregister versus Activation update | Integration | Yes |
| Unregister versus Gateway configuration/order | Integration | Yes |
| Unregister versus Snapshot creation | Integration | Yes |
| Cross-Environment writer versus Unregister | Integration | Yes |
| Multi-Plugin acquisition ordering | Integration | Yes |
| Partial acquisition releases locks | Integration | Yes |
| Cancellation during acquisition/commit | Integration | Yes |
| Malformed Snapshot/profile/binding inspection | Unit + Redis | Yes for Redis shape |
| Unavailable Redis endpoint fails closed | Integration | Yes |
| Existing IAM/Publication lock consumers unchanged | Unit + integration | Partial |

## 14. Migration and Compatibility

- `IFencedDistributedLock` is additive; existing `IDistributedLock` consumers remain unchanged.
- Plugin-reference coordination uses a new lock namespace, so old lock values are not interpreted as fencing tokens.
- Redis Cluster is deferred and requires a separate architecture design; no key migration or Cluster workaround is part of this version.
- Development Redis may be reset, but production migration must not silently reinterpret old lock values.

## 15. Implementation Phases and Commit Boundaries

1. `feat(lock): add fenced distributed lock contract`
2. `feat(plugin): fence registration deletion`
3. `feat(plugin): fence Environment Plugin settings`
4. `feat(plugin): fence Service and Route binding writes`
5. `feat(snapshot): fence Plugin reference capture`
6. `test(plugin): prove Redis reference races`
7. `fix(plugin): harden reference inspection topology`
8. `feat(sdk): add PluginsClient`
9. `test(api): complete PE-06.02 contract matrix`

## 16. Open Questions and Risks

Current-version deployment restriction: the fencing guarantee applies only with one authoritative standalone Redis Primary. Deployments using failover, promotion or split-brain-capable topology must not claim the full guarantee. This is an explicit operational boundary, not an open architecture question.

Still requiring approval or implementation:

1. Redis durability configuration for the deployment-epoch/counter assumption.
2. Lock lease duration, based on measured maximum Snapshot workload.
3. Atomic configuration-revision advancement for `SystemSettingsRepository.UpdateAsync` and `TryCreateAsync`.
4. Cross-instance Catalog fingerprint authority and final Snapshot-script validation.
5. Snapshot persistence split into atomic Create/Clone and metadata-only Update.
6. RegistrationIncarnation implementation across Domain, Redis, API ETags and SDK.
7. Fenced multi-key Plugin reference coordination across every inventoried writer.

Until these are resolved, PE-06.02 must not claim the atomic reference guarantee.
