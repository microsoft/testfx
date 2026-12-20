# Acceptance tests not supported on Helix

The public pipeline runs the Windows and Linux acceptance integration tests on Helix (see
[Acceptance tests in CI](dev-guide.md#acceptance-tests-in-ci) and the
[decision record](decisions/helix-acceptance-tests.md)). A few tests depend on how the Azure Pipelines agents
are set up, so they can't pass on the Helix machines. They are tagged `[TestCategory("NotSupportedOnHelix")]`:

- Helix work items exclude the category (`eng/helix/run-acceptance.py`).
- The Windows and Linux Release legs run it on their agent in **Test acceptance cases not supported on Helix**
  (`eng/pipelines/steps/test-not-supported-on-helix.yml`).

These tests are relocated, not skipped. They report to the build's Tests tab like any other agent test.

## Tagged tests

| Test | Project | What it needs | Helix result |
| --- | --- | --- | --- |
| `DataSourceTests.TestDataSourceFromAppConfig` | MSTest acceptance | The `Microsoft.ACE.OLEDB.12.0` provider, which the Azure Pipelines Windows image installs. | Fails: "provider is not registered on the local machine". |
| `PackagedAppIntegrationTests.DotnetRun_CrossArchitectureApplicationPreservesLaunchProfileArguments` | MSTest acceptance | For its `crossVolume` rows, the system temporary directory and the repository SDK on different volumes, as on the Azure Pipelines Windows agents (both rows pass there). | The two `crossVolume=true` rows are inconclusive because the work item keeps everything on one drive. The other rows pass, but the whole method is tagged because a category can't target individual data rows. |
| `MSBuildTests.RunUsingTestTargetWithNetfxMSBuild` | MTP acceptance | Visual Studio's .NET Framework MSBuild resolving the repository .NET SDK. | Fails on `Windows.Amd64.VS2026.Open` (MSBuild 18.12.2): "Could not resolve SDK … No .NET SDKs were found". |

All three are Windows-only. The Linux leg runs the same step today and reports them as skipped. It exists so that
a future Linux-specific case can be tagged without pipeline changes.

## Investigation so far

- **ACE OLEDB**: an image prerequisite. The provider is a separate redistributable that the Helix Windows images
  don't include.
- **Cross-volume layout**: the work item, payload and temporary directory are all on the same Helix volume.
  Pointing `TEMP` to another drive inside the test isn't possible without a second volume on the machine.
- **Visual Studio MSBuild SDK resolution**:
  - Visual Studio's SDK resolver normally looks for a machine-wide .NET SDK on `PATH`. The agents have one; Helix
    machines only have the SDK staged in the work item. The test now sets `DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR` to
    the repository `.dotnet`.
  - That fixed a local run with every `dotnet` entry removed from `PATH` (Visual Studio 18.14), but not the Helix
    VS2026 queue (MSBuild 18.12.2). The cause on that image isn't isolated yet.

Tests that are skipped on **both** the agents and Helix are out of scope here: the `wasmtime` cases (no pipeline
installs it), and on Windows the browser-wasm cases (no `node`). A parity check against the `main` shards confirmed
that these, the application-model cases gated to their dedicated job, and the OS-conditioned cases behave the same
on Helix.

## Open questions for the Helix team

1. Is there a Windows queue, or a supported work-item setup step, that provides `Microsoft.ACE.OLEDB.12.0`?
2. Can a Windows work item get a temporary directory on a different volume from its payload?
3. Is anything known about Visual Studio 18.12 MSBuild on `Windows.Amd64.VS2026.Open` failing to resolve an SDK
   from `DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR` or a `global.json` `sdk.paths` entry?

## Adding or removing a test

- Tag a test only after showing that it passes on the agent and that the failure is specific to Helix. Add a short
  comment linking this document, and add a row to the table above.
- When a fix lets a test run on Helix, remove its category and its row. If the category becomes empty, remove the
  step: it fails with exit code 8 (zero tests) on purpose, so an empty category is noticed rather than silently
  ignored.
