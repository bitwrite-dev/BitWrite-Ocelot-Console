# Plugin Configuration Schema Validation

## Decision

Configuration Plugins use JSON Schema **draft 2020-12** for configuration
validation. The host implementation uses
[`JsonSchema.Net`](https://www.nuget.org/packages/JsonSchema.Net) `9.7.1`
with `System.Text.Json`.

The schema document must have an object or boolean root. If `$schema` is
omitted, draft 2020-12 is assumed. A schema that declares an unsupported
dialect, cannot be parsed, or does not conform to the draft 2020-12
meta-schema is rejected.

## Validation Points

The same validator is used for:

- Plugin defaults (`ConfigurationSchema.DefaultConfiguration`).
- Plugin-wide configuration stored on the installed Plugin.
- Per-resource overrides, including Route-level Plugin bindings.
- Schema metadata before a schema is used.

The host validates the effective configuration before building a
Snapshot. Invalid JSON or a schema violation fails configuration
building instead of silently dropping the Plugin contribution.

Missing configuration is allowed for capabilities whose
`ConfigurationRequirement` is `None` or `Optional`. When configuration is
supplied, it is validated and rejected if it violates the schema. Required
and unspecified requirements always validate.

## Unknown Properties

Unknown properties follow JSON Schema semantics. They are allowed unless
the Plugin schema sets `additionalProperties: false` (or otherwise
constrains them). Plugins that do not tolerate unknown properties must
declare that explicitly.

The Rate Limiting sample sets `additionalProperties: false` and declares
only the properties its parser consumes.

## Schema References

Each schema is built with a private schema registry. Internal references
such as `#/$defs/name` are supported, and schemas that declare `$id` can
be validated repeatedly without colliding with previously registered
schemas. The host does not fetch remote schemas or resolve external
references; schemas must be self-contained.

## Diagnostics

Validation errors use `DiagnosticStage.ConfigurationValidation` and
include:

- The Plugin ID when known.
- The Capability ID when known.
- A stable diagnostic code.
- A configuration path using the instance JSON Pointer, for example
  `configuration/limit`.
- A message that identifies the failing keyword without echoing
  configuration values.

Invalid schemas use `plugin.configuration.schema.invalid`. Invalid
defaults use `plugin.configuration.default.invalid`. Invalid configuration
values use `plugin.configuration.value.invalid`.

## Scope

This contract validates JSON configuration. It does not make the
top-level Plugin directory scan a package manager, and it does not define
Plugin installation, activation, or runtime availability.
