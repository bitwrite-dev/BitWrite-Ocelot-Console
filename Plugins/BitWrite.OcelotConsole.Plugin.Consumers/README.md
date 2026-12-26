# BitWrite Consumers Plugin

Official Gateway Runtime Plugin that resolves one Consumer identifier for each incoming request.

## Responsibilities

- Read the Consumer identifier from exactly one configured source: an HTTP request header or an authenticated claim.
- Normalize surrounding whitespace and reject missing, ambiguous, empty, control-character, or overlong identifiers.
- Expose an immutable ConsumerContext to subsequent middleware in the same Ocelot request branch.
- Fail closed with HTTP 401 when the configured identity cannot be resolved.

This Plugin identifies a Consumer; it does not authenticate credentials, check a Consumer registry, authorize access, or implement rate limiting.

When using the header source, the configured header must be set or overwritten by a trusted ingress/API gateway. A client-supplied header is not proof of identity by itself. Prefer the claim source when an upstream authentication handler establishes a trusted authenticated principal.

## Configuration

Choose exactly one source.

Header:

```json
{
  "source": "Header",
  "headerName": "X-Consumer-Id"
}
```

Authenticated claim:

```json
{
  "source": "Claim",
  "claimType": "sub"
}
```

Claim matching is ordinal and case-sensitive. The claim must belong to an authenticated ClaimsIdentity on HttpContext.User; this Plugin does not perform authentication.

See configuration.schema.json and configuration.default.json.

## Reading the resolved Consumer from another Runtime Plugin

A downstream middleware component can read the value from its current HttpContext:

```csharp
using BitWrite.OcelotConsole.Plugin.Consumers;

public async Task InvokeAsync(HttpContext context)
{
    ConsumerContext? consumer = context.GetConsumerContext();

    if (consumer is not null)
    {
        string consumerId = consumer.ConsumerId;
    }

    await _next(context);
}
```

The context is stored on the current branch's HttpContext, not in a singleton, AsyncLocal, or shared scoped service. The middleware is intended for the PreAuthorization stage, subject to the final Runtime loading and pipeline-composition contract.

## Installation status

This project is an implementation sample of a Gateway Plugin, not yet an installable/deployable package.

The approved architecture requires independent Package Resolution and Runtime Loading. The physical package format, entry-point contract, trusted distribution source, package verification, and loading strategy remain under design. Do not add a ProjectReference to a Gateway Node or register this Plugin through `AddBitWritePlugin<TPlugin>()`.

## Compatibility target

- .NET: net10.0
- Ocelot: 20.0.0

These are the current implementation targets, not a finalized package compatibility contract.
