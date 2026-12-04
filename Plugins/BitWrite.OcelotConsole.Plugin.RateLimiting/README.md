# Rate Limiting Configuration Plugin sample

This sample is a **Configuration-only** Plugin. It contributes Ocelot 18
`RateLimitOptions` during configuration generation and does not run any code in
the gateway.

It does **not** provide Consumer-aware partitioning or custom runtime rate
limiting policies. Those require a Gateway Runtime capability, which this sample
does not declare.

## Public contracts

The project references only public Plugin SDK projects:

- `BitWrite.OcelotConsole.Plugin.Abstractions`
- `BitWrite.OcelotConsole.Plugin.Configuration`

It does not reference Domain, Infrastructure, or legacy `IOcelotPlugin`
contracts.

## Manifest

| Property | Value |
| --- | --- |
| Plugin ID | `plugin-rate-limiting` |
| Category | `Configuration` |
| Capability ID | `plugin-rate-limiting` |
| Capability type | `ConfigurationContribution` |
| Host | `ControlPlane` |
| Configuration requirement | `Optional` |
| Supported scope | `Route` |
| Contribution key | `bitwrite.rate-limiting` |

The category is derived from the capability host. Because the only capability
targets the Control Plane, the Plugin is classified as `Configuration`, not
`Runtime` or `Hybrid`.

## Configuration

The route-scoped schema accepts:

| Field | Type | Rules |
| --- | --- | --- |
| `limit` | integer | Required, minimum `1` |
| `period` | string | Required, one of `Second`, `Minute`, `Hour`, `Day` |

Unknown properties are rejected because the schema sets
`additionalProperties: false`.

Default configuration:

```json
{
  "limit": 100,
  "period": "Minute"
}
```

Example plugin-wide configuration:

```json
{
  "limit": 250,
  "period": "Hour"
}
```

Example route override:

```json
{
  "limit": 10,
  "period": "Second"
}
```

A route override takes precedence over the installed Plugin configuration.

## Generated Ocelot 18 output

For the configuration `{"limit":42,"period":"Hour"}`, the generated route
contains:

```json
{
  "rateLimitOptions": {
    "enableRateLimiting": true,
    "period": "Hour",
    "limit": 42
  }
}
```

Ocelot performs the rate limiting. The Plugin only supplies the configuration.

## Validation

The host validates the effective configuration against the schema before the
contribution runs. Missing or invalid values produce validation diagnostics, for
example:

- `configuration/limit` when `limit` is missing, not an integer, or less than `1`.
- `configuration/period` when `period` is missing or outside the allowed values.
- `configuration/<property>` when an unknown property is supplied.

The contribution also returns an error diagnostic instead of silently omitting
invalid settings.

## Build and test

From the repository root:

```bash
dotnet build Plugins/BitWrite.OcelotConsole.Plugin.RateLimiting/BitWrite.OcelotConsole.Plugin.RateLimiting.csproj
dotnet test tests/BitWrite.OcelotConsole.Infrastructure.Tests/BitWrite.OcelotConsole.Infrastructure.Tests.csproj --filter "FullyQualifiedName~Plugins"
```

## Related documentation

- `documents/plugin-configuration-contribution-model.md`
- `documents/plugin-configuration-schema-validation.md`
- `documents/BitWrite-Plugin-Ecosystem-Architecture-and-Implementation-Blueprint.md`
