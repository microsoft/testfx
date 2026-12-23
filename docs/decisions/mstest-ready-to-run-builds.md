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
- `MSTestReadyToRunScope` (added 2026-12-21) chooses which package assemblies:
  `Core` (default) compiles only those from `Microsoft.Testing.Platform`,
  `MSTest.TestFramework` and `MSTest.TestAdapter` (4 Crossgen2 runs in a default
  consumer); `All` compiles every package assembly (about 50 runs). Any other
  value is a build error. Assemblies left as IL are excluded by file name
  through `PublishReadyToRunExclude` and are still passed to Crossgen2 as
  references. `dotnet publish` is unaffected by the scope: it follows the SDK's
  ReadyToRun settings, which by default compile every assembly, including the
  test assembly and project references. The build-time step always compiles one image per assembly:
  it turns `PublishReadyToRunComposite` off because the SDK ignores the
  exclusions in composite mode (see review round 3 below), and discards the
  images that a composite `dotnet publish` left in the shared intermediate
  folder (review round 5).
  `dotnet msbuild -t:Publish` without `-p:_IsPublishing=true` runs the
  build-time step first and publishes its images.
- A stamp file records SDK version, RID, Crossgen2/runtime pack versions,
  compiler path and a hash of the resolved paths of the package assemblies that
  are compiled; when it changes (including a switch to another cached package
  version, whose DLL may predate the existing image, or a change of scope), the
  intermediate `R2R` folder is deleted so images are regenerated. Switching the
  scope back also restores the IL copies of the assemblies that are no longer
  compiled.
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
  or if the SDK adds a supported build-time R2R option. Since 2026-12-21 the
  default scope is `Core`; see [Core scope implementation](#core-scope-implementation-2026-12-21).
- **Explicit SDK publish and run (previously selected, superseded):** use
  `PublishReadyToRun` on `dotnet publish` only, then run the published module.
  It does not help the normal build/`dotnet test` loop, and it is available to
  every MTP framework, so it is no longer documented in the MTP package readme.
- **MTP-wide or MSTest.TestAdapter package switch:** rejected. MTP-wide would
  benefit other frameworks, and package build files load too late for the
  first restore.
- **Ship R2R packages:** rejected on 2026-12-10 because of package size and
  portability concerns. The [producer-side experiment](#producer-side-nuget-experiment-2026-12-20)
  below keeps the portable library intact and measures the cost of extra assets.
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

## Producer-side NuGet experiment (2026-12-20)

**Yes, ordinary builds can use precompiled packages without running Crossgen2
on the consumer's machine.** One `linux-x64` set per target framework worked
on both Debian and Alpine. The tradeoff was a 2.51x download for the three
packages for just two RIDs. This revisits the packaging alternative, not the
default-off decision. The baseline is the Release shipping layout at
`afe8d8dcfa9e4ce40dcc0139f077db6445ebba88` (MSTest `5.0.0-dev`, MTP `3.0.0-dev`).

The producer owns the images; NuGet and the host must select them without
changing the compile surface. Compare a single MTP package with a group of
MSTest and MTP packages, normal IL, the SDK opt-in and an explicit publish.
Keep the test itself IL for the package cases. Check the real test process,
not just the archive: test identity, outcome, loaded assembly location, JIT
work and elapsed time. Check unmatched RIDs and a newer runtime separately.
The test process owns the run and exits; no new protocol, cancellation path,
reporter or orchestration is involved.

The [SDK discussion](https://github.com/dotnet/sdk/issues/33723#issuecomment-1617086864)
warns that a loadable assembly need not have usable native code.
[NuGet's managed runtime asset rules](https://learn.microsoft.com/nuget/create-packages/native-files-in-net-packages#understanding-nuget-package-asset-selection)
and the [.NET host's RID selection](https://learn.microsoft.com/dotnet/core/compatibility/deployment/8.0/rid-asset-list)
are independent of that check.

### First experiment: one TFM is not enough

In a private copy of each unsigned package, we retained `lib/` and added only
`runtimes/{win-x64,linux-x64}/lib/net10.0/`. A normal portable build worked.
So did an explicit `linux-musl-x64` restore, which chose `linux-x64`, and
`linux-arm64`, which chose the original IL (build only). But a **net11.0**
project compiled against `lib/net11.0` and ran the **net10.0** implementation
on Windows. Both `project.assets.json` for `win-x64` and CoreCLR's log for
the portable build confirmed this. The smoke test passed, but the loader
reported `Ready to Run disabled - unsupported header version`. Falling back
to JIT means using the IL **in the selected DLL**, not retrying NuGet selection
with the newer DLL. That could also lose newer APIs or behavior. The second
experiment supplied complete groups for both TFMs for each included RID.

### What to put in the package

**Publish first, pack second.** R2R DLLs are managed runtime assemblies, not
`runtimes/<rid>/native` files. Keep AnyCPU IL under `lib/<tfm>` and existing
`ref/<tfm>` compile assets, if any. For example, the MTP experiment added four
implementations without replacing the original ones:

```text
lib/net10.0/Microsoft.Testing.Platform.dll                         IL
lib/net11.0/Microsoft.Testing.Platform.dll                         IL
runtimes/win-x64/lib/net10.0/Microsoft.Testing.Platform.dll       R2R
runtimes/win-x64/lib/net11.0/Microsoft.Testing.Platform.dll       R2R
runtimes/linux-x64/lib/net10.0/Microsoft.Testing.Platform.dll     R2R
runtimes/linux-x64/lib/net11.0/Microsoft.Testing.Platform.dll     R2R
```

With a separate SDK-style `net10.0` class library,
`dotnet pack -c Release --runtime win-x64 -p:PublishReadyToRun=true` alone
produced only `lib/net10.0/Library.dll` (IL). Explicit `None` items with
`Pack="true"` and `PackagePath` pointing at the RID directories worked for
one TFM. For a multi-targeted library we tested the same
[per-TFM pack hook](https://learn.microsoft.com/nuget/reference/msbuild-targets#advanced-extension-points-to-create-customized-package)
used by the [adapter](../../src/MSTest/MSTest.TestAdapter/MSTest.TestAdapter.csproj).
The resulting `.nupkg` contained two IL DLLs and four `RTR` images with the
expected header versions, in the layout above.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFrameworks>net10.0;net11.0</TargetFrameworks>
    <TargetsForTfmSpecificContentInPackage>$(TargetsForTfmSpecificContentInPackage);PackReadyToRun</TargetsForTfmSpecificContentInPackage>
  </PropertyGroup>
  <Target Name="PackReadyToRun" Condition="'$(ImageRoot)' != ''">
    <ItemGroup>
      <TfmSpecificPackageFile Include="$(ImageRoot)\$(TargetFramework)\win-x64\$(AssemblyName).dll"
                              PackagePath="runtimes/win-x64/lib/$(TargetFramework)/" />
      <TfmSpecificPackageFile Include="$(ImageRoot)\$(TargetFramework)\linux-x64\$(AssemblyName).dll"
                              PackagePath="runtimes/linux-x64/lib/$(TargetFramework)/" />
    </ItemGroup>
  </Target>
</Project>
```

```powershell
# From the library directory, with the matching SDK and runtime packs.
$images = Join-Path (Split-Path $PWD.Path) 'staged'
foreach ($tfm in 'net10.0', 'net11.0') {
    foreach ($rid in 'win-x64', 'linux-x64') {
        dotnet publish -c Release -f $tfm -r $rid --self-contained false -p:PublishReadyToRun=true -o "$images\$tfm\$rid"
        if ($LASTEXITCODE) { throw "Publish failed: $tfm $rid" }
    }
}
dotnet pack -c Release "-p:ImageRoot=$images" -o result
```

For TestFx, stage a [non-composite publish](https://learn.microsoft.com/dotnet/core/deploying/ready-to-run)
per TFM and RID from the same inputs as the IL build. Pack only the DLLs
owned by each package, **before** signing. Do not include the whole publish
directory or compose independently serviced packages into one image. NuGet
selects a runtime **group**, not a per-file overlay. Leave `netstandard2.0`,
.NET Framework and UWP assets alone. For `net10.0` and `net11.0`, match the
IL group's assembly identities and APIs, including these companions:

| Package | Managed runtime files per TFM and RID |
| --- | --- |
| `Microsoft.Testing.Platform` | `Microsoft.Testing.Platform.dll` |
| `MSTest.TestFramework` | `MSTest.TestFramework.dll` and the IL-only type forwarder `MSTest.TestFramework.Extensions.dll` |
| `MSTest.TestAdapter` | `MSTest.TestAdapter.dll` and `MSTestAdapter.PlatformServices.dll` |

There is an independent shipping example. Inspection of the published
[LinuxWasm2Cs 0.19.0](https://www.nuget.org/packages/LinuxWasm2Cs/0.19.0)
archive found four IL DLLs under `lib/net11.0` and four R2R DLLs (format
26.1) for **each** of `linux-x64` and `linux-arm64`. Its
[packaging notes](https://github.com/guitarrapc/linuxwasm2cs/blob/dcc031978589402cd770f12d77b2a8b46922487a/docs/package.md#guarded-memory-and-native-code),
[project](https://github.com/guitarrapc/linuxwasm2cs/blob/dcc031978589402cd770f12d77b2a8b46922487a/src/LinuxWasm2Cs/LinuxWasm2Cs.csproj)
and [CI workflow](https://github.com/guitarrapc/linuxwasm2cs/blob/dcc031978589402cd770f12d77b2a8b46922487a/.github/workflows/ci.yml)
show the staged inputs and missing-file guard. This is an ordinary library
package, unlike a runtime pack or a [RID-specific .NET tool](https://learn.microsoft.com/dotnet/core/tools/rid-specific-tools).

### Linux: one managed image set per architecture and TFM, not per distro

Use [portable RIDs](https://learn.microsoft.com/dotnet/core/rid-catalog).
`linux-x64` was sufficient on **both** Debian 13 (glibc) and Alpine 3.22.8
(musl) on x64. Arm64 needs its own `linux-arm64` images. Neither `linux`
(no architecture) nor `unix-x64` (multiple operating systems) is a safe home
for this machine code. Three different decisions explain the result:

1. The [SDK's Crossgen2 resolver](https://github.com/dotnet/sdk/blob/v10.0.100/src/Tasks/Microsoft.NET.Build.Tasks/ResolveReadyToRunCompilers.cs)
   maps both Linux RIDs to target OS `linux` and selects the architecture
   separately. Cross-publishing `linux-x64` and `linux-musl-x64` produced
   byte-identical copies of all five DLLs, compared separately for each TFM.
2. For an explicit RID, the [portable restore graph](https://github.com/dotnet/runtime/blob/v10.0.0/src/libraries/Microsoft.NETCore.Platforms/src/PortableRuntimeIdentifierGraph.json)
   lets `linux-musl-x64` fall back to `linux-x64`. With **no** RID, the
   portable output held IL and both RID directories. The [host](https://github.com/dotnet/runtime/blob/v10.0.0/src/native/corehost/hostpolicy/deps_format.cpp)
   uses `.deps.json` and its own RID preference list at launch. The musl host
   looks for musl assets before ordinary Linux ones.
3. On Debian under WSL2 and in an Alpine root filesystem with its own musl
   runtime, CoreCLR logged `Ready to Run initialized successfully` for **all
   four** code-bearing DLLs from `runtimes/linux-x64/lib/<tfm>` on both
   .NET 10.0.15 and 11.0.0. Each run passed `RunProbe`. No `linux-musl-x64`
   directory was present in the packages.

This is evidence for these managed DLLs, **not** for sharing native `.so`
files, apphosts, runtime packs or self-contained deployments between libc
families. A new native dependency needs its own ABI analysis. The IL fallback
for an absent RID does not make a wrongly labelled machine image portable.

The runtime version is another axis. [CoreCLR checks the header version](https://github.com/dotnet/runtime/blob/v10.0.0/src/coreclr/vm/readytoruninfo.cpp);
the release formats were [16.0 for .NET 10](https://github.com/dotnet/runtime/blob/v10.0.0/src/coreclr/inc/readytorun.h)
and [26.1 for .NET 11](https://github.com/dotnet/runtime/blob/v11.0.0/src/coreclr/inc/readytorun.h).
The matching `net11.0` consumer now loaded the `net11.0` images. But
`dotnet exec --fx-version 11.0.0 Probe.dll --progress off --ansi off --output Detailed`
from the **net10.0** output passed with all four images rejected for
unsupported header version. Rolling forward the runtime does not retarget
the project. Do not count on one precompiled `netstandard` DLL accelerating
future runtimes. Recheck the TFM matrix whenever a portable implementation
is added, even when the older image still loads as IL.

### Reproducing the TestFx experiment

From the repository root on Windows x64 with PowerShell 7, using SDK
`12.0.100-alpha.1.26609.104` and Crossgen2/runtime packs `10.0.15` and
`11.0.0` (both commands exited 0):

```powershell
.\build.cmd -pack -c Release -bl
pwsh -NoProfile -File .\eng\benchmark-ready-to-run-packages.ps1 -Runs 24
```

The [script](../../eng/benchmark-ready-to-run-packages.ps1) prints a unique
`artifacts\tmp\r2r-<id>` directory. It uses the local dev package versions
above, separate feeds and restore caches for `il`, `core` (MTP only) and
`group` (all three). It publishes the IL consumer to stage the images, then
adds them to **private unsigned copies** for the experiment only. It checks
restored archive hashes against each feed, leaving `Release\Shipping` alone.
The normal `dotnet build -c Release` consumers use `MSTest.Sdk/5.0.0-dev`,
`TestingExtensionsProfile=None` and no R2R properties. `sdk` instead builds
with `-p:EnableMSTestReadyToRun=true -p:MSTestReadyToRunScope=All`, which is
the behavior that was measured before the `Core` default existed (`core` in
this script means the Microsoft.Testing.Platform assembly only, not the
product's `Core` scope); `publish` runs the full Windows R2R
publish including the test DLL. Output includes binlogs, `samples.csv`,
`*.loader.<pid>`, `*.jit` and the named test results in `*.txt`.

For the separate Linux check, copy the **entire** portable
`group\app\bin\Release\net10.0` directory, including `.deps.json` and
`runtimes`, to each Linux host with its matching .NET runtime. Repeat for
`net11.0`. Run from the copied directory, using the Linux `dotnet`, not the
Windows apphost:

```sh
DOTNET_ReadyToRunLogFile="$PWD/loader" dotnet Probe.dll --progress off --ansi off --output Detailed
grep 'initialized successfully: .*runtimes/linux-x64/lib/' loader.*
```

For the separate Windows CLI comparison, use a clean copy of the generated
`Probe.csproj` and `Probe.cs` in each of `il\cli` and `group\cli`. From each
directory set `NUGET_PACKAGES` to that mode's `cache`, use the repository SDK
and run:

```powershell
dotnet build -c Release
dotnet test --project Probe.csproj -c Release --no-build --filter 'FullyQualifiedName=StartupTests.RunProbe' --show-test-results all
```

The filtered CLI selected and passed `StartupTests.RunProbe` (exit 0).
A separate loader trace confirmed that the test child used the packaged
images. Direct Windows checks on both IL and grouped packages also found
only `RunProbe` with `--list-tests` (exit 0), returned zero tests with
`--filter FullyQualifiedName=StartupTests.Missing` (exit 8), and reported
one failed `RunProbe` with `PROBE_FORCE_FAILURE=1` (exit 2). In the initial
`net10.0` trial, republishing the grouped app with
`dotnet publish -c Release -r win-x64 --self-contained false -p:PublishReadyToRun=true`
preserved all four image hashes and passed the test, consistent with the
[SDK's non-composite handling](https://github.com/dotnet/sdk/blob/v10.0.100/src/Tasks/Microsoft.NET.Build.Tasks/PrepareForReadyToRunCompilation.cs).

### Observed cost and benefit

Elapsed milliseconds from process launch to exit, **not** test duration.
Each `net10.0` launch passed exactly one `RunProbe` with exit 0. Direct runs
used `dotnet Probe.dll --progress off --ansi off --output Detailed`, telemetry
off, three warmups per mode and rotating order. JIT counts are process-wide
`JitInfo.GetCompiledMethodCount()` at test entry in separate diagnostic runs,
not counts of TestFx methods. A dash means not measured.

| Mode | Windows x64 median [min, max], 24 per mode | JIT | Debian x64 median [min, max], 20 per mode | JIT |
| --- | ---: | ---: | ---: | ---: |
| Original IL packages | 1,613.1 [956.2, 4,919.9] | 2,492 | 1,213.1 [772.1, 2,493.8] | 2,510 |
| MTP package only R2R | 998.4 [832.3, 3,609.5] | 1,495 | 856.3 [552.0, 1,212.1] | 1,461 |
| MTP and MSTest packages R2R | 1,004.4 [705.9, 2,318.6] | 600 | 651.9 [372.0, 950.8] | 589 |
| Same files, four images excluded | 1,602.6 [1,138.5, 4,606.7] | 2,492 | 1,195.1 [716.3, 1,864.1] | - |
| Existing MSTest.Sdk opt-in | 1,154.6 [555.2, 2,714.0] | 574 | - | - |
| Full R2R publish | 1,154.3 [602.1, 2,821.8] | 554 | - | - |

The grouped median was **37.7% lower on Windows** (faster in 20/24 rounds)
and **46.3% lower on Debian** (20/20). As a control, setting
`DOTNET_ReadyToRunExcludeList` to
`Microsoft.Testing.Platform MSTest.TestFramework MSTest.TestAdapter MSTestAdapter.PlatformServices`
left framework R2R enabled and the files and paths unchanged. JIT work and
times returned close to baseline. On Alpine, JIT counts fell from 2,507 to
586; no Alpine latency benchmark was run.

The filtered Windows `dotnet test --no-build` command includes more than
host startup. After two warmup pairs, ten alternating pairs gave medians
of 6,103.3 ms [4,457.1, 9,441.9] for IL and 4,889.6 ms [3,409.4, 9,167.0]
for grouped R2R (**19.9% lower**, faster in 8/10 pairs). These are fresh
processes with warm filesystem caches on one shared machine. Other build
work overlapped part of the Windows run. The ranges do not justify ranking
the R2R strategies. These are not cold-restore, CI, Copilot or Stryker
throughput measurements; reusing a test process would amortize startup.

| Compressed package bytes | IL | Two TFMs x two RIDs |
| --- | ---: | ---: |
| `Microsoft.Testing.Platform` | 3,764,664 | 11,610,635 |
| `MSTest.TestFramework` | 2,076,115 | 4,018,744 |
| `MSTest.TestAdapter` | 3,215,344 | 7,077,186 |
| **These three packages only** | **9,056,123** | **22,706,565** |

That is **2.51 times** the original download for these packages, not the
entire dependency graph. The portable `net10.0` build directory grew from
11,440,940 to 25,329,392 bytes. Every restore that downloads a universal
package pays for every RID, even on unsupported machines. Each additional
RID/TFM combination in this experiment contributed about 3.4 MB compressed.

#### Size in a default MSTest.Sdk consumer

The prototype above used `TestingExtensionsProfile=None`. A second Windows run
restored a default-profile `net10.0` MSTest.Sdk project (TRX and code coverage)
from isolated caches. It used released
`Microsoft.Testing.Extensions.CodeCoverage` 18.12.0 because the pinned preview
requires an MTP prerelease newer than `3.0.0-dev`. SDK targeting and runtime
packs downloaded by the repository's .NET 12 SDK are excluded from the closure
totals. Every consumer passed `RunProbe` and loaded the expected image.

| Bytes | Original IL | Both TFMs, two RIDs | `net11.0` images only |
| --- | ---: | ---: | ---: |
| Three TestFx `.nupkg` files | 9,056,123 | 22,706,565 | 15,933,056 |
| Package closure, 43 packages | 47,959,458 | 61,609,900 (+28.5%) | 54,836,391 (+14.3%) |
| TestFx folders in the global packages folder | 35,459,733 | 77,023,912 | 56,365,490 |
| Portable `net10.0` build output | 59,825,492 | 73,713,944 (+23.2%) | 59,825,496 |

NuGet stores the whole package: a Windows restore also extracted the
`linux-x64` images. A portable build copies every compatible RID group
(`CopyLocalRuntimeTargetAssets`, default true for .NET), so each test project
output gained about 6.9 MB per RID. The original output already contained
45,487,274 bytes of RID-specific files from other packages, in seven RID
folders. Projecting the measured per-RID sizes to six common x64/Arm64 RIDs
for both TFMs gives about 41 MB more compressed package data and 42 MB more
per portable test output. These two figures are estimates, not measurements.

Supplying R2R only for the newest TFM is safe. The `net10.0` consumer ran the
IL from `lib/net10.0` (`Ready to Run header not found`); a `net11.0`
consumer loaded `runtimes/win-x64/lib/net11.0` and initialized successfully.
The hazard in the first experiment occurs only when a RID-specific TFM is
older than the newest `lib/` TFM. Older-TFM users then download unused images.

#### Older TFMs get no benefit from newest-TFM images

A third Windows run built one portable `TestingExtensionsProfile=None`
consumer for `net10.0` and `net11.0` from each feed, with isolated caches.
With `net11.0`-only images, the `net10.0` target restored no
`runtimeTargets`, loaded `lib/net10.0` (`Ready to Run header not found`) and
JIT-compiled 3,082 methods, as with the IL packages. With images for both
TFMs, it loaded `runtimes/win-x64/lib/net10.0` and JIT-compiled 885.
Twenty interleaved rounds gave these paired per-round median differences:

| Consumer | Comparison | Wall time | Faster rounds |
| --- | --- | ---: | ---: |
| `net10.0` | `net11.0` images instead of IL | -21 ms | 9/20 |
| `net10.0` | both TFMs' images instead of `net11.0` only | 465 ms | 20/20 |
| `net11.0` | `net11.0` images instead of IL | 375 ms | 20/20 |
| `net11.0` | both TFMs' images instead of `net11.0` only | -34 ms | 7/20 |

One image cannot serve both TFMs. `readytoruninfo.cpp` rejects a header below
`MINIMUM_READYTORUN_MAJOR_VERSION` or above `READYTORUN_MAJOR_VERSION`; both
are 16 in .NET 10.0.0 and 26 in .NET 11.0.0. The `net10.0` images have header
16.0, and all four were rejected when that output ran on .NET 11.0.0. Supplying
only `net10.0` images would reproduce the first experiment's hazard for
`net11.0`. Each supported .NET TFM therefore needs its own images for each
included RID. For these three packages, the `net10.0` images added 6,773,509
bytes for two RIDs.

For comparison, `EnableMSTestReadyToRun=true` added Crossgen2 (11,888,909
bytes) and the .NET runtime pack (39,989,758 bytes) to that machine's cache.
By default the SDK also fetched the ASP.NET Core (12,795,364 bytes) and
Windows Desktop (39,196,103 bytes) runtime packs; the documented
[`DisableTransitiveFrameworkReferenceDownloads`](https://learn.microsoft.com/dotnet/core/project-sdk/msbuild-props#disabletransitiveframeworkreferencedownloads)
property avoids those, but it fails a restore with `NETSDK1185` when a
transitive framework reference needs them (see
[Core scope implementation](#core-scope-implementation-2026-12-21)). Its RID-specific
output was 38,519,483 bytes.

#### Which extension assemblies to precompile

A second Windows x64 experiment published one `net10.0` consumer per
profile and R2R set: `none`, `core` (MTP and MSTest), `testfx` (core plus
every loaded TestFx extension), and `all` (also coverage, Fakes, OpenTelemetry,
Azure and `Microsoft.Extensions.*`). The generated
`SelfRegisteredExtensions` called the MSBuild, Telemetry, TRX and coverage
hooks for `Default`, and also Retry, HtmlReport, HotReload, HangDump,
GitHubActionsReport, Fakes, CrashDump and AzureDevOpsReport for
`AllMicrosoft`. Every run passed. Telemetry-enabled runs sent to a local
loopback sink through `TESTINGPLATFORM_TELEMETRY_CONNECTIONSTRING`; the sink
received one request per run. Thirty interleaved rounds gave these paired
per-round median differences:

| Profile and run | Comparison | Wall time | JIT time | Faster rounds |
| --- | --- | ---: | ---: | ---: |
| `Default`, telemetry off | add TestFx extensions to `core` | -6 ms | 12 ms | 14/30 |
| `Default`, telemetry off | add every other dependency | 19 ms | 27.9 ms | 19/30 |
| `Default`, telemetry on | add TestFx extensions to `core` | 14 ms | 15.2 ms | 16/30 |
| `Default`, telemetry on | add every other dependency | 175 ms | 297.5 ms | 29/30 |
| `Default`, `--report-trx` | add TestFx extensions to `core` | 54 ms | 32.2 ms | 24/30 |
| `AllMicrosoft`, telemetry off | add TestFx extensions to `core` | 54 ms | 69.5 ms | 22/30 |

With only `core` precompiled, the `Default` diagnostic run still JIT-compiled
77 TrxReport, 24 MSBuild and 4 Telemetry methods without activating them.
Coverage contributed 140 methods because the coverage hook loaded four
`Microsoft.CodeCoverage.*` assemblies without `--coverage`. Enabling
telemetry loaded OpenTelemetry, Azure and `Microsoft.Extensions.*` and added
1,228 methods from them; precompiling the TestFx Telemetry assembly removed
only 53 Telemetry methods. Unactivated `AllMicrosoft` extensions JIT-compiled
10 to 100 methods each, and its `core` median was 92.5 ms higher than
`Default`. `--report-trx` starts a test-host controller and child test host,
so its startup cost occurs twice.

Precompiling MTP and MSTest left 647 framework methods instantiated over their
types, mainly async builders and state-machine boxes. They remained JIT-compiled
in every variant, including `all`. Precompiling the default TestFx extensions
adds 568,832 extracted bytes per RID and TFM. The seven remaining
`AllMicrosoft` TestFx extensions add 2,248,192 bytes.

Therefore, include TRX, its abstractions and the MSBuild extension only if
`--report-trx` startup is a target. Precompile other extensions only when
their profile is common or a measured scenario activates them. The telemetry
cost is in third-party code; reduce its startup work or rely on opt-out rather
than precompiling the TestFx Telemetry assembly. Activated dump, retry and
reporting paths, the real telemetry endpoint, Linux and Arm64 were not measured.

#### Prebuilt packages compared with the build-time opt-in

A fourth Windows run built the default-profile `net10.0` MSTest.Sdk consumer
four ways: IL packages, prebuilt packages (both TFMs, two RIDs),
`EnableMSTestReadyToRun=true` with IL packages, and both together. Each used
an empty `NUGET_PACKAGES`, but NuGet's HTTP cache was shared, so first-build
times are not comparable. Every run passed; telemetry-enabled runs used the
local sink.

| Measure | IL | Prebuilt | Opt-in | Both |
| --- | ---: | ---: | ---: | ---: |
| Package downloads (bytes) | 78,246,919 | 91,897,361 | 182,117,053 | 195,767,495 |
| Clean build with a warm cache, median of 3 | 6.32 s | 8.94 s | 42.16 s | 42.25 s |
| Crossgen2 runs in that build | none | none | 53, 35.8 s | 49, 30.6 s |
| No-op build; build after a test edit | 3.67 s; 4.06 s | 3.76 s; 3.40 s | 4.03 s; 4.54 s | 4.47 s; 4.26 s |
| Build output (bytes) | 59,827,612 | 73,716,068 | 38,521,607 | 38,521,692 |
| Loaded assemblies from R2R images, telemetry off; on | 0/15; 0/36 | 4/15; 4/36 | 14/15; 35/36 | 14/15; 35/36 |

The opt-in also downloaded the Crossgen2 (11,888,909 bytes), .NET runtime
(39,989,758), ASP.NET Core (12,795,364) and Windows Desktop (39,196,103)
packs. Its output moved to `bin\Release\net10.0\win-x64`. Over 20 interleaved
rounds, the paired median saving compared with IL was 310 ms for prebuilt
packages and 326 ms for the opt-in with telemetry off, and 284 ms and 374 ms
with telemetry on. The opt-in was 8 ms faster than prebuilt packages with
telemetry off (14/20 rounds) and 84 ms faster with it on (19/20), because it
also precompiles OpenTelemetry, Azure and `Microsoft.Extensions.*`. Adding
prebuilt packages to the opt-in changed startup by 5 ms and 19 ms (12/20
rounds each); Crossgen2 only skipped the four prebuilt assemblies.

Prebuilt packages therefore do not start tests faster than the opt-in. They
remove its build costs: Crossgen2 ran once per package assembly, sequentially,
for each clean build of each test project. At about 0.33 s saved per test
process, the 35.8 s of compilation needs roughly 110 test-process starts to
repay. Persistent local loops and mutation runs can reach that; a fresh CI job
or cloud agent session usually does not, which is why the MSTest.Sdk README
suggests disabling the opt-in on CI. Prebuilt packages also reach projects that
do not use MSTest.Sdk or never set the property. Clean opt-in builds ranged from
27 to 77 seconds on this shared machine.

#### A cheaper opt-in

A fifth Windows run (IL packages, same consumer) compared the shipped opt-in
with two variants: one restricted to MTP and MSTest through
`PublishReadyToRunExclude`, and the same with
`DisableTransitiveFrameworkReferenceDownloads=true`. All builds and runs
passed. The machine was busy: the IL build after a test edit took 10.26 s.

| Measure | IL | Opt-in, all | Opt-in, MTP and MSTest | Same, no transitive packs |
| --- | ---: | ---: | ---: | ---: |
| Package downloads (bytes) | 78,246,919 | 182,117,053 | 182,117,053 | 115,194,285 |
| Clean build with a warm cache, median of 3 | 7.46 s | 61.31 s | 18.36 s | 12.99 s |
| Crossgen2 runs and time in the median build | none | 53, 48.7 s | 4, 7.1 s | 4, 4.2 s |
| Paired startup saving vs IL, telemetry off | — | 365 ms (14/15) | 413 ms (15/15) | — |
| Paired startup saving vs IL, telemetry on | — | 389 ms (14/15) | 278 ms (13/15) | — |

The restricted opt-in precompiled `Microsoft.Testing.Platform`,
`MSTest.TestAdapter`, `MSTest.TestFramework` and
`MSTestAdapter.PlatformServices`. With telemetry off it matched the full
opt-in (8 ms, 9/15 rounds); with telemetry on the full opt-in was 117 ms
faster (13/15), from precompiling the telemetry dependencies. At roughly
0.28 to 0.41 s saved per test process, 4.2 to 7.1 s of compilation repays in
about 10 to 25 test-process starts instead of about 110. A later, quieter run
of the shipped implementation (below) measured the gap with telemetry off at
20 ms instead.
`DisableTransitiveFrameworkReferenceDownloads` removed the ASP.NET Core and
Windows Desktop reference and runtime packs (66,922,768 bytes) and did not
change startup (1 ms, 8/15). It was not tested with a project that references
ASP.NET Core or Windows Desktop.

Pairing telemetry-on and telemetry-off runs of the same variant and round in
this and the previous experiment gave median costs of 207 to 369 ms per test
process, and 216 to 242 ms even with every package assembly precompiled. The
sink was local, so no network latency is included; `AppInsightsProvider`
waits up to 3 seconds for the send when it is disposed.

#### Core scope implementation (2026-12-21)

Decision: implement the cheaper opt-in as a scope switch on the existing
property instead of a second property, so the default is the cheapest
configuration that stays within about 20 ms of the full opt-in's startup with
telemetry off (about 130 ms behind it with telemetry on).

- `MSTestReadyToRunScope` is `Core` (default) or `All`; any other value is a
  build error. `Core` keeps the assemblies of the `Microsoft.Testing.Platform`,
  `MSTest.TestFramework` and `MSTest.TestAdapter` packages (4 images:
  `Microsoft.Testing.Platform`, `MSTest.TestFramework`, `MSTest.TestAdapter`,
  `MSTestAdapter.PlatformServices`) and adds every other package assembly to
  `PublishReadyToRunExclude`. The SDK compares that list by file name and still
  passes excluded assemblies to Crossgen2 as references.
- The stamp hashes the paths of the package assemblies that the scope selects,
  so a change of scope or of a selected package invalidates the intermediate
  images and switching back to `Core` restores the IL copies. An assembly that
  the project's own `PublishReadyToRunExclude` keeps as IL is still selected,
  so a version change of its package also discards the images (review round 9).
- The selection is built from three literal
  `WithMetadataValue('NuGetPackageId', ...)` includes. A first attempt used
  `AnyHaveMetadataValue('Identity', '%(...)')` with batching inside the
  function argument. It silently skipped every assembly (0 images), so keep the
  literal form.
- `DisableTransitiveFrameworkReferenceDownloads=true` is **not** a default.
  With a fresh NuGet cache, a test project whose ASP.NET Core framework
  reference is transitive (a `ProjectReference` to a `Microsoft.NET.Sdk.Web`
  project) fails the restore with `NETSDK1185` ("Runtime Pack for
  FrameworkReference 'Microsoft.AspNetCore.App.Runtime.win-x64' was not
  available. This may be because DisableTransitiveFrameworkReferenceDownloads
  was set to true"). Transitive framework references are only known after
  restore, so there is no condition that can enable it safely. It remains
  documented as an opt-in for dependency graphs without ASP.NET Core or Windows
  Desktop. A shared NuGet cache hides this failure, because the runtime packs
  are usually already present, so the scenario was run with an empty cache per
  variant:

  | Variant (ASP.NET Core `ProjectReference`, `net10.0`, `win-x64`) | Result | Precompiled DLLs | NuGet cache |
  | --- | --- | ---: | ---: |
  | IL | build and test pass | 0 | 78.2 MB |
  | Opt-in, `Core` (defaults) | build and test pass | 4 | 182.1 MB |
  | Opt-in, `Core` plus `DisableTransitiveFrameworkReferenceDownloads=true` | restore fails with `NETSDK1185` | n/a | n/a |
  | Opt-in, `All` | build and test pass | 38 | 182.1 MB |

Measurement: Windows x64, repo SDK `12.0.100-alpha.1.26609.104`, default-profile
`net10.0` MSTest.Sdk consumer, one cache per variant, `CodeCoverage` 18.12.0,
15 paired rounds with a local telemetry sink. `il` and `old` use the packages
from 2026-12-20 with the targets at `HEAD`; `new` and `new-all` use the
`MSTest.Sdk` package from `.\build.cmd -pack -c Release -bl` (SHA-256
`6A5F7F46E0802CB7AF7498F34124B3A08FDEEB3C0470FEE4FFFD6E24BD6AB6A3`, packed
`ReadyToRun.targets` byte-identical to the worktree file at that time) and are
otherwise the same packages. The review rounds that followed changed only XML
comments in the targets file until round 3 (verified by comparing the packed
measured file with the one at commit `d01ea967`, the last before round 3, after
removing comments and whitespace).
Rounds 3 to 8 changed which images are compiled or reused only in
configurations these benchmarks do not use: a build with
`PublishReadyToRunComposite`, a build after a composite `dotnet publish`, and a
package assembly whose name ends in `.r2r`. So the clean-build and startup rows
still describe the default `Core` and `All` builds; the composite and publish
probes used later packages (see review rounds 3 and 5). The no-op and test-edit
rows predate the check for composite leftovers that rounds 5 to 8 added to every
build with a warm cache. Since round 8 that check is one wildcard match in the
intermediate `R2R` folder and reads no image; its cost was not measured, nor was
the round 7 header inspection it replaced. `new-all` is
`MSTestReadyToRunScope=All`.

| Measure | IL | Old (all, `HEAD`) | New, `Core` | New, `All` |
| --- | ---: | ---: | ---: | ---: |
| First build including restore (shared HTTP cache, not comparable) | 8.66 s | 38.75 s | 10.58 s | 26.98 s |
| Clean build with a warm cache, median of 3 | 3.95 s | 21.14 s | 6.71 s | 20.59 s |
| Crossgen2 runs in a clean build | 0 | 53 | 4 | 53 |
| No-op build, median of 5 (before rounds 5 to 8) | 2.75 s | 3.15 s | 3.06 s | 3.11 s |
| Build after a test edit (before rounds 5 to 8) | 2.83 s | 3.39 s | 3.22 s | 3.22 s |
| Median startup, telemetry off | 678 ms | 361 ms | 375 ms | 352 ms |
| Paired saving vs IL, telemetry off | n/a | 321 ms (15/15) | 300 ms (15/15) | not paired |
| Median startup, telemetry on | 949 ms | 529 ms | 661 ms | 539 ms |
| Paired saving vs IL, telemetry on | n/a | 412 ms (14/15) | 296 ms (14/15) | not paired |
| Methods JIT-compiled, telemetry off; on | 3,361; 5,452 | 888; 1,659 | 1,139; 3,166 | 887; 1,659 |

`Core` compared with `All`: 20 ms slower with telemetry off (13/15 rounds) and
131 ms slower with telemetry on (14/15), because only `All` precompiles the
telemetry dependencies. `Core` was 14 ms slower than `Old` with telemetry off
(12/15) and 129 ms slower with it on (15/15). `New, All` matched `Old` within
10 ms with telemetry off (10/15 rounds) and 3 ms with it on (8/15). At about
0.30 s saved per test process, the 2.8 s of extra clean-build time of `Core`
repays after about 10 test-process starts, against about 50 for `All` (16.6 s).
The logs are in the session `files` folder (`r2r-targets-full.log`,
`aspnet-ntfr.log`).

Methodology pitfall: the first full run patched `MSTest.Sdk.5.0.0-dev.nupkg` with
`ZipFile.CreateEntryFromFile`. That wrote the entry time on a different clock
basis than `dotnet pack`, so NuGet extracted `ReadyToRun.targets` with a
modification time about one hour in the future. `_CreateR2RImages` lists the
project and targets files among its inputs, so every build found its outputs
out of date and recompiled all of them (53 Crossgen2 runs, 16.5 s, in a no-op
build). That run reported no-op builds of 20.7 s for `All` and 5.8 s for `Core`
and was discarded. Use a real packed nupkg when comparing build targets.

Test evidence (`ReadyToRunSdkTests`, outer acceptance tests, `--no-build`,
Release). Source under test: the change rebased onto `origin/main`
`c634ef8890ed8c196adc009d4ef83a4745385375`; the files that matter (targets,
test, SDK package inputs) are the ones committed on this branch. Commands:
`.\build.cmd -pack -c Release -bl` (exit 0, 0 warnings, 0 errors), then
`dotnet test --project test\IntegrationTests\MSTest.Acceptance.IntegrationTests\MSTest.Acceptance.IntegrationTests.csproj -c Release --no-build --filter "FullyQualifiedName~<test>" -p:UsingDotNetTest=true`
with the repo-local `.dotnet`. Each red run repacked only
`src\MSTest\MSTest.Sdk\MSTest.Sdk.csproj`, checked that the mutation was inside
the packed `Sdk/Features/ReadyToRun.targets`, and restored the file with
`git checkout --` afterwards.

| Change under test | Without behavior (mutation, packed SDK SHA-256, outcome) | With behavior |
| --- | --- | --- |
| `EnableMSTestReadyToRun_PrecompilesOnlyMSTestAndPlatformAssembliesUnlessScopeIsAll`: `Core` compiles exactly `MSTest.TestAdapter`, `MSTest.TestFramework`, `MSTestAdapter.PlatformServices` and `Microsoft.Testing.Platform`; a dependency stays IL; `All` also compiles it; the test host runs | `Core` skip disabled (`AND 'false' == 'true'` on the skipped-assembly selection), `7BAF31BDC3F6BC6B02A1A7064DE0640CBCBAEAE827AB99E025982A760F2E5A93`: 1 executed, 1 failed at the exact-set `Assert.AreEqual(string.Join(", ", CoreAssemblies), …)` (`ReadyToRunSdkTests.cs:273`, called from `:167`); the actual list contained every compiled assembly (1311 characters), exit 2. | 4 planned, 4 executed, 4 passed, exit 0 (below). |
| Same test: the stamp differs between `Core` and `All` and returns to the original value when switching back | Stamp hash over every package assembly instead of the scope-selected ones, `A2A85E2582FC969E2503157A5167FC16B0D7EDF414E81C0F6B41CAD909A74CB0`: 1 executed, 1 failed at `Assert.AreNotEqual(coreStamp, ReadStamp(testAsset))` (`ReadyToRunSdkTests.cs:179`) after the exact-set assertions had passed, exit 2. | Same run. |
| `EnableMSTestReadyToRun_FailsTheBuildWhenScopeIsNotCoreOrAll`: an invalid `MSTestReadyToRunScope` fails the build with the scope error | Scope validation disabled (`AND 'false' == 'true'` on the `Error` condition), `DBE49BD0F3E3ECCB6357F6DC55CFD7DB9D650269A9A7B3546BC0D77EC579B7F3`: 1 executed, 1 failed at `AssertExitCodeIs(1)` (`ReadyToRunSdkTests.cs:202`), expected 1, actual 0, exit 2. | Same run. |

Green run on the final source: packed `MSTest.Sdk` SHA-256
`017E13859E9A66F6D534C1995317B71CFB0F11B7E9378DB7B9D0BC2145F06E1E`, packed
`ReadyToRun.targets` byte-identical to the worktree file. All four
`ReadyToRunSdkTests` cases: 4 planned, 4 selected, 4 executed, 4 passed, 0
skipped, test process exit 0, checked with `verify_execution.py`. After the red
runs the green package was restored byte for byte from a backup (same SHA-256)
and the suite was run again: 4 of 4 passed, exit 0. Because the exact-set
assertion passed, `MSTest.TestFramework.Extensions.dll` (an IL-only forwarder)
is not compiled by default, which a reviewer had suspected it might be.

The first green attempt of the scope test had 1 failure: its invalid-scope step
used `DotnetCli.RunAsync` without `failIfReturnValueIsNotZero: false`, so the
helper threw on the expected exit code 1 even though the product printed the
expected error. The test was fixed (the step later moved into its own test) and
rerun; only reruns count as green. A first attempt at the second mutation of
that development phase was overwritten by a concurrent restore and its package
did not contain the mutation, so its "pass" was discarded; the red runs above
verify the mutation inside the packed file before running.

Not validated: Linux, macOS, Arm64, multi-targeted test projects, Visual Studio,
and the real telemetry endpoint. The line numbers above refer to commit
`d01ea9672b9b47ac493af61e37310baca7866499`.

#### Review round 3: composite and publish paths (2026-12-21)

The automated reviews of [#13089](https://github.com/microsoft/testfx/pull/13089)
raised six actionable points. Each was checked against the .NET SDK source and
with probes of the packed `MSTest.Sdk` of commit `d01ea967` (SHA-256
`017E13859E9A66F6D534C1995317B71CFB0F11B7E9378DB7B9D0BC2145F06E1E`) in a
`net10.0` consumer with an isolated feed and NuGet cache.

| Finding | Evidence | Outcome |
| --- | --- | --- |
| Composite mode ignores `PublishReadyToRunExclude` | `PrepareForReadyToRunCompilation` (dotnet/sdk `release/10.0.1xx`) computes `exclusionSet = ExcludeList == null \|\| Crossgen2Composite ? null : ...`. A self-contained build with `PublishReadyToRunComposite=true` failed with `Core`: Crossgen2 reported `Failed to load assembly 'System.Private.CoreLib'`, followed by `NETSDK1096`. With `All` it succeeded but compiled one 75 MB `Probe.r2r.dll` from 227 assemblies, including the framework; the composite compile item was the test assembly itself (`obj\Release\net10.0\win-x64\Probe.dll`, `CreateCompositeImage=true`). | Fixed. The build-time step sets `PublishReadyToRunComposite=false` inside `_MSTestReadyToRunSelectAssemblies` and documents that composite only applies to `dotnet publish`. |
| `dotnet msbuild -t:Publish` applies the build-time exclusions | See the publish table below. `Publish` depends on `Build` in the same project instance, so the hook has already run, and nothing on the publish side runs before `Build` to detect a publish. The test assembly and project references were already published as IL before this change (`All` matches the previous behavior). | Documented in the targets header, README and glossary, with `-p:_IsPublishing=true` (which `dotnet publish` sets) to get the full output. |
| `All` is not tested with a transitive dependency | The dependency package had no dependencies of its own. | The scope test packs a second package that the first one depends on and checks it in `Core`, `All` and back in `Core`. |
| Nothing tests that publish ignores the scope | `_MSTestReadyToRunBuild` is skipped when `_IsPublishing` is `true`, but no test covered it. | New test: `dotnet publish` with an invalid scope succeeds and every checked assembly, including the test assembly and a package outside `Core`, is ReadyToRun. |
| The benchmark script parses localized output | `UILanguageOverride` reads `TESTINGPLATFORM_UI_LANGUAGE` before the OS culture. | The script sets it to `en-US`. |
| CodeQL: `Path.Combine` may silently drop earlier arguments | Rooted later arguments reset the path. | The test file uses `Path.Join`. |

Publish probe on commit `d01ea967` (`net10.0`, `win-x64`, default test profile):

| Command | Test assembly | MTP and MSTest | `TrxReport` and `Telemetry` |
| --- | --- | --- | --- |
| `dotnet msbuild -t:Publish`, `Core` | IL | ReadyToRun | IL |
| `dotnet msbuild -t:Publish`, `All` | IL | ReadyToRun | ReadyToRun |
| `dotnet msbuild -t:Publish -p:_IsPublishing=true` | ReadyToRun | ReadyToRun | ReadyToRun |
| `dotnet publish -p:MSTestReadyToRunScope=Everything` | ReadyToRun | ReadyToRun | ReadyToRun |

Decision: set the property inside the target instead of at evaluation, so
`dotnet publish` keeps honoring `PublishReadyToRunComposite`. The SDK reads the
property only in targets that run after `_MSTestReadyToRunSelectAssemblies`
under `CreateReadyToRunImages`. The assignment also wins over a global
`-p:PublishReadyToRunComposite=true` for the rest of the project instance: the
composite test passes the property on the command line and gets one image per
assembly. Rejected alternatives: failing the build in composite mode (blocks
self-contained single-file projects, where the SDK enables composite by
default) and keeping composite with the exclusions (the SDK ignores them).

Probe with the fix (packed SDK SHA-256
`2797103C02416811DADCBD25D215D692E8D47045D34C093D7CF2DA91B323A035`): the
self-contained composite build exits 0 with the MTP and MSTest assemblies
ReadyToRun, the test assembly, `TrxReport` and `Telemetry` IL, and no
`*.r2r.dll`. A later `dotnet publish` of the same project still produces
`Probe.r2r.dll`. A self-contained build without composite is unchanged.

Test evidence (same commands as above, packed SDK SHA-256 `2797103C…` for the
green runs). The first green attempt had one failure: both dependency packages
of the scope test declared `DependencyType` in the global namespace, so the
test asset failed with `CS0433`. The test asset now declares the type in a
namespace named after the package; only the rerun counts.

| Change under test | Without behavior (mutation, packed SDK SHA-256, outcome) | With behavior |
| --- | --- | --- |
| `EnableMSTestReadyToRun_CompilesOneImagePerAssemblyWhenCompositeIsRequested`: a self-contained composite build compiles exactly the four `Core` images, no composite image, and leaves the test assembly IL | Composite override removed (the property renamed to `_RedMutationNoComposite`), `5766B9C658BCC137027B6C36262E9F763770C03FDE39C542318F6D706968A818`: 1 executed, 1 failed; the build failed with `Failed to load assembly 'System.Private.CoreLib'` and `NETSDK1096` in `BuildReadyToRunAsync` (`ReadyToRunSdkTests.cs:338`, called from `:242`), exit 2. | 6 planned, 6 executed, 6 passed, exit 0 (below). |
| `EnableMSTestReadyToRun_PublishIgnoresTheScopeAndPrecompilesEveryAssembly`: `dotnet publish` ignores even an invalid scope and precompiles everything | `_IsPublishing` guard removed from `_MSTestReadyToRunBuild`, `14B074400570B9C7E06413CAE5239FF1F9BC1E38640762ACD0BE376A87AFE63A`: 1 executed, 1 failed at `publish.AssertExitCodeIs(0)` (`:214`) with `MSTestReadyToRunScope must be 'Core' or 'All', but is 'Everything'.`, exit 2. | Same run. |
| `EnableMSTestReadyToRun_PrecompilesOnlyMSTestAndPlatformAssembliesUnlessScopeIsAll`: `All` also compiles a transitive package assembly | Simulated defect: an extra `_MSTestReadyToRunSkippedAssembly` for `MSTestReadyToRun.ScopeTransitiveDependency` when the scope is `All`, `8B28527D992E9729E746DAF87FBFEB48830DEB15BEAA9F6C9B145048A69298E8`: 1 executed, 1 failed at `Assert.Contains` (`:184`) with `The 'All' scope should precompile 'MSTestReadyToRun.ScopeTransitiveDependency.dll'.`, exit 2. | Same run. |

Green run on commit `56cc3ce77`: all six `ReadyToRunSdkTests` cases, 6 planned,
6 selected, 6 executed, 6 passed, 0 skipped, test process exit 0, checked with
`verify_execution.py`. Each red run checked that its mutation was inside the
packed targets file and the targets file was restored with `git checkout --`
afterwards; the green package was restored byte for byte from a backup (same
SHA-256).

Review round 4 (an independent code review of the branch diff and an MSBuild
authoring review of the targets file at `56cc3ce77`) found no significant issues.
The MSBuild review confirmed, from the SDK targets, that only
`_PrepareForReadyToRunCompilation`, its strip-IL property group and the
`_CreateReadyToRunCompilerArgumentsCacheFile` hash read
`PublishReadyToRunComposite`, all after the override. Because that hash
includes `Composite=`, a `dotnet publish` with composite after a build
recompiles instead of reusing the per-assembly images. It also noted a
limitation that predates this change; it is listed under
[open questions](#open-questions).

#### Review round 5: build after a composite publish (2026-12-21)

The automated review of `4796720ec` raised four points.

| Finding | Evidence | Outcome |
| --- | --- | --- |
| A build after a composite `dotnet publish` reuses its images | Probe with the installed SDK `10.0.116` (its `_CreateR2RImages` only compares timestamps) and the packed `MSTest.Sdk` `2797103C…`: a self-contained `net10.0` consumer with `PublishReadyToRunComposite=true` was built, published with `--no-build` and built again. The publish wrote `Probe.r2r.dll` and component stubs (`READYTORUN_FLAG_COMPONENT`) to `obj\Release\net10.0\win-x64\R2R`. The second build reused them and copied the stubs to `bin` without their composite image, and the test host exited with `-1073740286` (`0xC0000602`, fail fast). A `dotnet publish` that builds first only avoided it by accident: its inner build skips the build-time step, so `IncrementalClean` deleted the stamp and the next build discarded the folder. The repository SDK `12.0.100-alpha.1.26609.104` adds `Composite=` to `.ReadyToRunCompilerArguments.cache`, an input of `_CreateR2RImages`, so it recompiles either way. | Fixed. `_MSTestReadyToRunInvalidateOnToolchainChange` also discards the folder when it holds the composite image, which the build-time step never produces (round 6 narrowed this check from `*.r2r.dll` to that image's name, round 7 read component headers instead, and round 8 checks every `*.r2r.dll` except the images prepared for the build). Separate folders were rejected: `_PrepareForReadyToRunCompilation` sets `_ReadyToRunOutputPath` to `$(IntermediateOutputPath)R2R` unconditionally. |
| The benchmark inherits `EnableMSTestReadyToRun=true` from the environment | MSBuild reads environment variables as properties, and the generated project did not set it, so the portable modes would produce runtime-specific output. | The generated project sets it to `false`. The `sdk` mode's `-p:` global property still overrides it. |
| The measurement provenance predates round 3 | The record said review only changed comments afterwards, but round 3 changed the composite path. | Reworded: the measured targets match `d01ea967` without comments, and later behavior changes only affect configurations the benchmark does not use. |
| "`dotnet publish` always precompiles every assembly" overstates | Publish honors `PublishReadyToRun=false`, `PublishReadyToRunExclude` outside composite mode, and composite. | Reworded in the targets header, README, glossary and this record. |

Probe of the round trip with SDK `10.0.116`: a self-contained `net10.0`
consumer with `PublishReadyToRunComposite=true` in the project, an isolated feed
and package cache, and a `global.json` that pins `10.0.116` with
`rollForward: disable`. The first attempt ran from the repository directory and
silently used the repository SDK, so only the pinned runs count.

| Packed `MSTest.Sdk` | Core images in `bin` after build, `dotnet publish --no-build`, build | Test host after the second build |
| --- | --- | --- |
| `2797103C…` (before) | Composite components, without `Probe.r2r.dll` | Exit `-1073740286` (`0xC0000602`) |
| `8FBA34BE…` (after) | Standalone | Exit 0 |

In both runs the publish wrote `Probe.r2r.dll` and component stubs to the
intermediate `R2R` folder.

| Change under test | Without behavior (mutation, packed SDK SHA-256, outcome) | With behavior |
| --- | --- | --- |
| `EnableMSTestReadyToRun_CompilesOneImagePerAssemblyWhenCompositeIsRequested`: after a composite `dotnet publish --no-build`, the next build recompiles standalone images and the test host passes | Composite-image clause pointed at a nonexistent item (`_RedMutationNoCompositeCheck`), `96156D2317A22381583AEBED2A6B9A65184428BC6C3B50CF632F527F0D6E9C8D`: 1 executed, 1 failed at `Assert.IsFalse(IsCompositeComponent(...))` (`ReadyToRunSdkTests.cs:278`) with `The build after a composite publish should recompile 'MSTest.TestAdapter.dll' instead of copying its composite component.`, exit 2. | All six `ReadyToRunSdkTests`: 6 planned, 6 executed, 6 passed, 0 skipped, exit 0, checked with `verify_execution.py` (packed SDK SHA-256 `8FBA34BE05A0C09AB4986F96D2C031F014797F9C9237C3300FE678F3EA59AFAF`). |

The first green attempt had one failure after every product assertion passed:
`TestHost.LocateFrom` found two test hosts because the publish output contains
one too. The test now deletes the publish folder after checking it; only the
rerun counts. Line numbers refer to commit `edd5668c7`. The mutation was
checked inside the packed targets file, the file was restored with
`git checkout --`, and the green package was restored byte for byte.

#### Review round 6: composite image detection (2026-12-22)

The automated review of `fbe9af927` raised two points about round 5.

| Finding | Evidence | Outcome |
| --- | --- | --- |
| The `*.r2r.dll` check also matches package assemblies | `PrepareForReadyToRunCompilation` keeps the file name of standalone images, so in `All` scope a package assembly named `Contoso.Tools.r2r.dll` gets an image with that name and every build would discard the folder and recompile. The SDK names the composite image after `MainAssembly`, which `_PrepareForReadyToRunCompilation` sets to `@(IntermediateAssembly)`: `Path.ChangeExtension(name, "r2r" + extension)` at the root of `_ReadyToRunOutputPath`. | Fixed. Only `R2R\<test assembly name>.r2r.dll` is checked. The build-time step never compiles the test assembly, so that file can only come from a composite publish. The transitive package of the scope test now has an assembly name ending in `.r2r`, and the test checks that an unchanged `All` build reuses its image. |
| The round trip did not prove recompilation | `IsCompositeComponent` is also `false` for IL. | The test now checks that the composite image is gone from the intermediate folder and that every `Core` image in that folder and in the output is ReadyToRun and not a component. |

| Test | Red | Green |
| --- | --- | --- |
| `EnableMSTestReadyToRun_PrecompilesOnlyMSTestAndPlatformAssembliesUnlessScopeIsAll`: an unchanged `All` build reuses the image of a package assembly named `MSTestReadyToRun.ScopeTransitiveDependency.r2r.dll` | Targets from `fbe9af927` (the `*.r2r.dll` wildcard) with the new tests, `CF70D0ABE7CCB5117470427D0E2E4A6D5742F39E1F11AFE69A2F66A146A24711`: 1 executed, 1 failed at `Assert.AreEqual(allCompilation, File.GetLastWriteTimeUtc(transitiveDependencyImage))` (`ReadyToRunSdkTests.cs:197`) with `An unchanged build should not recompile ReadyToRun images.`, exit 2. | All six `ReadyToRunSdkTests`: 6 planned, 6 executed, 6 passed, 0 skipped, exit 0, checked with `verify_execution.py` (packed SDK SHA-256 `7AE8EE3738DC364518B272B2C074F21BCEFAAD764C08FF2FACA63BA91C0171AB`). |

Line numbers refer to commit `14ed00d9a`; the targets check is at
`ReadyToRun.targets:154` and `:163`. The first red attempt through
`dotnet test` reached the repository's 15-minute hang-dump limit
(`test/Directory.Build.targets:37`) on a heavily loaded machine before any
assertion ran, so it does not count. The counted red run started the test host
directly with `--hangdump-timeout 60m` and took 14 minutes 22 seconds; the
green run of the same test took 10 minutes 27 seconds. The
stronger composite checks (`:288` to `:295`) have no separate counterfactual:
the round 5 red run already covers that path. The red targets were restored
with `git checkout --` and the green package was restored byte for byte.

#### Review round 7: inspect the cached ReadyToRun components (2026-12-22)

The round 6 filename check misses the old composite after an `AssemblyName`
change and invalidates a legitimate cached package image with the exact same
name in `All` scope. The build now uses the SDK's prepared
`OutputR2RImage` paths before its incremental compilation target and tests the
ReadyToRun header's component flag. A matching component invalidates the shared
cache; a standalone image does not. This avoids inferring ownership from file
names or scanning unrelated outputs. The opt-in incurs one inline task load per
MSBuild process that checks a warm cache; cold builds and toolchain changes
skip the scan.

The packed consumer tests exercise a build after a composite `publish
--no-build` with and without renaming the test assembly, and an unchanged
`All` build with a transitive package named exactly like the app's composite
image. The former verifies the rebuilt images and executes the renamed host;
the latter checks that the package image's compilation timestamp is preserved.

On Windows, the counterfactual used the same compiled acceptance host and a
separate package feed/cache with only `ReadyToRun.targets` replaced by the file
from `206373380e768a1abdced26d2de72d65055ae7a3`. Three cases executed:
the renamed case failed because the old composite image remained, the collision
case failed because the compilation timestamp changed, and the same-name case
passed. The pinned SDK can recompile component stubs for other incremental
inputs, so the renamed case also checks that the old composite was removed
instead of relying on a host crash.

The final `MSTest.Sdk.5.0.0-dev.nupkg`
(`702AEF0B8AE27244BB64FC711039A2EB1958A95A761ED931BFF93628B03015E2`)
was packed in Release with `dotnet pack src\MSTest\MSTest.Sdk\MSTest.Sdk.csproj
-c Release --no-build --no-restore` after a full Release pack succeeded and a
later full repack hit file contention in the unrelated MTP MSBuild packaging
target. The pinned SDK's `dotnet test --project
test\IntegrationTests\MSTest.Acceptance.IntegrationTests -c Release --no-build
--filter FullyQualifiedName~ReadyToRunSdkTests -p:UsingDotNetTest=true` ran all
seven planned cases (7 passed, 0 skipped, exit 0; verified from TRX). A separate
self-contained `net10.0/win-x64` consumer on SDK `10.0.116` confirmed that the
same build/publish/rename sequence left the old composite with the original
targets and removed it with the final package. The renamed host executed one
passing test in both runs; the probe did not reproduce a host crash.

#### Review round 8: composite leftovers without reading images (2026-12-22)

The automated review of `9659c9348` raised four points.

| Finding | Evidence | Outcome |
| --- | --- | --- |
| The inline task's references break on Linux and macOS | `RoslynCodeTaskFactory` takes the `<Reference Include>` paths as written, and they used `\` separators. | Fixed by removing the task (below). |
| A partial cached image fails every build | An interrupted Crossgen2 run can leave a partial DLL. `PEReader` throws `BadImageFormatException` on it, and since the task ran before the SDK could replace the file, every later build would fail the same way. | Fixed by removing the task: the build no longer reads images. A partial image is left to the SDK's incremental check, as in any ReadyToRun build without this opt-in, so no truncation test was added. |
| The no-op and test-edit timings predate the image inspection | The benchmark used the targets from before round 3. | Those rows are labeled as measured before rounds 5 to 8, and the cost of the current check is stated as unmeasured. |
| The PR description still described round 6 | It named `14ed00d9a` and six tests. | Updated for round 8 and its validation. |

`_MSTestReadyToRunInvalidateCache` now discards the intermediate `R2R` folder
when it holds a `*.r2r.dll` that is not one of the
`%(_ReadyToRunCompileList.OutputR2RImage)` paths prepared for the build.
Standalone images keep the file name of their assembly, so the build-time step
only writes a `.r2r.dll` for a compiled assembly whose name already ends in
`.r2r`, and that image is excluded. A composite image, under the current or a
previous assembly name, is not excluded, so it is found without being read.
Round 5's wildcard missed the collision, and round 6's exact name missed the
rename and a package named exactly like the composite image; this check
handles both with one wildcard match and no task to load. The removal is
self-limiting: the rebuilt folder holds only the prepared images, so the next
build reuses them.

One false positive remains. A non-composite `dotnet publish` also compiles
package assemblies outside the `Core` scope into the same folder, so if one of
them is named `*.r2r.dll`, the next `Core` build discards the folder and
recompiles the four `Core` images once. Round 7 did not have this, but such
package names are rare and the cost is a recompilation, against a task that
could fail every build.

Evidence on Windows x64, Release, with the repository SDK
`12.0.100-alpha.1.26609.104`. The tests are the round 7 tests, so the round 7
counterfactual (the `206373380` targets, which check only the current composite
image name and exclude nothing) still shows what each case protects. The
package was repacked with `dotnet pack src\MSTest\MSTest.Sdk\MSTest.Sdk.csproj
-c Release`, and the packed `ReadyToRun.targets` was byte-identical to the
worktree file. Each run started the acceptance host directly with
`--filter "FullyQualifiedName~<test>" --report-trx --hangdump
--hangdump-timeout 60m`.

| Test | Red | Green |
| --- | --- | --- |
| `EnableMSTestReadyToRun_PrecompilesOnlyMSTestAndPlatformAssembliesUnlessScopeIsAll`: an unchanged `All` build reuses the image of `MSTestReadyToRunPackageSwitch.r2r.dll`, which has the name of the test assembly's composite image | `Exclude` removed from the new check, packed SDK SHA-256 `646F9697F8CBFA8DA4D735AE377E962A889A0BB3E58F9A657A5C3937C7C56BA1`: 1 executed, 1 failed at `Assert.AreEqual(allCompilation, File.GetLastWriteTimeUtc(transitiveDependencyImage))` (`ReadyToRunSdkTests.cs:198`) with `An unchanged build should not recompile ReadyToRun images.`, exit 2. | All seven `ReadyToRunSdkTests` cases: 7 planned, 7 executed, 7 passed, 0 skipped, exit 0, checked with `verify_execution.py` (packed SDK SHA-256 `F953AE1DB1856C4F273B1D856EFCCDCCE84A1063EA81925D24EB22FBD76AA3A6`). |
| `EnableMSTestReadyToRun_CompilesOneImagePerAssemblyWhenCompositeIsRequested (True)`: after a composite publish, a build under a new assembly name discards the old composite image and recompiles standalone images | Round 7: the `206373380` targets left the old composite image. | Same run. |

The red targets were restored from the green package, and the green package was
restored byte for byte.

#### Review round 9: stamp wording and benchmark environment (2026-12-23)

The automated review of `049bea537` (round 8 merged with `main`) raised four
points. No product behavior changed; `ReadyToRun.targets` only changed in
comments.

| Finding | Evidence | Outcome |
| --- | --- | --- |
| The stamp is described as covering only compiled assemblies | `_MSTestReadyToRunInput` removes only the assemblies that the `Core` scope skips, so a package assembly that the project itself adds to `PublishReadyToRunExclude` is still hashed. | Reworded here, in the targets comments and in the PR description: the stamp tracks the package assemblies that the scope selects. A version change of such an excluded package discards the images once. |
| Inherited diagnostic variables add I/O to timed runs | `ProcessStartInfo.Environment` starts as a copy of the caller's environment, so an inherited `DOTNET_ReadyToRunLogFile` or `PROBE_JIT_COUNT` would make every timed launch write a file. | Fixed: the benchmark removes both, and only the traced launches set them. |
| The trace check does not verify the RID and TFM path | The RID-less `il`, `core`, `group` and `net11` builds copy the unmodified IL from `lib/<tfm>` to the app root (`Microsoft.Testing.Platform.dll` is 1,880,576 bytes there and 4,050,944 bytes under `runtimes/win-x64/lib/net10.0`), so the only ReadyToRun copies are the RID assets. An IL file on `DOTNET_ReadyToRunExcludeList` still logs `Ready to Run header not found` (checked on the `il` app), so `excluded` can only match a ReadyToRun image as well. The recorded traces show every packaged DLL loading from `runtimes\win-x64\lib\net10.0` (`net11.0` for `net11`) in those modes. | Not changed: each expected status already implies the RID asset. |
| The agent guide limited the output to the build machine | ReadyToRun output depends on the runtime identifier and a compatible runtime, not on the machine. | Reworded in `docs/mtp-for-agents.md`. |

### Recommendation

1. **Do not add R2R images to the NuGet packages now.** They do not start tests
   faster than the opt-in, and every consumer would pay for them: 13.65 MB more
   for two RIDs and an estimated 41 MB for six, with images for every supported
   TFM. Shipping them in the MTP package would also extend the benefit to other
   MTP frameworks, unlike the MSTest-only opt-in. Reconsider when short-lived
   environments, such as CI and cloud agents, that start fewer test processes
   than the cheaper opt-in needs to repay become an important target, or when
   the SDK offers a supported mechanism. Requirements in that case: separate
   images for each supported TFM, only the needed RIDs, signing, symbols,
   servicing, trimming and AOT validation.
2. **Make the opt-in cheaper (implemented 2026-12-21, partly).** By default the
   opt-in now precompiles only the MTP and MSTest assemblies
   (`MSTestReadyToRunScope=Core`) and `MSTestReadyToRunScope=All` precompiles every
   package assembly; see [Core scope implementation](#core-scope-implementation-2026-12-21).
   Defaulting `DisableTransitiveFrameworkReferenceDownloads` was **dropped**: it
   breaks a restore with `NETSDK1185` when a transitive ASP.NET Core framework
   reference needs a pack that is not cached, so it is documented as an opt-in
   for projects without ASP.NET Core or Windows Desktop references. Linux and
   macOS are still unvalidated. Then recommend the opt-in for persistent agent
   and mutation-testing loops.
3. **Reduce telemetry's per-process cost.** It is comparable to the entire R2R
   gain and affects every MTP framework without changing package size. Measure
   the real endpoint first, then consider not blocking exit on the send,
   batching it to a later run, or replacing the OpenTelemetry and Azure Monitor
   stack for this payload.
4. **Later:** reduce registration work in unused extensions and startup async
   instantiations, and measure actual mutation and agent throughput on Linux.

No release pipeline or default was changed.

## Open questions

- A supported .NET SDK build-time R2R entry point would remove the dependency
  on SDK targets that are not a documented extension point; request it from
  the SDK team.
- The opt-in downloads the ASP.NET Core and Windows Desktop runtime packs
  (about 52 MB) that a test application may not need, and
  `DisableTransitiveFrameworkReferenceDownloads` cannot be defaulted safely
  (`NETSDK1185`). An SDK option that downloads only the runtime packs of the
  frameworks that are actually referenced would remove that cost.
- Not validated for the SDK build hook: Linux/macOS, Arm64, multi-targeted
  projects, Visual Studio builds and debugging, cold starts, and the original
  telemetry chart's P95/P99 cases. The VSTest/NativeAOT build errors were
  added without a dedicated test.
- `dotnet publish` shares `obj/<configuration>/<tfm>/<rid>/R2R` with the build
  path, and the SDK only compares timestamps there. The stamp that discards
  images after a toolchain or package change runs only on the build path, as it
  did before the scope change. So a publish after a package-version switch that
  changes no imported file (for example a `-p:`-driven version of a package
  without build assets, in `All` scope) could reuse the previous version's
  image. Not reproduced; found by review. Adding the stamp to
  `@(_ReadyToRunCompilerInputs)` from a target that also runs when
  `_IsPublishing` is `true` would close it.
- A `dotnet publish` that builds first deletes the stamp: its inner build skips
  the build-time step, so `IncrementalClean` removes the stamp that the
  previous build recorded, and the next build recompiles every image. Observed
  in review round 5 with SDK `10.0.116`; `main` has the same guard and stamp.
