# BitWrite.OcelotConsole.SDK

Management API client for BitWrite Ocelot Console.

## Package

- Target framework: `net10.0`
- Package version: `1.0.0`

## Contents

- `OcelotConsoleClient` for the Management API.
- Typed clients for gateways, routes, services, snapshots, and Plugins.
- `IPluginsClient` for the Plugin catalog, registrations, Environment settings,
  Service/Route bindings and observations.
- JWT authentication support and dependency-injection registration.

Plugin registration and settings writes accept the persisted lifecycle or
settings revision and send it as `If-Match`; a stale precondition is rejected by
the API rather than silently overwriting a newer value.

## Install

```bash
dotnet add package BitWrite.OcelotConsole.SDK --version 1.0.0
```

This package is the Management API client. It is independent of the Plugin authoring packages and does not reference product Domain/Application/Infrastructure projects.
