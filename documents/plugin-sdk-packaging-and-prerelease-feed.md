# Plugin SDK Packaging and Prerelease Feed Workflow

| Field | Value |
| --- | --- |
| Scope | PE-01.07 (#777) |
| Status | Implemented for preview packages |
| Related | ADR-0001, PE-07.08 (#819) |

## Package set

The current public packages are:

| Package | Version source | Notes |
| --- | --- | --- |
| `BitWrite.OcelotConsole.Plugin.Abstractions` | `BitWritePluginSdkVersion` | Root Plugin contract package |
| `BitWrite.OcelotConsole.Plugin.Configuration` | `BitWritePluginSdkVersion` | Depends on `Plugin.Abstractions` |
| `BitWrite.OcelotConsole.Gateway.Abstractions` | `BitWritePluginSdkVersion` | Depends on `Plugin.Abstractions` |
| `BitWrite.OcelotConsole.SDK` | Package project | Management API client, independently versioned |

`BitWrite.OcelotConsole.Gateway.Ocelot` is not part of this preview package set. It belongs to PE-03.02.

## Versioning

- Plugin authoring packages share `BitWritePluginSdkVersion` from `Directory.Build.props`.
- The SDK package keeps its independent version because it is not a Plugin authoring contract.
- Preview versions use NuGet prerelease syntax, currently `1.0.0-preview.1`.
- A stable `1.0.0` release requires package review and the release gates in PE-07.08.
- ADR-0001 remains authoritative for compatibility ranges after the stable release.

## Local pack and validation

Pack and validate the public packages with:

```bash
bash eng/validate-public-packages.sh
```

The script:

1. Packs every public package as `.nupkg` and `.snupkg`.
2. Rejects internal product assemblies, source files, and unexpected package content.
3. Checks README, XML documentation, portable PDB, dependency, and version consistency.
4. Restores and builds the Plugin samples from the freshly packed artifacts in a clean temporary directory.
5. Restores and builds a clean SDK consumer from the freshly packed SDK artifact.

The local sample feed remains `artifacts/packages`, which is ignored by Git. Do not commit packed artifacts.

## CI workflow

The required `.NET CI` workflow runs `eng/validate-public-packages.sh` on every pull request and push to `develop` or `main`. A package change is therefore validated even when no release tag exists.

The release workflow is triggered only by pushes to `develop`, `main`, or `v*` tags. Pull requests cannot publish packages. On a tag push, the release tag must match `BitWritePluginSdkVersion`; the workflow validates the public packages before packing them. It pushes both `.nupkg` and `.snupkg` files with `--skip-duplicate`.

## Prerelease feed workflow

1. Merge package changes to `develop` only after the required CI checks pass.
2. Create a prerelease tag such as `v1.0.0-preview.1`.
3. Let the release workflow pack and push the public packages and symbols.
4. Validate installation from the prerelease feed using a clean external consumer.
5. Do not move or overwrite a published prerelease version. Publish a new `preview.N` version instead.

Stable publishing, provenance, signing, and the full release checklist remain with PE-07.08 and the related security tasks. This document defines the preview package feed workflow only.
