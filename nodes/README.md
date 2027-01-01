# Gateway node fleet

The nodes that serve traffic. A node is an Ocelot 20 process that learns what to
route from the control plane: it subscribes to the publication channels in Redis,
loads the snapshot a notification names, overwrites `ocelot.json`, and reloads
its pipeline without restarting.

The control plane holds the desired state — routes, services, settings, snapshots,
publications — and nothing in it serves a request. These processes are the other
half, and the only half a caller ever talks to.

```
nodes/
├── ocelot.gateway.node-1/    the working node
├── ocelot.gateway.node-2/    placeholder — see its README
└── ocelot.gateway.node-3/    placeholder — see its README
```

## What a node is made of

| File | What it is |
| --- | --- |
| `Program.cs` | The host: Ocelot's pipeline, the file it reads, the services that fill it. |
| `Configuration/ConfigurationSubscriber` | Takes a publication notification and loads the snapshot it names. |
| `Configuration/OcelotConfigurationWriter` | Writes the file Ocelot reads and nothing else. |
| `Configuration/FileConfigurationPoller`, `ConfigurationReloader` | Ocelot reloads the file without a restart. |
| `Configuration/PublishedEnvironment` | The environment setting selects Redis publication data; it never selects the Ocelot file. |
| `Configuration/GatewayRegistrar` | Registers the node with the control plane so a publication can name it. |
| `Configuration/GatewayStartupValidator` | Refuses to start on an environment mismatch before it routes anything. |

## Ocelot runtime configuration

All three Nodes load and write exactly one Ocelot file: `ocelot.json`. It is copied to the runtime output directory and starts with an empty, safe configuration. A successful publication replaces this same file atomically with the Ocelot configuration from the published Snapshot. Ocelot's file poller then reloads the published configuration.

`ASPNETCORE_ENVIRONMENT` does not participate in Ocelot file selection. `Gateway:Environment` remains responsible for selecting the Snapshot, Current Publication, and Redis keys only. The Node projects do not use or ship `ocelot.Development.json`, `ocelot.Production.json`, or other environment-specific Ocelot files.

## The settings a node reads

All of them live under `Gateway:` in appsettings, and each has an environment
variable spelling for a container start.

| Setting | Variable | Default | What it does |
| --- | --- | --- | --- |
| `Gateway:Environment` | `GATEWAY_ENVIRONMENT` | `Production` | Which environment's snapshot/publication data this node serves and which Redis keys it reads. It does not change the Ocelot configuration filename. |
| `Gateway:NodeName` | `GATEWAY_NODENAME` | the assembly name | What the node registers itself as. Two nodes serving the same environment must differ, or the second shares the first's gateway id. |
| `Gateway:ControlPlaneUrl` | — | `http://localhost:5039` | Where the control plane is. Without it the node still takes publications from Redis but cannot be registered or published to. |
| `Gateway:HeartbeatSeconds` | — | `30` | How often the node reports that it is still there. |

`ConnectionStrings:redis` is the other one, and unlike the rest it has no sensible
default in a real deployment.

### Native JWT Bearer authentication

Every Gateway Node registers Ocelot's native `Bearer` scheme when the following
settings are available to that Node process. They must exactly match the values
used by the JWT issuer for tokens consumed by protected Routes.

The API and all three Gateway Node projects share this .NET User Secrets identifier:

```text
bitwrite-ocelot-console-shared-development
```

In `Development`, the default .NET hosts load User Secrets automatically. Because
the API and all three Nodes use the same identifier, the values are stored once and
are visible to all four processes; they do not need to be repeated in the three
`launchSettings.json` files.

From the repository root, initialize or refresh the shared local-development
secrets with:

```bash
bash scripts/configure-local-jwt-user-secrets.sh
```

The script reads the current issuer settings from
`src/BitWrite.OcelotConsole.Api/appsettings.Development.json` and writes
`Security:SigningKey`, `Security:Issuer`, and `Security:Audience` to the shared
User Secrets store. It does not print the signing key. Run it once on each
development workstation after checking out the branch. Restart the API and Gateway
processes after running it so they load the updated settings.

For deployments, provision these values through the deployment's secret provider
or environment variables on every Gateway Node:

| Setting | Environment variable | Requirement |
| --- | --- | --- |
| `Security:SigningKey` | `Security__SigningKey` | The same secret used by the token issuer; at least 32 UTF-8 bytes for HS256. |
| `Security:Issuer` | `Security__Issuer` | Must exactly match the token issuer. |
| `Security:Audience` | `Security__Audience` | Must exactly match the token audience. |

Do not commit production signing keys to appsettings or pass them on a command
line. If the key is absent, the Gateway does not register a placeholder `Bearer`
scheme. A Snapshot containing a Route that references `Bearer` is therefore
rejected by Ocelot candidate validation before the Request Gate is drained.

This is native ASP.NET Core/Ocelot authentication, not a Runtime Plugin. The
Gateway validates the token signature, issuer, audience, and lifetime. Ocelot's
`AllowedScopes` also requires matching `scope` claim values in the JWT. The
current Control Plane token issuer does not yet emit `scope` claims; tokens it
issues will not satisfy a Route's `AllowedScopes` until a scope-issuance contract
is added or the Route uses tokens from an issuer that supplies those claims.

The Gateway does not currently query the Control Plane API's session or
token-blacklist state, so a revoked access token may remain acceptable until
its expiry.

## Running three nodes

Each node needs its own name and its own port; the environment can be the same
(three nodes serving production is a cluster) or different (each node serving one
environment is the isolation layout).

```bash
# node-1 (this folder)
dotnet run --project nodes/ocelot.gateway.node-1 \
  --Gateway:ControlPlaneUrl=http://localhost:5039

# node-2 and node-3, once instantiated from node-1
dotnet run --project nodes/ocelot.gateway.node-2 --Gateway:NodeName=ocelot.gateway.node-2 --ASPNETCORE_URLS=http://localhost:8082
dotnet run --project nodes/ocelot.gateway.node-3 --Gateway:NodeName=ocelot.gateway.node-3 --ASPNETCORE_URLS=http://localhost:8083
```

By default a node registers under its assembly name, so node-1 registers as
`ocelot.gateway.node-1` with no settings at all. A node that is copied to another
folder must set `Gateway:NodeName` to the new folder's name — the registration is
remembered in Redis under that name, so the assembled node reuses its gateway id
across restarts instead of registering a duplicate on every start.

## Adding a node

1. Copy `ocelot.gateway.node-1` to `ocelot.gateway.node-N`.
2. Rename the project file to `ocelot.gateway.node-N.csproj`, and its
   `RootNamespace` to `ocelot.gateway.node-N` — a namespace cannot hold the hyphen
   the folder name has, so the hyphen is dropped there only.
3. Add the project to `BitWrite.OcelotConsole.slnx`.
4. Copy the test project or extend it; it references the node it tests by path.
5. Set `Gateway:NodeName` (or let the assembly name carry it) and, if the nodes are
   to run on one machine, `ASPNETCORE_URLS`.

See each placeholder folder's README for the same steps in checklist form.

## What a node guarantees

- **It serves the last configuration it could read.** A notification naming a
  snapshot it cannot load leaves the current file in place — a node that emptied
  its configuration on a failed read would stop routing, which is worse than being
  briefly behind.
- **It never follows another environment's publication.** A notification naming a
  different environment is refused, and a node whose startup finds the published
  version for another environment refuses to start. That is the cross-environment
  leak isolation exists to prevent.
- **It never serves editable state.** Only published snapshots are read; a node
  that started late asks which version is current rather than reading what is
  being edited.
- **Registration is best-effort.** A node that cannot reach the control plane
  still serves what it has and retries later — a registration problem is a
  logging problem, not a routing one.
