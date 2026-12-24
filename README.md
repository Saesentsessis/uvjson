<div align="center">
    <h1>Unity Validator for JSON</h1>

[![OpenUPM](https://img.shields.io/npm/v/com.saesentsessis.uvjson?label=OpenUPM&registry_uri=https://package.openupm.com&labelColor=333A41 'OpenUPM package')](https://openupm.com/packages/com.saesentsessis.uvjson/)
[![Unity Editor](https://img.shields.io/badge/Editor-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Editor supported')](https://unity.com/releases/editor/archive)
[![Unity Runtime](https://img.shields.io/badge/Runtime-X?style=flat&logo=unity&labelColor=333A41&color=2A2A2A 'Unity Runtime supported')](https://unity.com/releases/editor/archive)
[![Tests Passed](https://github.com/Saesentsessis/uvjson/actions/workflows/release.yml/badge.svg 'Tests Passed')](https://github.com/Saesentsessis/uvjson/actions/workflows/release.yml)<br/>
[![Releases](https://img.shields.io/github/release/Saesentsessis/uvjson.svg)](https://github.com/Saesentsessis/uvjson/releases)
[![Stars](https://img.shields.io/github/stars/Saesentsessis/uvjson 'Stars')](https://github.com/Saesentsessis/uvjson/stargazers)
[![License](https://img.shields.io/github/license/Saesentsessis/uvjson?label=License&labelColor=333A41)](https://github.com/Saesentsessis/uvjson/blob/main/LICENSE)

</div>

**UVJSON** is a performance-first, unity native, burst compiled JSON schema validator with
custom, compact validation format.

## The Problem & The Solution

## Core Features

## Quick Start

## Usage Guide

### Custom JsonSchema format

A package provides to the user with a custom JSON schema format, that represents a small
subset of JSON features, including `number`, `decimal`, `string`, `null`, `bool`, `array []`,
`object {}` types, with a few filtering options.

### Optional: input prefetch

Define `UNITY_BURST_EXPERIMENTAL_PREFETCH_INTRINSIC` in *Project Settings > Player > Scripting Define Symbols*
to let validation prefetch its input 2 KB ahead. Burst keeps its prefetch intrinsic behind that define, so the
package can't enable it on its own. On an i5-11400F (AVX2) it made structural validation of large inputs 2-5%
faster and schema validation 0-3%; documents under 2 KB aren't affected.

## Requirements

- Unity **2022.3** or newer
- [`com.unity.collections`](https://docs.unity3d.com/Packages/com.unity.collections@latest) **2.1.4** or newer
- [`com.unity.burst`](https://docs.unity3d.com/Packages/com.unity.burst@latest) **1.8.25** or newer
- *optional* [`com.mackysoft.serializereference-extensions`](https://github.com/mackysoft/Unity-SerializeReferenceExtensions) **2.1.0** or newer

## Installation

### Method 1: OpenUPM (Recommended)

You can install this package via the [OpenUPM](https://openupm.com/) CLI:

```bash
openupm add com.saesentsessis.uvjson
```

Or manually add the scoped registry to your `Packages/manifest.json`:

```json
{
  "dependencies": {
    "com.saesentsessis.uvjson": "0.1.0"
  },
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
        "com.saesentsessis"
      ]
    }
  ]
}
```

The package itself needs nothing else. To build schemas in the Inspector instead of writing `.uvjsonschema` files,
install `com.mackysoft.serializereference-extensions` first, then import the **Inspector Authoring** sample from the
package's *Samples* tab in the Package Manager.

```json
{
  "dependencies": {
     "com.saesentsessis.uvjson": "0.1.0",
     "com.mackysoft.serializereference-extensions": "2.1.0"
  },
  "scopedRegistries": [
    {
      "name": "OpenUPM",
      "url": "https://package.openupm.com",
      "scopes": [
         "com.saesentsessis", 
         "com.mackysoft"
      ]
    }
  ]
}
```

### Method 2: Unity package installer

1. Download the latest `.unitypackage` from [GitHub Releases page](https://github.com/Saesentsessis/uvjson/releases).
    - _Direct Link:_ [Unity-Validator-for-JSON-Installer.unitypackage](https://github.com/Saesentsessis/uvjson/releases/download/0.1.0/Unity-Validator-for-JSON-Installer.unitypackage)
2. Import the downloaded package into your Unity project.
3. The installer will automatically configure OpenUPM in your `manifest.json` file and install the package dependencies.

### Method 3: Install via Git URL

In Unity, open *Window > Package Manager*, choose *+ > Add package from git URL...* and enter:

```
https://github.com/Saesentsessis/uvjson.git?path=/uvjson/Assets/root
```

Append `#<tag>` (for example `#0.1.0`) to pin a release. `com.unity.burst` and `com.unity.collections`
are resolved from the Unity registry.

## ToDo List

- [ ] Stack based json parser instead of recursive one.
- [ ] Rewrite Json parser from per-char to a block-scan based one.
- [ ] Rewrite decimal number parsing into a vectorized form.
- [ ] Full test coverage over the json validation and json schema validator.
- [ ] Full test coverage over the number parsing and validation.
- [ ] Schema generation from plain C# classes.
- [ ] Burst compiled function API for validation.
- [ ] Batched jobs and burst compiled function API for validation.
- [ ] Reduce native allocation count on schema validation.

## License

Licensed under the [MIT License](./LICENSE).
