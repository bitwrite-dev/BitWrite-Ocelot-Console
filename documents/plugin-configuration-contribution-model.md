# Plugin Configuration Contribution Model

## Decision

Configuration Plugins contribute Ocelot settings through logical
`ConfigurationContribution` keys. A contribution carries Plugin-specific JSON,
not an Ocelot JSON path. The host maps supported keys to version-specific
Ocelot 18 output.

The contribution model is independent of any single Plugin. More than one
Configuration Plugin can contribute supported settings to the same Route or to
the global configuration without adding a new hard-coded property per Plugin.

## Capability Binding

A Route binds a Capability, not a Plugin. Each binding carries:

- the stable Capability ID;
- whether the binding is required or optional;
- an optional per-route configuration override.

Binding optionality is separate from a Capability's
`ConfigurationRequirement` and from Capability or Plugin dependency
optionality.

Resolution follows the ADR 0003 resource-binding rules:

| Binding state | Required binding | Optional binding |
| --- | --- | --- |
| Capability available and enabled | Valid. | Valid. |
| Capability missing or disabled | Validation failure. | Warning; the binding is omitted. |
| Capability unknown or undeclared | Validation failure. | Validation failure. |
| Configuration invalid | Validation failure. | Validation failure. |

Required configuration contributions are never silently omitted. Unknown
Capabilities are always errors, even when the binding is optional. Validation
results expose required/optional state and optional omissions as warnings, and
the API response carries the binding state back to the caller.

## Supported Targets

The host supports contribution targets that have been verified for Ocelot 18
configuration generation:

| Target | Supported | Notes |
| --- | --- | --- |
| Route | Yes | Applies to the Route being built. |
| Global | Yes | Applies once to the generated Ocelot global configuration. |
| Service | No | No verified Ocelot 18 service-level mapping. |
| Gateway | No | Gateway-level output is not distinct from global configuration. |

Unsupported targets are not invoked. A contribution returned for the wrong
scope is rejected instead of being silently ignored.

## Supported Keys

### Route

| Key | Payload | Ocelot output |
| --- | --- | --- |
| `bitwrite.rate-limiting` | `{ "limit": positive integer, "period": non-empty string }` | `RateLimitOptions` |
| `ocelot.route.qos` | `{ "timeoutValue": positive integer, "durationOfBreak": positive integer }` | `QoSOptions` |
| `ocelot.route.cache` | `{ "ttlSeconds": positive integer }` | `FileCacheOptions` |
| `ocelot.route.load-balancer` | `{ "type": non-empty string }` | `LoadBalancerOptions` |
| `ocelot.route.http-handler` | HTTP handler object | `HttpHandlerOptions` |
| `ocelot.route.timeout` | positive integer | `Timeout` |

### Global

| Key | Payload | Ocelot output |
| --- | --- | --- |
| `ocelot.global.base-url` | non-empty string | `GlobalConfiguration.BaseUrl` |
| `ocelot.global.request-id-key` | non-empty string | `GlobalConfiguration.RequestIdKey` |

The Configuration-only Rate Limiting sample is documented in
[`Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/README.md`](../Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/README.md).

Unknown keys and malformed payloads fail configuration building with
`InvalidOperationException`. A key declared for one scope cannot be applied to
another scope.

## Precedence

Configuration is resolved in this order, from lowest to highest precedence:

1. Native Route or global configuration.
2. The Plugin default declared by the Capability schema.
3. The installed Plugin-wide configuration.
4. The per-route resource override.
5. Plugin contributions, applied after the native configuration.

The Plugin default is used only when neither a Plugin-wide configuration nor a
resource override is present. The resource override replaces the Plugin-wide
configuration for that target; it is not merged with it. A Plugin contribution
that maps to a field already present in the native configuration replaces that
field.

## Deterministic Order

Contributions are collected per target and sorted by contribution key, then by
Plugin ID, then by Capability ID, then by declaration order within a Capability.
The output does not depend on Plugin discovery order or capability binding order.

## Canonical Output

Contributed values are written into the typed Ocelot 18 configuration model and
then serialized and canonicalized with the rest of the generated configuration.
The output remains valid Ocelot 18 JSON, and the canonical hash includes the
contributed settings.

## Runtime Extension Separation

This model applies only to Control Plane configuration generation. It does not
carry BitWrite Gateway runtime extension configuration. Runtime extension
settings remain separate from the Ocelot configuration contribution model.

## Configuration Validation

Contribution configuration is validated against the Plugin's declared JSON
Schema before the Capability is invoked. Missing configuration is allowed for
`None` and `Optional` capabilities. Supplied configuration is always validated.
`Required` and `Unspecified` capabilities always validate.

## Conflict Policy

Multiple contributions to the same key are resolved explicitly:

- Identical values are accepted once.
- `Replace` with a different value is a conflict.
- `Merge` recursively combines JSON objects.
- `Merge` accepts overlapping scalar or array values only when they are equal.
- `Merge` rejects overlapping values that differ.
- A conflict fails configuration building with
  `plugin.configuration.contribution.conflict` and names the key, Plugin, and
  Capability identities. Values are not echoed in the diagnostic.

Conflicts are never resolved by silently overwriting a contribution based on
Plugin discovery or capability binding order.
