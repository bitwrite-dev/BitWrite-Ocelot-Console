# BitWrite.OcelotConsole.Gateway.Abstractions

Public, host-neutral contracts for BitWrite Ocelot Console Gateway Runtime Plugins.

## Package

- Target framework: `net10.0`
- Package version: `1.0.0-preview.1`
- Status: preview
- Direct dependency: `BitWrite.OcelotConsole.Plugin.Abstractions`

## Contents

- `IRuntimePlugin` and the Runtime Plugin contracts.
- Gateway identity, environment, and configuration contracts.
- Runtime lifecycle, diagnostics, and health contracts.
- Controlled service and extension registration contexts.
- Gateway pipeline ordering metadata.

## Install

```bash
dotnet add package BitWrite.OcelotConsole.Gateway.Abstractions --version 1.0.0-preview.1
```

This package is Ocelot-agnostic. The version-specific `BitWrite.OcelotConsole.Gateway.Ocelot` integration package is delivered separately.
