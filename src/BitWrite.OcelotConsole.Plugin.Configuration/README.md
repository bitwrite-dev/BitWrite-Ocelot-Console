# BitWrite.OcelotConsole.Plugin.Configuration

Public contracts for BitWrite Ocelot Console Control Plane Configuration Plugins.

## Package

- Target framework: `net10.0`
- Package version: `1.0.0-preview.1`
- Status: preview
- Direct dependency: `BitWrite.OcelotConsole.Plugin.Abstractions`

## Contents

- `IConfigurationPlugin` and `IConfigurationCapability`.
- Configuration contribution context and results.
- Configuration schema, validation, and form metadata contracts.
- Deterministic contribution merge behavior.

## Install

```bash
dotnet add package BitWrite.OcelotConsole.Plugin.Configuration --version 1.0.0-preview.1
```

This package is for Configuration Plugins hosted by the BitWrite Control Plane. Runtime Plugins should use `BitWrite.OcelotConsole.Gateway.Abstractions`.
