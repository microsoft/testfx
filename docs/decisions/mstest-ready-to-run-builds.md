# MSTest ReadyToRun builds: research and decisions

## Problem and contract

The MTP startup investigation found that ReadyToRun (R2R) compilation of the
MTP and MSTest assemblies reduced warm startup in a one-test application.
Ordinary builds and CI must be unchanged by default. Do not ship RID-specific
R2R package variants. On 2026-12-10 the maintainer chose a build-time opt-in
that is MSTest-only (other MTP frameworks such as xUnit or TUnit must not get
it) and that invalidates its output when the SDK/toolchain changes.

Selected contract (`EnableMSTestReadyToRun=true` in an MSTest.Sdk project):

- Default off. Only imported by MSTest.Sdk's default MTP runner
  (`ClassicEngine.targets`); VSTest and `PublishAot=true` emit a build error.
  Applies to .NET 6+ test applications; test libraries and .NET Framework are
  unaffected.
- During evaluation (including restore) it sets `PublishReadyToRun=true` when
  unset and `UseCurrentRuntimeIdentifier=true` when no RID is set, because the
  SDK only resolves the Crossgen2 and runtime packs under those conditions
  (see 2026-12-09 probe). Consequences: the build output becomes RID-specific
  (`bin/<config>/<tfm>/<rid>/`) and `dotnet publish` also produces R2R output.
  The user-facing switch is the MSTest property, not `PublishReadyToRun`.
- After `CopyFilesToOutputDirectory` (skipped for design-time builds and
  `dotnet publish`), it runs the SDK's `CreateReadyToRunImages` over the
  publish item list and replaces the IL files in `$(OutDir)` (deleting first,
  so hard/symbolic links into the NuGet cache are never written through).
- Only NuGet package assemblies are compiled; the test assembly and project
  references stay IL, so editing tests adds no R2R work.
- A stamp file records SDK version, RID, Crossgen2/runtime pack versions,
  compiler path and a hash of the resolved package assembly paths; when it
  changes (including a switch to another cached package version, whose DLL may
  predate the existing image), the intermediate `R2R` folder is deleted so
  images are regenerated.
- If the packs are not resolved (for example the user forced
  `PublishReadyToRun=false`), it warns and leaves the IL output.
- It is in MSTest.Sdk rather than MSTest.TestAdapter build files because NuGet
  package targets are not imported during a project's first restore, which
  previously produced `NETSDK1094`.
- Known limitations: it depends on SDK targets that are not a documented
  extension point (`ComputeResolvedFilesToPublishList`,
  `CreateReadyToRunImages`, `_ReadyToRunFilesToPublish`), so a future SDK can
  break it; the fail-soft warning only covers unresolved packs.
- Temp-folder review (2026-12-10): the MSBuild file only reads or writes under
  `$(IntermediateOutputPath)` (stamp file, `R2R` folder) and `$(OutDir)`, both
  inside the project, and never uses `TMP`/`TMPDIR`/`/tmp`. The only temp-folder
  write is the Crossgen2 response file. The SDK's `RunReadyToRunCompiler`
  (a standard MSBuild `ToolTask`, like `csc`) writes it to MSBuild's
  `TempFileDirectory`. On .NET, MSBuild creates that folder with
  `Directory.CreateTempSubdirectory("MSBuildTemp")`: a random name, owner-only
  (`0700`) on Unix, deleted when the build exits. This is the same path every
  `dotnet publish -p:PublishReadyToRun=true` already uses. Before copying, the
  target deletes each destination file in `$(OutDir)`, so it never writes
  through a hard or symbolic link. The acceptance test's generated projects
  live under the repo's `artifacts/tmp`, not the system temp folder.

## Research and experiments

### 2026-12-07 — Existing startup evidence

- A previous local experiment used a one-test MSTest application and 25 warm,
  interleaved runs. Median startup was 656 ms with JIT, 471 ms with only
  `Microsoft.Testing.Platform` precompiled, and 345 ms with
  `Microsoft.Testing.*` and `MSTest*` assemblies precompiled. The whole
  application precompiled measured 351 ms. This was one machine and did not
  measure cold starts or CI tail latency.
- The same experiment measured the core MTP DLL increasing from 1.86 MB to
  3.99 MB when precompiled. Earlier runtime-setting and in-code experiments
  did not show a reliable startup improvement.

### 2026-12-07 — Build integration research

- The MTP package currently imports build-transitive MSBuild targets. The
  `Microsoft.Testing.Platform.MSBuild` package is the existing consumer build
  integration and is transitively referenced by the MSTest adapter.
- The pinned .NET SDK implements R2R through `CreateReadyToRunImages`, using
  `ComputeFilesToPublish` and a runtime-specific Crossgen2 pack. Its normal
  entry point is publishing; setting `PublishReadyToRun` alone does not apply
  images to ordinary `Build` outputs.
- The SDK's compiler uses intermediate `R2R` outputs and incremental inputs
  and outputs. The prototype will call that SDK pipeline after a normal build
  and copy the resulting images to the build output.
- An initial packed-consumer attempt used a package-defined
  `TestingPlatformReadyToRun` property and set `PublishReadyToRun` and
  `UseCurrentRuntimeIdentifier` in the package's `.targets` file. The focused
  test was discovered as `ReadyToRunBuild_IsOptInAndExecutesTests` (UID
  `1b951912-4510-8b56-89c3-aaaffb235944`) and executed against
  `Microsoft.Testing.Platform.MSBuild.3.0.0-dev`
  (SHA-256
  `6BA4BCEF22CC465E2B2150A9CED4381CF93B095A79C2E3BA2A598C7CCFB12A64`).
  It failed with `NETSDK1094` in `ResolveReadyToRunCompilers`: no resolved
  runtime or Crossgen2 pack was available. The binlog showed the R2R properties
  absent from Restore evaluations and true only in the later Build evaluation.
  The package's build-transitive targets therefore ran too late to make the
  initial restore resolve R2R packs and infer the runtime identifier.
- Revised the prototype to use the standard SDK `PublishReadyToRun` and
  `UseCurrentRuntimeIdentifier` properties in the consumer project. Both are
  present during restore, so the SDK resolves the runtime-specific compiler
  packages and the current RID before the package target runs. The package
  target now only runs the R2R image-generation pipeline and copies its outputs
  after Build.
- An alternative is to publish a second output tree and ask users to run that
  tree instead. It avoids adapting the SDK target, but does not optimize the
  normal `dotnet test`/build output and duplicates output layout. The selected
  prototype tests the regular build output.
- No compiler-time, no-op-build, cold-start, or CI measurements had been made
  for this prototype before the packed-consumer validation below.

### 2026-12-07 — Packed consumer and performance measurements

- Final Release packing used `.\build.cmd -pack -c Release -bl` and succeeded
  with zero warnings and zero errors. The consumed package was
  `Microsoft.Testing.Platform.MSBuild.3.0.0-dev.nupkg`
  (SHA-256
  `BFE35CA70D69596DBF0E9289EC38DBB010B371FD8DE093CFAE9A3BDC20B96B22`,
  1,834,395 bytes). The generated consumer's
  `project.assets.json` resolved `Microsoft.Testing.Platform.MSBuild/3.0.0-dev`;
  its recorded package SHA-512 matched the packed file. The disabled consumer
  restored only `net11.0`; the enabled consumer restored `net11.0/win-x64`.
  The generated consumers used the local shipping feed and fresh fixture
  package caches.
- The final focused acceptance command was run with
  `TESTFX_RUN_READY_TO_RUN_TESTS=1`. Separate `--list-tests` discovery
  selected the single source-declared case
  `ReadyToRunBuild_IsOptInAndExecutesTests`:

  ```powershell
  $results = Join-Path (Get-Location).Path 'artifacts\TestResults\Release\acceptance-r2r-final-282aca26cd7c4ca18ccffb36a9e0d70c'
  New-Item -ItemType Directory -Force -Path $results | Out-Null
  $expected = Join-Path $results 'expected-tests.json'
  [System.IO.File]::WriteAllText($expected, '["ReadyToRunBuild_IsOptInAndExecutesTests"]', [System.Text.UTF8Encoding]::new($false))
  $env:TESTFX_RUN_READY_TO_RUN_TESTS = '1'
  $env:Microsoft_Testing_TestInfrastructure_TempDirectory_Cleanup = '0'
  $started = [DateTimeOffset]::UtcNow.ToString('o')
  & .\.dotnet\dotnet.exe test --project test\IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests\Microsoft.Testing.Platform.Acceptance.IntegrationTests.csproj -c Release --no-build --no-restore --filter FullyQualifiedName~MSBuildTests_Test.ReadyToRunBuild_IsOptInAndExecutesTests -p:UsingDotNetTest=true "-p:ArtifactsTestResultsDir=$results" -p:TestRunnerAdditionalArguments= "-bl:$results\execution.binlog" --show-test-results all *> "$results\execution.log"
  $testExit = $LASTEXITCODE
  python .github\skills\testfx-acceptance-validation\scripts\verify_execution.py --trx "$results\Microsoft.Testing.Platform.Acceptance.IntegrationTests_net12.0_x64.trx" --expected-tests $expected --started-after $started --process-exit-code $testExit
  ```

  The outer TRX
  `artifacts\TestResults\Release\acceptance-r2r-final-282aca26cd7c4ca18ccffb36a9e0d70c\Microsoft.Testing.Platform.Acceptance.IntegrationTests_net12.0_x64.trx`
  passed the repository verifier: planned 1, selected 1, executed 1, passed 1,
  failed 0, skipped 0; process exit 0. Both generated net11.0 consumer builds
  ran their `ReadyToRunTest` successfully. The disabled output had no R2R
  managed-native headers and no ReadyToRun targets in its binlog. The enabled
  output had R2R headers for MTP, MSTest, and the test assembly.
- A buildable behavior-removal counterfactual retained the same acceptance
  test and assertions but added `and 'false' == 'true'` to the packed target
  condition, disabling the production behavior. The counterfactual package
  hash was SHA-256
  `9D2D834F40BCC52FF10296E8A12CF191D6416A1DAA056F6AE656720438449992`.
  Its TRX recorded the same test as failed, 1 executed / 1 failed / 0 skipped,
  at `Assert.IsTrue(IsReadyToRun(...Microsoft.Testing.Platform.dll))` on line
  43 (`actual: false`); the outer MTP process exited 2. The source condition
  was restored, the final package was repacked, and the green run above used
  package bits whose SHA-512 matched the final `.nupkg`.
- The final first-build binlogs recorded 5.167 seconds for the disabled
  consumer and 9.298 seconds for the enabled consumer, including restore and
  test execution. The enabled run spent 5.411 seconds in 13 SDK
  `_CreateR2RImages` target executions. These are one-run local timings, not a
  controlled estimate of CI overhead. A subsequent unchanged `dotnet build`
  completed in 0.997 seconds; the SDK reported
  `CreateReadyToRunImages` skipped because it had previously built successfully,
  and the R2R images remained in the output.
- In the generated net11.0/win-x64 output, `Microsoft.Testing.Platform.dll`
  grew from 1,856,512 bytes (IL) to 4,063,232 bytes (R2R), a 2,206,720-byte
  or 118.9% increase. This is consumer output growth, not NuGet package growth:
  no R2R-specific package variant or RID-specific package assets were added.
- Warm test-process startup was measured from the two generated apphosts on
  Windows x64 with .NET 11.0.0 and SDK 12.0.100-alpha.1.26570.125. After three
  warmups per mode, 25 fresh-process pairs were run in alternating order; all
  processes exited 0. Median elapsed time was 1,099.4 ms without R2R and
  707.5 ms with R2R (391.9 ms / 35.6% lower); ranges were 973.9–1,853.4 ms and
  643.6–1,202.5 ms respectively. Raw samples are in
  `artifacts\TestResults\Release\r2r-startup-benchmark-dc5202ea8c2a4fafaa769921e8b74f40.csv`.
  This is one machine and one test app; it measures warm apphost process
  startup, not cold start, `dotnet test` CLI overhead, or CI tail latency.
- The R2R test is intentionally inconclusive unless
  `TESTFX_RUN_READY_TO_RUN_TESTS=1` is set; no pipeline configuration sets that
  variable, and no CI run was performed. Normal builds remain default-off
  because the SDK properties are not set by the package or repository build.
- One earlier focused run passed the test but produced no outer TRX because
  its command blanked `TestingPlatformCommandLineArguments`, disabling the
  standard reporter wiring. The final run retained `UsingDotNetTest=true`
  without blanking those arguments and passed the outer-TRX verifier.

### 2026-12-09 — Independent build opt-in feasibility

- In the repo-pinned SDK `12.0.100-alpha.1.26570.125` (`3654b1a3c5`),
  `Microsoft.NET.Sdk.FrameworkReferenceResolution.targets` passes
  `PublishReadyToRun` to `ProcessFrameworkReferences` as `ReadyToRunEnabled`.
  `RequiresCrossgen2Pack` can request the compiler independently, but the
  framework-dependent build graph does not then expose the runtime-pack items
  required by `ResolveReadyToRunCompilers`.
- An isolated `net11.0`/`win-x64` executable with `SelfContained=false` ran
  `dotnet msbuild Probe.csproj -t:ProcessFrameworkReferences
  -getItem:PackageDownload,RuntimePack,Crossgen2Pack` in four configurations:
  `PublishReadyToRun=false`, the same plus `RequiresCrossgen2Pack=true`, the
  latter plus `RuntimeIdentifiers=win-x64`, and `PublishReadyToRun=true` alone.
  With publishing disabled, the compiler-only switch requested Crossgen2;
  adding `RuntimeIdentifiers` requested the runtime-pack downloads but still
  produced no `RuntimePack` items. Only the publish opt-in produced both
  `Crossgen2Pack` and `RuntimePack` items.
- `Microsoft.NET.CrossGen.targets` also gates `CreateReadyToRunImages` on
  `PublishReadyToRun`, and `ComputeFilesToPublish` invokes the whole publish
  pipeline. A separate flag guarding that call would not eliminate the SDK
  property requirement. A custom compiler pipeline or rewiring SDK-private
  restore/publish targets would require separate compatibility, incrementality,
  and clean-build guarantees across SDK versions and project types. We did not
  find a supported build-only hook in the inspected SDK.

## Alternatives and decision

- **MSTest.Sdk build opt-in `EnableMSTestReadyToRun` (selected 2026-12-10):**
  see the contract above. Chosen over waiting for an SDK-supported build hook
  because the maintainer wants the local edit-run benefit now, and because the
  measured edit-loop cost is negligible when only package assemblies are
  compiled. Reconsider if an SDK update breaks the private target contract,
  or if the SDK adds a supported build-time R2R option.
- **Explicit SDK publish and run (previously selected, superseded):** use
  `PublishReadyToRun` on `dotnet publish` only, then run the published module.
  It does not help the normal build/`dotnet test` loop, and it is available to
  every MTP framework, so it is no longer documented in the MTP package readme.
- **MTP-wide or MSTest.TestAdapter package switch:** rejected. MTP-wide would
  benefit other frameworks, and package build files load too late for the
  first restore.
- **Ship R2R packages:** rejected because it increases package size and
  encodes a target RID into portable library assets.
- **Compile every assembly, including the test assembly:** rejected. The
  earlier experiment showed the same startup (351 ms vs 345 ms for MTP and
  MSTest only), but every test edit would recompile.

## MSTest.Sdk opt-in validation (2026-12-10)

Windows x64, repo SDK `12.0.100-alpha.1.26570.125`, .NET 11.0.0, packages
from `.\build.cmd -pack -c Release` (exit 0, package-shape verifier passed;
final `MSTest.Sdk.5.0.0-dev.nupkg` SHA-256
`20C3D3380325F4A95A71516E65DE405990597B26EB7E66857803BFFD5C687E40`).

| Test / check | Without behavior | With behavior |
| --- | --- | --- |
| `ReadyToRunSdkTests.EnableMSTestReadyToRun_PrecompilesPackageAssembliesOnBuildAndInvalidatesOnToolchainChange` (default build stays IL; opt-in makes MTP, MSTest.TestFramework, MSTest.TestAdapter R2R and the test assembly IL; unchanged rebuild keeps intermediate images; altered stamp recompiles; test host passes 1 test) | Build hook disabled (`AND 'false' == 'true'` on `_MSTestReadyToRunBuild`), repacked: 1 executed, 1 failed at `Assert.IsTrue(IsReadyToRun(Path.Combine(r2rOutput, packageAssembly)))`, exit 2. Invalidation disabled (same guard on `RemoveDir`), repacked: 1 executed, 1 failed at `Assert.IsGreaterThan(firstCompilation, ...)`, exit 2. | Final source repacked: 1 executed, 1 passed, exit 0. |
| Review follow-up: same test with a project reference added to the asset (must stay IL) | Selection ran before the SDK set `PostprocessAssembly`, so project references were not excluded: 1 executed, 1 failed at `Assert.IsFalse(IsReadyToRun(Path.Combine(r2rOutput, "MSTestReadyToRunLibrary.dll")))`, exit 2. | `_MSTestReadyToRunSelectAssemblies` depends on `_ComputeAssembliesToPostprocessOnPublish`; repacked: passes. |
| Review follow-up: `ReadyToRunSdkTests.EnableMSTestReadyToRun_RecompilesWhenSwitchingBetweenCachedPackageVersions` (local package without build assets; both versions restored first, build with 1.0.0, then 2.0.0 via `-p:DependencyVersion`) | Stamp without input paths: the 1.0.0 image was reused and copied over the 2.0.0 DLL; failed at `Assert.AreEqual(new Version(2, 0, 0, 0), ...)`, exit 2. | Stamp includes a hash of resolved package assembly paths; repacked: 2 executed, 2 passed, exit 0. |

Command for each run (after repacking):
`.\.dotnet\dotnet.exe test --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~ReadyToRunSdkTests" --results-directory <dir> --report-trx`.
TRX files are under `artifacts\TestResults\Release\mstest-r2r-{red1,red2,green}-*`.

Scratch `net11.0` MSTest.Sdk consumer (one test, `TestingExtensionsProfile=None`,
isolated `NUGET_PACKAGES`), one run each, warm apphost median of 15 after 3
warmups:

| Mode | First build (incl. restore) | No-op build | Build after editing the test file | Median startup |
| --- | --- | --- | --- | --- |
| Off | 6.80 s | 0.74 s | 0.77 s | 644 ms |
| `EnableMSTestReadyToRun=true` | 20.44 s (includes Crossgen2/runtime pack download into an empty cache) | 0.71 s | 0.81 s | 342 ms |

The opt-in edit build log shows `CoreCompile` ran and every
`_CreateR2RImages` call was skipped as up to date. These are single-machine,
single-run timings.

## Historical publish-workflow validation

- `.\build.cmd -pack -c Release -bl` exited 0 with no warnings or errors. The
  generated `net11.0` test application used `MSTest.Sdk` 5.0.0-dev, MTP
  3.0.0-dev, the repo-pinned SDK and .NET 11.0.0 on Windows x64. It restored
  against the local Release pack with a fresh, isolated `NUGET_PACKAGES`.
  `Microsoft.Testing.Platform.MSBuild.3.0.0-dev.nupkg` SHA-256 was
  `A85A857E59D202EB7E6CD8AE9C97FC00A9220E18A8BE641DFE95B373F20AABC6`;
  the restored SHA-512 matched the pack.
- From the isolated consumer root, using the repo-local `dotnet` with
  `DOTNET_ROOT` and `DOTNET_ROOT_X64` pointing at that installation:

  | Command (excluding artifact logging flags) | Result |
  | --- | --- |
  | `dotnet build .\Tests\Tests.csproj -c Release` | Exit 0; no Crossgen2 in restore assets. Test, MTP, and MSTest assemblies had no managed-native PE headers. |
  | `dotnet publish .\Tests\Tests.csproj -c Release --use-current-runtime --no-self-contained -p:PublishReadyToRun=true -o .\artifacts\r2r\Tests` | Exit 0; each of the three published assemblies had an R2R header. Normal build outputs, including the `win-x64` build output used by publish, remained IL. |
  | `dotnet .\artifacts\r2r\Tests\Tests.dll` | Exit 0; 1 test ran and passed. |
  | `dotnet test --test-modules Tests.dll --root-directory .\artifacts\r2r\Tests --list-tests` | Exit 0; discovered exactly `PublishedTestRuns` in the published DLL. |
  | `dotnet test --test-modules Tests.dll --root-directory .\artifacts\r2r\Tests --results-directory $results -- --report-trx` | Exit 0; published DLL unchanged; TRX reported only `PublishedTestRuns`, passed, with 1 executed and 0 failed/skipped. |
  | `dotnet build .\Tests\Tests.csproj -c Release -p:PublishReadyToRun=true -p:UseCurrentRuntimeIdentifier=true` | Exit 0; all three normal build assemblies remained IL even with publish properties set. |

- The initial verification script stopped after a successful build because
  its PE reader resolved relative paths against the wrong working directory.
  Resolving absolute paths let the same build outputs pass the checks.
  Local logs, restore assets, package hashes, and TRX are under
  `artifacts\TestResults\Release\r2r-publish-6e4a4ccd0b6045fa9e42eae541940d9f`.
  No new shipping behavior or regression test is introduced. This run did not
  measure startup, run CI, or cover other SDK/TFM/RID or Native AOT combinations.

## Historical prototype validation

| Requirement / risk | Automated E2E evidence | Rendered check / gap |
| --- | --- | --- |
| Default-off does not add R2R work or change ordinary output | Packed net11.0 consumer with no R2R properties: no RID-specific assets, no R2R headers, and no ReadyToRun targets. | Nonvisual build contract; verified locally. |
| Opt-in precompiles and the consumer executes | Packed net11.0/win-x64 consumer; MTP, MSTest, and test assemblies have R2R headers; its named test passes in TRX. | Nonvisual command-line host; no layout change. |
| Incremental reuse and CI cost guard | Second build retained R2R outputs and skipped the SDK image-generation target. Properties remain default-off; no CI opt-in was added. | One local no-op timing; CI execution and costs remain unmeasured. |
| Native AOT compatibility | Target statically excludes `PublishAot`; no Native AOT consumer was built or executed. | Native AOT end-to-end compatibility remains unverified. |

Source state at investigation start: clean worktree at
`32d82f9d62c8c376cff560ac5e68adcefb5d6ef5`. These results describe the discarded
local prototype, not the shipping target or current package documentation.

### Historical test-value evidence

| Contract / test case | Counterfactual | Without behavior | Correct implementation | Evidence / gap |
| --- | --- | --- | --- | --- |
| Opt-in build emits and executes R2R consumer output / `ReadyToRunBuild_IsOptInAndExecutesTests` | Target-disabled package condition `and 'false' == 'true'`; package SHA-256 `9D2D834F40BCC52FF10296E8A12CF191D6416A1DAA056F6AE656720438449992` | Executed: same outer test failed at line 43 because `Microsoft.Testing.Platform.dll` had no managed-native header; 1 executed, 1 failed, 0 skipped; outer exit 2. | Executed: test passed after restoring and repacking the target; 1 selected, 1 executed, 1 passed, 0 skipped; outer exit 0. | Final package SHA-256 `BFE35CA70D69596DBF0E9289EC38DBB010B371FD8DE093CFAE9A3BDC20B96B22`; final outer TRX and test logs are under `artifacts\TestResults\Release\acceptance-r2r-final-282aca26cd7c4ca18ccffb36a9e0d70c`. |
| Default-off and incremental reuse | The same test checks no R2R headers without properties and checks outputs after an unchanged second build. | Executed: default-off output remained IL-only and the disabled build log had no ReadyToRun targets. | Executed: opt-in outputs remained R2R after the no-op build; SDK image generation was skipped. | Build timing and warm-start samples are one-machine measurements; cold start, CI, other OS/TFM/RID, and Native AOT remain unverified. |

## Open questions

- A supported .NET SDK build-time R2R entry point would remove the dependency
  on SDK targets that are not a documented extension point; request it from
  the SDK team.
- Not validated: Linux/macOS, Arm64, multi-targeted projects, Visual Studio
  builds and debugging, cold starts, and the original telemetry chart's
  P95/P99 cases. The VSTest/NativeAOT build errors were added without a
  dedicated test.
