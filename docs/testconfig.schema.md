# testconfig.json JSON schema

> **Current implementation note (2026-10-09):** The scoped MSTest source audit found that
> `mstest:execution:treatDiscoveryWarningsAsErrors` defaults to **true**; the JSON schema description
> has been corrected accordingly. Timeout and diagnostic-capture topics were compared with current
> parsers/writer and existing tests; MTP-owned configuration sections are outside this MSTest audit.
> See [MSTEST-013](specifications/mstest.md#mstest-013--mstest-settings-have-an-explicit-format-boundary),
> [MSTEST-015](specifications/mstest.md#mstest-015--outcome-defaults-are-not-discovery-inclusion-rules)
> and [MSTEST-020](specifications/mstest.md#mstest-020--assertion-diagnostic-snapshots-are-opt-in-and-bounded).
> Editor schema validation is not proof of runtime execution; no tests were executed.

[`testconfig.schema.json`](./testconfig.schema.json) is the JSON Schema (draft-07) for the
`testconfig.json` configuration file consumed by Microsoft.Testing.Platform (MTP) and MSTest.

It covers:

- the MSTest section (`mstest:*` — `timeout`, `execution` (including `orderTestsByNameInClass`),
  `parallelism`, `output`, `deployment`, `assemblyResolution`);
- the Microsoft.Testing.Platform host section (`platformOptions:*`);
- the `environmentVariables` section;
- passive environment variable defaults under `environmentVariableDefaults`;
- passive command-line option argument defaults under `commandLineOptionDefaults`.

The schema is the source for IDE auto-completion and validation when authoring `testconfig.json`.

## Migrating from runsettings

For MSTest on Microsoft.Testing.Platform, prefer `testconfig.json` (or
`<AssemblyName>.testconfig.json`) for new configuration. Passing `--settings`
produces an advisory warning once per test host, during discovery or execution.
Existing runsettings support and configuration precedence are unchanged; the
warning does not make the run fail. JSON-only runs do not produce this warning.

See [MSTest configuration](https://learn.microsoft.com/dotnet/core/testing/unit-testing-mstest-configure)
for the supported settings. Translate the settings rather than merely renaming
the XML file. This recommendation does not apply to VSTest, which continues to
use `.runsettings`, or imply that another framework's custom runsettings sections
have JSON equivalents.

For modern .NET runs with deployment enabled but no deployment items, MSTest creates per-run result
directories by default. To restore the v4 behavior and use the test assembly directory for these
properties, set `mstest:deployment:createDirectoriesWithoutDeploymentItems` to `false`:

```json
{
  "mstest": {
    "deployment": {
      "createDirectoriesWithoutDeploymentItems": false
    }
  }
}
```

The equivalent `.runsettings` entry is
`<MSTest><CreateDeploymentDirectoriesWithoutDeploymentItems>false</CreateDeploymentDirectoriesWithoutDeploymentItems></MSTest>`.
This compatibility setting does not affect runs with deployment items or .NET Framework runs.

## Referencing the schema

Editors that honor [SchemaStore](https://www.schemastore.org) (Visual Studio, VS Code, Rider, …)
pick the schema up automatically once the SchemaStore catalog entry below is published, because the
file is named `testconfig.json` (or `<AssemblyName>.testconfig.json`).

You can also opt in explicitly by adding a `$schema` property to your file:

```json
{
  "$schema": "https://raw.githubusercontent.com/microsoft/testfx/main/docs/testconfig.schema.json",
  "mstest": {
    "parallelism": {
      "enabled": true,
      "scope": "method"
    }
  }
}
```

## Publishing to SchemaStore

SchemaStore does not need to host the schema body — it can reference a schema hosted in this
repository. To register the schema, open a PR against
[`SchemaStore/schemastore`](https://github.com/SchemaStore/schemastore) that adds the following
entry to the `schemas` array in
[`src/api/json/catalog.json`](https://github.com/SchemaStore/schemastore/blob/master/src/api/json/catalog.json)
(entries are kept alphabetically by `name`):

```json
{
  "name": "MSTest testconfig.json",
  "description": "Configuration file for MSTest and Microsoft.Testing.Platform.",
  "fileMatch": ["testconfig.json", "*.testconfig.json"],
  "url": "https://raw.githubusercontent.com/microsoft/testfx/main/docs/testconfig.schema.json"
}
```

SchemaStore also runs the schema through its own test suite, so keep the file valid draft-07 and
make sure the sample `testconfig.json` files in the repo continue to validate.

### Assertion failure diagnostics

Set `mstest:execution:captureAssertionFailureDiagnostics` to `true` to attach a bounded JSON
diagnostic artifact to a failed test for each of its first three assertion failures. Each artifact
records the assertion message and comparison values, managed stack frames, other tests running
concurrently in the same test host, runtime and operating-system details, current cultures, test-host
CPU and memory measurements, process I/O where the operating system exposes it, and free/total space
for the result volume. On Windows, process I/O includes file, pipe, console, network, and device
transfers; on Linux it uses `/proc/self/io` `rchar`/`wchar`, so these values are intentionally labeled
as process I/O rather than disk-only I/O. The report contract and SchemaStore registration entry are
documented in [`mstest-assertion-failure-state.schema.md`](./mstest-assertion-failure-state.schema.md).

```json
{
  "mstest": {
    "execution": {
      "captureAssertionFailureDiagnostics": true
    }
  }
}
```

The equivalent legacy `.runsettings` entry is:

```xml
<RunSettings>
  <MSTest>
    <CaptureAssertionFailureDiagnostics>true</CaptureAssertionFailureDiagnostics>
  </MSTest>
</RunSettings>
```

Capture is disabled by default. A snapshot created for an assertion that the test catches is deleted
when the test ultimately passes. The artifact can contain source paths, test names, assertion values,
and process metadata, so CI systems should apply appropriate access and retention controls.

This initial capture uses in-process stack inspection, so it records frame identities and source
locations but not local-variable values. The assertion hook runs before stack unwinding and is the
integration point for a future out-of-process debugger provider that can add bounded locals and
object expansion. Capture is currently skipped on UWP, WinUI, browser/WASI, and when runtime code
generation is unavailable, such as NativeAOT.

Assertions raised from work queued without flowing `ExecutionContext` are not captured because
neither the active diagnostic scope nor `TestContext.Current` can be attributed safely on that
worker.

### Preloading referenced assemblies

Set `mstest:execution:preloadReferencedAssemblies` to `true` to load direct and transitive
dependencies before MSTest announces the first test in a source. By default MSTest does not
perform this walk. Dependencies not already loaded by discovery or the host may then load during a test.
Preloading does not warm up methods or change how MSTest measures duration.

```json
{
  "mstest": {
    "execution": {
      "preloadReferencedAssemblies": true
    }
  }
}
```

The equivalent legacy `.runsettings` entry is:

```xml
<RunSettings>
  <MSTest>
    <PreloadReferencedAssemblies>true</PreloadReferencedAssemblies>
  </MSTest>
</RunSettings>
```

Preloading is disabled by default. MSTest resolves references by name, skipping framework and
test-platform libraries; it does not scan the output directory for DLLs. Load failures are traced
and the walk checks for cancellation between loads. Enabling the setting can increase startup time
and lock otherwise-unused files. It is ignored, with a warning, on classic UWP and on .NET runtimes
without dynamic code support (such as Native AOT). See
[`decisions/mstest-assembly-preload.md`](./decisions/mstest-assembly-preload.md) for the design and its
limits.

## How versioning works

There are two layers of versioning to keep in mind:

1. **The schema dialect** — declared by the top-level `$schema` keyword inside
   `testconfig.schema.json` (currently `http://json-schema.org/draft-07/schema#`). SchemaStore
   recommends draft-07 for the broadest editor support; only change it if every consuming editor
   supports the newer dialect.

2. **The schema content** — `testconfig.json` is **not** itself versioned (there is no `version`
   key in the file). Because the URL referenced by SchemaStore points at the `main` branch, the
   schema is **evolved in place**: when a new `mstest:*` or `platformOptions:*` key ships, update
   `testconfig.schema.json` in the same PR and the change is live for everyone as soon as it merges
   to `main`. No SchemaStore change is required for content updates — only the one-time catalog
   registration above.

   This "rolling latest" model is the norm for configuration schemas whose options only grow and
   stay backward compatible. If we ever needed to expose multiple frozen versions side by side,
   SchemaStore supports a `versions` object in the catalog entry that maps a version string to a
   pinned schema URL, for example:

   ```json
   "versions": {
     "v4": "https://raw.githubusercontent.com/microsoft/testfx/main/docs/testconfig.schema.json"
   }
   ```

   We do not use that today; the single rolling `main` URL is sufficient.

## Keeping the schema in sync

The schema must track the keys actually read by the configuration parsers. The source of truth is:

- `MSTestSettings.SetSettingsFromConfig` and the `Parse*Setting` helpers in
  [`src/MSTest/MSTestAdapter.PlatformServices/MSTestSettings.Configuration.cs`](../src/MSTest/MSTestAdapter.PlatformServices/MSTestSettings.Configuration.cs);
- `MSTestAdapterSettings.ToSettings(IConfiguration)` and `ReadAssemblyResolutionPath` in
  [`src/MSTest/MSTestAdapter.PlatformServices/Services/MSTestAdapterSettings.cs`](../src/MSTest/MSTestAdapter.PlatformServices/Services/MSTestAdapterSettings.cs);
- `RunConfigurationSettings.SetRunConfigurationSettingsFromConfig` in
  [`src/MSTest/MSTestAdapter.PlatformServices/RunConfigurationSettings.cs`](../src/MSTest/MSTestAdapter.PlatformServices/RunConfigurationSettings.cs);
- `PlatformConfigurationConstants` in
  [`src/MTP/Microsoft.Testing.Platform/Configurations/PlatformConfigurationConstants.cs`](../src/MTP/Microsoft.Testing.Platform/Configurations/PlatformConfigurationConstants.cs).

When you add, rename, or remove a configuration key in any of those, update
`testconfig.schema.json` in the same change.

## Value constraints worth calling out

### `timeout:*` keys must be strictly positive

The `mstest:timeout:*` keys (`test`, `assemblyInitialize`, `assemblyCleanup`, `classInitialize`,
`classCleanup`, `testInitialize`, `testCleanup`, `globalTestInitialize`, `globalTestCleanup`) are
timeouts expressed in **milliseconds** and must
be a **strictly positive integer** (`>= 1`). This is enforced identically by both the
`testconfig.json`/JSON parser (`ParseTimeoutSetting`) and the legacy `.runsettings` XML parser, so
behavior is the same across formats and matches the schema's `"minimum": 1`.

A value of `0` (or any negative number) is **not** a valid timeout. It does not mean "disable the
timeout" — instead it is rejected, a warning is logged, and the key is ignored:

```text
Invalid value '0' for runsettings entry 'timeout:test'. The timeout must be a strictly positive
integer (in milliseconds); a value of 0 or less is not allowed. Omit the entry to use the default
(no timeout). The setting will be ignored.
```

> **Note on the warning text:** when the value comes from `testconfig.json`, the warning currently
> reports the key **without** the `mstest:` prefix (for example `timeout:test`, not
> `mstest:timeout:test`). When correlating a warning with your `testconfig.json`, mentally prepend
> `mstest:` — the JSON key you actually set is `mstest:timeout:test`. The `.runsettings` XML parser
> reports the corresponding element name instead (for example `TestTimeout`).

To run without a timeout, **omit the key** rather than setting it to `0`; absence of the key already
means "no timeout" (the internal default). Because an explicit `0` would be redundant with omitting
the key, it is treated as invalid input to surface likely mistakes (for example, a templated value
that resolved to `0`).

### Global test fixture timeouts fall back to the per-test keys

`[GlobalTestInitialize]` and `[GlobalTestCleanup]` methods honor their own dedicated
`timeout:globalTestInitialize` / `timeout:globalTestCleanup` keys (RunSettings XML:
`GlobalTestInitializeTimeout` / `GlobalTestCleanupTimeout`). When a dedicated key is **not** set,
they fall back to the corresponding per-test `timeout:testInitialize` / `timeout:testCleanup` key so
existing configurations keep applying. As always, a method-level `[Timeout(...)]` attribute takes
precedence over any config value.
