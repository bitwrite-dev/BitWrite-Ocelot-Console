# BitWrite Official Release Lifecycle Sample

This is a minimal, independently packable Gateway Runtime Plugin. It adds a
PreErrorResponder Middleware marker and participates in the existing
IRuntimePlugin configure/start/stop lifecycle. It intentionally does not
register a Delegating Handler or Authentication Scheme because those Ocelot
registrations are fixed when the Gateway Host is built.

## Build the package from this repository

The SDK packages are produced by the repository build and staged locally.
From the repository root:

    mkdir -p artifacts/packages
    dotnet pack src/BitWrite.OcelotConsole.Plugin.Abstractions/BitWrite.OcelotConsole.Plugin.Abstractions.csproj --configuration Release --output artifacts/packages
    dotnet pack src/BitWrite.OcelotConsole.Gateway.Abstractions/BitWrite.OcelotConsole.Gateway.Abstractions.csproj --configuration Release --output artifacts/packages
    dotnet restore samples/BitWrite.Official.RuntimePlugin/BitWrite.Official.RuntimePlugin.csproj
    dotnet pack samples/BitWrite.Official.RuntimePlugin/BitWrite.Official.RuntimePlugin.csproj --configuration Release --output artifacts/packages

The sample project uses its local NuGet.config to resolve the staged SDK package.
The repository's public-package validation script performs this process using
an isolated temporary package feed.

Inspect the resulting nupkg and confirm it contains:

- bitwrite/manifest.json
- bitwrite/runtime.json
- lib/net10.0/BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample.dll
- lib/net10.0/BitWrite.OcelotConsole.Plugin.ReleaseLifecycleSample.deps.json

The PackageId, package version, Manifest identity, and Runtime entry point are
deliberately explicit and must remain aligned.

## Sign and import

Executable packages must carry a valid NuGet author signature. The official
release process signs the package with the BitWrite Official Publisher
certificate using its private key from the secured signing environment. That
private key must never be copied into this repository, the package, or the
Control Plane. The public trust certificate is product-shipped.

After signing, import the exact nupkg into the Control Plane package store.
Register the Plugin, select it through the normal Activation/configuration
workflow, create and publish a Snapshot, and let every Gateway Node converge
through its existing CurrentVersion / Request Gate activation path.

The automated Runtime integration test creates a short-lived test Code Signing
certificate and signs a package built from this sample's Plugin implementation.
This exercises the same NuGet signature, digest, package inspection, assembly
loading, lifecycle, and dispatch contracts without requiring or exposing the
production signing key. It is not a substitute for a production Official
Publisher signature.
