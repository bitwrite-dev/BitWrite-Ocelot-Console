# BitWrite Consumers Plugin

Official Gateway Runtime Plugin that resolves one Consumer identifier for each incoming request.

## Display icon

The package Manifest declares its optional Control Plane icon using the `icon` field. Use a supported lowercase Lucide icon name (for example, `users`). If omitted or unsupported by the current Dashboard, the default Plugin icon is shown. Arbitrary SVG or external image URLs are not accepted.

## Responsibilities

- Read the Consumer identifier from exactly one configured source: an HTTP request header or an authenticated claim.
- Normalize surrounding whitespace and reject missing, ambiguous, empty, control-character, or overlong identifiers.
- Expose an immutable Consumer context to subsequent middleware in the same Ocelot request branch.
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

The context is stored on the current branch's `HttpContext.Items` using the stable key `BitWrite.ConsumerContext`. The value implements the framework-neutral `IReadOnlyDictionary<string, string>` contract and contains:

- `consumerId`: the normalized Consumer identifier.
- `source`: `Header` or `Claim`.

A downstream Plugin must not reference this Plugin's assembly or cast the value to `ConsumerContext`. Read the shared BCL interface instead:

```csharp
using Microsoft.AspNetCore.Http;

public async Task InvokeAsync(HttpContext context)
{
    if (context.Items.TryGetValue("BitWrite.ConsumerContext", out var value) &&
        value is IReadOnlyDictionary<string, string> consumer &&
        consumer.TryGetValue("consumerId", out var consumerId))
    {
        // Use consumerId for this request branch.
    }

    await _next(context);
}
```

The value is immutable and stored on the branch-local `HttpContext`, not in a singleton, `AsyncLocal`, or shared scoped service. Ocelot Aggregate branches must read their own current `HttpContext.Items`. The middleware is intended for the `PreAuthorization` stage, subject to the published Runtime plan and pipeline-composition contract.

## Installation and package

This project produces an independently installable NuGet Runtime Plugin package. Its package contains `bitwrite/manifest.json`, `bitwrite/runtime.json`, the entry assembly, and its dependency manifest. The package is resolved only when the Plugin is active in the selected Snapshot Plugin Lock.

Executable packages must carry a valid NuGet author signature from a trusted publisher. The production Official Publisher private key must remain in the secured release-signing environment; it must never be copied into this repository or the package. Gateway-side digest, signature, trust, and compatibility verification remain mandatory before loading.

The Gateway Host must not add a ProjectReference to this Plugin or call `AddBitWritePlugin<ConsumersPlugin>()`. Installation and activation use the existing package import, Snapshot, Publication, and Gateway Runtime loading path.

## Compatibility target

- .NET: net10.0
- Ocelot: 20.0.0
