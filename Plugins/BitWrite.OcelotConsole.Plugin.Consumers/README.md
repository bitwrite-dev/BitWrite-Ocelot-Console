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

The context is stored on the current branch's HttpContext, not in a singleton, AsyncLocal, or shared scoped service. The Consumers middleware is registered at PreAuthorization, so it runs after Ocelot authentication and before authorization.

## Installation

Reference the package from the customer-owned Gateway host and register it explicitly:

```csharp
services.AddBitWritePlugin<ConsumersPlugin>();
```

The Plugin is a Gateway Plugin. It is configured and activated only through the Environment-wide Gateway Plugin settings. It is not Service- or Route-configurable.

## Compatibility

- .NET: net10.0
- Ocelot: 20.0.0
- BitWrite Plugin SDK: 1.0.0
