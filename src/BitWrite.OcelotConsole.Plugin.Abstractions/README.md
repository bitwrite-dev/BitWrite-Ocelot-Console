# BitWrite.OcelotConsole.Plugin.Abstractions

Public, host-neutral contracts shared by BitWrite Ocelot Console Configuration and Gateway Runtime Plugins.

## Package

- Target framework: `net10.0`
- Package version: `1.0.0-preview.1`
- Status: preview

## Contents

- Plugin identity, Manifest, compatibility, and Plugin group metadata.
- Configuration scope semantics.
- Plugin group, runtime Provides/Requires metadata, and Plugin dependencies.
- Structured diagnostics shared by both Plugin hosts.

## Install

```bash
dotnet add package BitWrite.OcelotConsole.Plugin.Abstractions --version 1.0.0-preview.1
```

## Related packages

- `BitWrite.OcelotConsole.Plugin.Configuration` for Control Plane Configuration Plugins.
- `BitWrite.OcelotConsole.Gateway.Abstractions` for Gateway Runtime Plugins.

This package has no dependency on product Domain/Application/Infrastructure/API projects, Ocelot, ASP.NET Core, Redis, or Microsoft.Extensions.
