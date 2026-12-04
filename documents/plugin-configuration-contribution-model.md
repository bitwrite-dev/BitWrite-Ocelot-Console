# Plugin Configuration Contribution Model

## Decision

Configuration Plugins contribute Ocelot settings through logical
`ConfigurationContribution` keys. A contribution carries Plugin-specific JSON,
not an Ocelot JSON path. The host maps supported keys to version-specific
Ocelot 18 output.

The contribution model is independent of any single Plugin. More than one
Configuration Plugin can contribute supported settings to the same Route or to
the global configuration without adding a new hard-coded property per Plugin.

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

Unknown keys and malformed payloads fail configuration building with
`InvalidOperationException`. A key declared for one scope cannot be applied to
another scope.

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

This issue defines supported contribution targets and keys only. Deterministic
merge and conflict behavior for multiple contributions to the same key is
defined separately in PE-02.05.
