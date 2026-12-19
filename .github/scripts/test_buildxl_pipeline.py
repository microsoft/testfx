#!/usr/bin/env python3
"""Focused CI contracts for native BuildXL builds and retained build evidence."""

from __future__ import annotations

import base64
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile
import unittest
import uuid
import xml.etree.ElementTree as ET

import yaml


ROOT = Path(__file__).resolve().parents[2]
JOURNAL_STEP = "Initialize BuildXL change journal"
CACHE_STEP = "Cache BuildXL actions"
BUILD_STEP = "Build repository with BuildXL"
TEST_STEP = "Run unit tests"
COLLECT_STEP = "Collect BuildXL engine and project logs"
PUBLISH_STEP = "Publish BuildXL build logs"
SUMMARY_STEP = "Summarize BuildXL cache reuse"
DISCARD_STEP = "Discard pull-request BuildXL cache snapshot"
MAC_CACHE_HELPER = "Initialize-VisualStudioTelemetryMacCache"
GETMAC_OUTPUT = "\n".join(
    [
        "",
        "Physical Address    Transport Name",
        "=================== ==========================================================",
        "00-00-00-00-00-00   Media disconnected",
        r"3C-52-82-AB-CD-EF   \Device\Tcpip_{6B29FC40-CA47-1067-B31D-00DD010662DA}",
        r"0A-1B-2C-3D-4E-5F   \Device\Tcpip_{0F0E0D0C-0B0A-0908-0706-050403020100}",
    ]
)
# Visual Studio telemetry hashes the first non-zero address exactly as getmac prints it.
SEEDED_MAC_HASH = "s:" + hashlib.sha256(b"3C-52-82-AB-CD-EF").hexdigest()
CACHED_HASH = "0123456789abcdef" * 4
PACK_ONLY_PROPERTIES = {
    "TestFxBuildXLPack": "true",
    "ArtifactsPackagesDir": "PACKAGES\\",
    "CustomAfterMicrosoftCommonCrossTargetingTargets": "MSBUILD.targets",
}


def mappings(value):
    """Visit parsed YAML mappings, including compile-time conditional branches."""
    if isinstance(value, dict):
        yield value
        for child in value.values():
            yield from mappings(child)
    elif isinstance(value, list):
        for child in value:
            yield from mappings(child)


def file_contents(root: Path) -> dict[str, bytes]:
    return {
        path.relative_to(root).as_posix(): path.read_bytes()
        for path in root.rglob("*")
        if path.is_file()
    }


class BuildXLPipelineTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls) -> None:
        cls.pipeline = yaml.safe_load(
            (ROOT / "azure-pipelines.yml").read_text(encoding="utf-8")
        )
        cls.template = yaml.safe_load(
            (ROOT / "eng" / "pipelines" / "jobs" / "buildxl.yml").read_text(
                encoding="utf-8"
            )
        )
        cls.job = cls.template["jobs"][0]
        cls.raw_steps = cls.job["steps"]
        # Flatten compile-time conditional step groups so steps can be found and ordered by position.
        cls.steps = []
        for entry in cls.raw_steps:
            keys = list(entry)
            if len(keys) == 1 and keys[0].startswith("${{"):
                cls.steps.extend(entry[keys[0]])
            else:
                cls.steps.append(entry)

    def step(self, display_name: str) -> dict:
        matches = [
            step for step in self.steps if step.get("displayName") == display_name
        ]
        self.assertEqual(1, len(matches), f"Expected one step named {display_name!r}.")
        return matches[0]

    def test_buildxl_is_enabled_by_default_independently_of_skip_tests(self) -> None:
        parameters = [
            parameter
            for parameter in self.pipeline["parameters"]
            if parameter["name"] == "EnableBuildXL"
        ]
        self.assertEqual(1, len(parameters))
        self.assertEqual("boolean", parameters[0]["type"])
        self.assertIs(True, parameters[0]["default"])
        build_stage = next(
            stage for stage in self.pipeline["stages"] if stage.get("stage") == "build"
        )
        gate = "${{ if and(eq(parameters.EnableBuildXL, true), ne(variables._UseWindowsBuildXLPilot, 'true')) }}"
        imports = [
            entry[gate] for entry in build_stage["jobs"] if gate in entry
        ]
        # A direct build-stage gate cannot be nested under SkipTests; SkipTests is forwarded to the test step only.
        self.assertEqual(
            [
                [
                    {
                        "template": "/eng/pipelines/jobs/buildxl.yml",
                        "parameters": {"SkipTests": "${{ parameters.SkipTests }}"},
                    }
                ]
            ],
            imports,
        )
        all_imports = [
            node["template"]
            for node in mappings(self.pipeline)
            if node.get("template") == "/eng/pipelines/jobs/buildxl.yml"
        ]
        self.assertEqual(["/eng/pipelines/jobs/buildxl.yml"], all_imports)
        self.assertNotIn("SkipTests", self.job.get("condition", ""))

        linux_gate = "${{ if and(eq(parameters.EnableBuildXL, true), ne(variables._UseLinuxBuildXLPilot, 'true')) }}"
        self.assertEqual(
            [[{"template": "/eng/pipelines/jobs/buildxl-linux.yml"}]],
            [entry[linux_gate] for entry in build_stage["jobs"] if linux_gate in entry],
        )
        self.assertEqual(
            ["/eng/pipelines/jobs/buildxl-linux.yml"],
            [
                node["template"] for node in mappings(self.pipeline)
                if node.get("template") == "/eng/pipelines/jobs/buildxl-linux.yml"
            ],
        )

    def test_linux_side_by_side_leg_reuses_the_pilot_build_with_a_discarded_pr_cache(self) -> None:
        template = yaml.safe_load(
            (ROOT / "eng" / "pipelines" / "jobs" / "buildxl-linux.yml").read_text(encoding="utf-8")
        )
        job, = template["jobs"]
        arcade = next(node for node in mappings(self.pipeline) if node.get("job") == "Linux")
        self.assertEqual("LinuxBuildXL", job["job"])
        self.assertEqual("DetectChanges", job["dependsOn"])
        self.assertEqual(arcade["pool"], job["pool"])
        for clause in (
            "ne(dependencies.DetectChanges.outputs['detect.xmlDocsOnly'], 'true')",
            "ne(dependencies.DetectChanges.outputs['detect.hasProductChanges'], 'false')",
        ):
            self.assertIn(clause, arcade["condition"])
            self.assertIn(clause, job["condition"])
        self.assertEqual("Release", job["variables"]["_BuildConfig"])
        self.assertEqual(
            {"Codeql.SkipTaskAutoInjection": True, "skipComponentGovernanceDetection": True},
            job["variables"]["${{ if eq(variables['System.TeamProject'], 'public') }}"],
        )
        for node in mappings(job):
            self.assertNotIn("continueOnError", node)

        pr_gate = "${{ if eq(variables['Build.Reason'], 'PullRequest') }}"
        steps = job["steps"]
        checkout, cache, build, check_logs, publish, discard = steps
        self.assertEqual({"checkout": "self", "fetchDepth": 1, "clean": True, "persistCredentials": False}, checkout)
        self.assertEqual("Cache@2", cache["task"])
        self.assertEqual({"template": "/eng/pipelines/steps/build-linux-buildxl-pilot.yml"}, build)

        # The cache is the driver's -OutputId linux-pr-pilot cache directory, so warm runs reuse prior actions.
        pilot = (ROOT / "eng" / "pipelines" / "steps" / "build-linux-buildxl-pilot.yml").read_text(encoding="utf-8")
        self.assertIn("-OutputId linux-pr-pilot", pilot)
        self.assertEqual(
            "$(Build.SourcesDirectory)/artifacts/buildxl-runs/linux-pr-pilot", job["variables"]["BuildXLOutput"]
        )
        self.assertEqual("$(BuildXLOutput)/cache", cache["inputs"]["path"])
        self.assertTrue(cache["inputs"]["key"].startswith('"$(BuildXLCacheKeyPrefix)" | "$(Agent.OS)"'))
        self.assertTrue(cache["inputs"]["key"].endswith('| "$(Build.BuildId)" | "$(System.JobAttempt)"'))
        self.assertTrue(cache["inputs"]["restoreKeys"].startswith('"buildxl-linux-actions-v1" |'))
        self.assertEqual(
            "buildxl-linux-pr-discard-v1", job["variables"][pr_gate]["BuildXLCacheKeyPrefix"]
        )
        self.assertEqual(
            "buildxl-linux-actions-v1", job["variables"]["${{ else }}"]["BuildXLCacheKeyPrefix"]
        )

        # The pilot template copies logs here; publish them whenever the copy produced any.
        self.assertIn(
            "TargetFolder: '$(Build.SourcesDirectory)/artifacts/log/$(_BuildConfig)/BuildXL'", pilot
        )
        self.assertEqual(
            "$(Build.SourcesDirectory)/artifacts/log/$(_BuildConfig)/BuildXL", job["variables"]["BuildXLLogs"]
        )
        self.assertEqual("always()", check_logs["condition"])
        self.assertEqual("PublishPipelineArtifact@1", publish["task"])
        self.assertEqual("and(always(), eq(variables.BuildXLHasEvidence, 'True'))", publish["condition"])
        self.assertEqual("$(BuildXLLogs)", publish["inputs"]["targetPath"])
        self.assertEqual(
            "buildxl-linux-$(_BuildConfig)-Attempt$(System.JobAttempt)", publish["inputs"]["artifact"]
        )
        discard_step, = discard[pr_gate]
        self.assertEqual("succeeded()", discard_step["condition"])
        self.assertIn('cache="$(BuildXLOutput)/cache"', discard_step["bash"])

    def test_windows_pilot_only_replaces_the_existing_windows_matrix(self) -> None:
        pilot = next(
            item for item in self.pipeline["parameters"]
            if item["name"] == "EnableWindowsBuildXLPilot"
        )
        self.assertIs(False, pilot["default"])
        activation = next(
            item["value"] for item in self.pipeline["variables"]
            if item.get("name") == "_UseWindowsBuildXLPilot"
        )
        self.assertEqual(
            "${{ and(parameters.EnableWindowsBuildXLPilot, eq(variables['Build.Reason'], 'Manual'), "
            "startsWith(variables['Build.SourceBranch'], 'refs/heads/dev/')) }}",
            activation,
        )
        gate = "${{ if eq(variables._UseWindowsBuildXLPilot, 'true') }}"
        windows = next(node for node in mappings(self.pipeline) if node.get("job") == "Windows")
        for node in mappings(self.pipeline):
            if node.get("template") == "/eng/pipelines/steps/build-test-windows.yml":
                parameters = node["parameters"]
                expected = {"UseBuildXLPilot": True} if node in windows["steps"] else None
                self.assertEqual(expected, parameters.get(gate))
                self.assertEqual(
                    [expected] if expected is not None else [],
                    [item for item in mappings(parameters) if "UseBuildXLPilot" in item],
                )
        self.assertIn({gate: [{"checkout": "self", "clean": True}]}, windows["steps"])
        self.assertCountEqual(["Debug", "Release"], windows["strategy"]["matrix"])

    def test_linux_pilot_replaces_only_the_linux_arcade_build_and_fails_closed(self) -> None:
        pilot = next(
            item for item in self.pipeline["parameters"]
            if item["name"] == "EnableLinuxBuildXLPilot"
        )
        self.assertIs(False, pilot["default"])
        activation = next(
            item["value"] for item in self.pipeline["variables"]
            if item.get("name") == "_UseLinuxBuildXLPilot"
        )
        self.assertEqual(
            "${{ and(parameters.EnableLinuxBuildXLPilot, eq(variables['Build.Reason'], 'Manual'), "
            "startsWith(variables['Build.SourceBranch'], 'refs/heads/dev/')) }}",
            activation,
        )
        gate = "${{ if eq(variables._UseLinuxBuildXLPilot, 'true') }}"
        linux = next(node for node in mappings(self.pipeline) if node.get("job") == "Linux")
        steps = linux["steps"]
        self.assertIn({gate: [{"checkout": "self", "clean": True}]}, steps)
        index = next(
            i for i, step in enumerate(steps)
            if step.get(gate) == [{"template": "/eng/pipelines/steps/build-linux-buildxl-pilot.yml"}]
        )
        arcade, = steps[index + 1]["${{ else }}"]
        self.assertTrue(arcade["script"].startswith("eng/common/cibuild.sh"))
        self.assertEqual("Build", arcade["displayName"])
        self.assertTrue(
            any(step.get("template") == "/eng/pipelines/steps/test-non-windows.yml"
                for step in mappings(steps[index + 2:]))
        )

        template = yaml.safe_load(
            (ROOT / "eng" / "pipelines" / "steps" / "build-linux-buildxl-pilot.yml").read_text(
                encoding="utf-8"
            )
        )
        defaults = {item["name"]: item["default"] for item in template["parameters"]}
        driver = (ROOT / "eng" / "buildxl.ps1").read_text(encoding="utf-8")
        self.assertIn(f"$version = '{defaults['BuildXLVersion']}'", driver)
        self.assertIn(
            f"'linux-x64' = '{defaults['BuildXLLinuxPackageSha256'].upper()}'", driver
        )
        self.assertEqual(
            [
                "Check BuildXL Linux sandbox prerequisites",
                "Provision verified BuildXL eBPF runner",
                "Prepare BuildXL pilot SDK and runtimes",
                "Build and pack with BuildXL",
                "Stage Linux BuildXL shipping packages",
                "Publish Linux BuildXL package evidence",
                "Collect Linux BuildXL pilot logs",
            ],
            [step["displayName"] for step in template["steps"]],
        )
        (
            preflight,
            provision,
            prepare,
            build,
            stage_packages,
            publish_packages,
            collect,
        ) = template["steps"]
        self.assertIn("6.6", preflight["bash"])
        self.assertIn('tools="/opt/testfx-buildxl/$version"', provision["bash"])
        copy_package = 'sudo -n install -o root -g root -m 644 "$download" "$package"'
        verify_package = '  $package" | sha256sum -c -'
        self.assertLess(provision["bash"].index(copy_package), provision["bash"].index(verify_package))
        self.assertLess(
            provision["bash"].index(verify_package), provision["bash"].index("extractall")
        )
        self.assertIn("setcap cap_sys_admin,cap_bpf,cap_sys_ptrace+ep", provision["bash"])
        self.assertIn('"$tools/deployment/bxl-ebpf-runner"', provision["bash"])
        self.assertIn("/t:InstallDotNetCore", prepare["script"])
        self.assertEqual("Build", build["name"])
        for argument in (
            "-Project NonWindowsTests.slnf", "-Pack", "-ConventionalLayout",
            "-FastAcceptanceTest", "-CI", "-ToolsDirectory '/opt/testfx-buildxl'",
        ):
            self.assertIn(argument, build["pwsh"])
        self.assertTrue(build["pwsh"].rstrip().endswith("exit $LASTEXITCODE"))
        self.assertIn("Shipping", stage_packages["bash"])
        self.assertIn("*.nupkg", stage_packages["bash"])
        self.assertIn("sha256sum", stage_packages["bash"])
        self.assertIn("produced no Shipping NuGet packages", stage_packages["bash"])
        self.assertEqual("PublishPipelineArtifact@1", publish_packages["task"])
        self.assertEqual(
            "linux-buildxl-package-evidence-Attempt$(System.JobAttempt)",
            publish_packages["inputs"]["artifact"],
        )
        self.assertIn(
            "buildxl-linux-pilot-packages", publish_packages["inputs"]["targetPath"]
        )
        self.assertNotIn("verify-nupkgs.ps1", yaml.safe_dump(template["steps"]))
        for step in (
            preflight, provision, prepare, build, stage_packages, publish_packages
        ):
            self.assertEqual("succeeded()", step.get("condition", "succeeded()"))
            self.assertIs(False, step.get("continueOnError", False))
        self.assertEqual("always()", collect["condition"])

    def test_linux_pilot_preflight_checks_linker_cache(self) -> None:
        bash = shutil.which("bash")
        if bash is None:
            self.skipTest("Bash is required to exercise the Linux preflight.")
        template = yaml.safe_load(
            (ROOT / "eng" / "pipelines" / "steps" / "build-linux-buildxl-pilot.yml").read_text(
                encoding="utf-8"
            )
        )
        preflight = next(
            step["bash"] for step in template["steps"]
            if step["displayName"] == "Check BuildXL Linux sandbox prerequisites"
        )
        fixture = r"""
PATH="/usr/bin:/bin:$PATH"
uname() { echo 6.8.0-test; }
setcap() { return 0; }
python3() { return 0; }
sudo() { [[ "$*" == "-n true" ]]; }
mountpoint() { [[ "$*" == "-q /sys/fs/bpf" ]]; }
mount() { echo 'bpf on /sys/fs/bpf type bpf (rw)'; }
ldconfig() {
    [[ "$*" == "-p" ]] || return 2
    [[ "$fixture" != query-failure ]] || return 42
    printf 'libelf.so.1 (libc6) => /fixture/libelf.so.1\n'
    if [[ "$fixture" == complete ]]; then
        printf 'libz.so.1 (libc6) => /fixture/libz.so.1\n'
    fi
    printf 'libz.so.1.2 (libc6) => /fixture/libz.so.1.2\n'
    printf 'libnuma.so.1 (libc6) => /fixture/libnuma.so.1\n'
    # Put the matches before far more data than fits in a pipe buffer.
    printf 'libfixture%s.so.1 (libc6) => /fixture/libfixture.so.1\n' {1..8192}
}
"""
        env = os.environ.copy()
        env.pop("BASH_ENV", None)
        for scenario, diagnostic in (
            ("complete", None),
            ("missing-library", "missing libz.so.1 (libelf1, zlib1g and libnuma1 are required)."),
            ("query-failure", "could not query the dynamic linker cache."),
        ):
            with self.subTest(scenario=scenario):
                result = subprocess.run(
                    [bash, "--noprofile", "--norc", "-s"],
                    input=f"fixture={scenario}\n{fixture}{preflight}",
                    env=env, capture_output=True, text=True, timeout=30, check=False,
                )
                output = result.stdout.splitlines()
                reached_mount = "bpffs: bpf on /sys/fs/bpf type bpf (rw)"
                if diagnostic is None:
                    self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                    self.assertEqual(
                        ["Found libelf.so.1 in linker cache:", "Found libz.so.1 in linker cache:",
                         "Found libnuma.so.1 in linker cache:"],
                        [line for line in output if line.startswith("Found ")],
                    )
                    self.assertIn(reached_mount, output)
                else:
                    self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                    self.assertIn(
                        f"##vso[task.logissue type=error]BuildXL Linux pilot preflight: {diagnostic}",
                        output,
                    )
                    self.assertNotIn(reached_mount, output)

    def test_windows_pilot_keeps_package_and_test_consumers_after_one_producer(self) -> None:
        template = yaml.safe_load(
            (ROOT / "eng" / "pipelines" / "steps" / "build-test-windows.yml").read_text(
                encoding="utf-8"
            )
        )
        pilot = next(item for item in template["parameters"] if item["name"] == "UseBuildXLPilot")
        self.assertIs(False, pilot["default"])
        steps = template["steps"]
        gate = "${{ if eq(parameters.UseBuildXLPilot, true) }}"
        index = next(i for i, step in enumerate(steps) if gate in step)
        prepare, build, verify, collect = steps[index][gate]
        self.assertIn("/t:InstallDotNetCore", prepare["pwsh"])
        self.assertIn("-disablePipelineSetResult", prepare["pwsh"])
        self.assertTrue(prepare["pwsh"].rstrip().endswith("exit $LASTEXITCODE"))
        for argument in (
            "-MSBuildRuntime FullFramework", "-Pack", "-ConventionalLayout",
            "-FastAcceptanceTest", "-CI",
        ):
            self.assertIn(argument, build["pwsh"])
        self.assertTrue(build["pwsh"].rstrip().endswith("exit $LASTEXITCODE"))
        self.assertIn(r".\eng\verify-nupkgs.ps1", verify["pwsh"])
        for step in (prepare, build, verify):
            self.assertEqual("succeeded()", step.get("condition", "succeeded()"))
            self.assertIs(False, step.get("continueOnError", False))
        self.assertEqual("always()", collect["condition"])
        arcade, = steps[index + 1]["${{ else }}"]
        self.assertIn(r"eng\common\CIBuild.cmd", arcade["script"])
        self.assertEqual("Build", arcade["name"])
        self.assertEqual("Build", build["name"])
        remaining_steps = list(mappings(steps[index + 2:]))
        self.assertTrue(
            any(step.get("template") == "/eng/pipelines/steps/test-acceptance-helix.yml"
                for step in remaining_steps)
        )
        self.assertTrue(
            any(step.get("template") == "/eng/pipelines/steps/test-windows-configuration-tests.yml"
                for step in remaining_steps)
        )

    def test_skip_tests_removes_only_the_unit_test_step(self) -> None:
        self.assertEqual(
            [{"name": "SkipTests", "type": "boolean", "default": False}],
            self.template["parameters"],
        )
        gate = "${{ if eq(parameters.SkipTests, false) }}"
        self.assertEqual(
            [[self.step(TEST_STEP)]],
            [entry[gate] for entry in self.raw_steps if gate in entry],
        )
        for name in (BUILD_STEP, COLLECT_STEP, PUBLISH_STEP):
            self.assertIn(self.step(name), self.raw_steps, name)

    def test_pipeline_does_not_import_the_legacy_benchmark(self) -> None:
        names = [parameter["name"] for parameter in self.pipeline["parameters"]]
        self.assertNotIn("EnableBuildXLPerformance", names)
        for node in mappings(self.pipeline):
            if "template" in node:
                self.assertNotRegex(
                    node["template"], r"(?i)buildxl-performance|benchmark"
                )

    def test_buildxl_job_uses_debug_and_release_matrix(self) -> None:
        self.assertEqual(["BuildXL"], [job["job"] for job in self.template["jobs"]])
        self.assertEqual(
            {
                "Debug": {"BuildXLConfiguration": "Debug"},
                "Release": {"BuildXLConfiguration": "Release"},
            },
            self.job["strategy"]["matrix"],
        )

    def test_buildxl_job_gate_includes_product_or_sample_changes_and_fails_open(self) -> None:
        # Source mapping: DetectChanges job -> detect step -> named output variables.
        self.assertEqual("DetectChanges", self.job["dependsOn"])
        # Comparing with 'false', rather than requiring 'true', keeps missing outputs fail-open.
        expected_condition = """
            and(
                succeededOrFailed(),
                ne(dependencies.DetectChanges.outputs['detect.infrastructureOnly'], 'true'),
                ne(dependencies.DetectChanges.outputs['detect.xmlDocsOnly'], 'true'),
                or(
                    ne(dependencies.DetectChanges.outputs['detect.hasProductChanges'], 'false'),
                    ne(dependencies.DetectChanges.outputs['detect.hasSamplesChanges'], 'false')
                )
            )
        """
        self.assertEqual(
            "".join(expected_condition.split()),
            "".join(self.job["condition"].split()),
        )

    def test_checkout_and_nuget_cache_are_job_isolated(self) -> None:
        checkouts = [step for step in self.steps if "checkout" in step]
        self.assertEqual(1, len(checkouts))
        self.assertEqual("self", checkouts[0]["checkout"])
        self.assertIs(True, checkouts[0]["clean"])
        self.assertIs(False, checkouts[0]["persistCredentials"])
        self.assertEqual(
            r"$(Build.SourcesDirectory)\.packages",
            self.job["variables"]["NUGET_PACKAGES"],
        )

    def test_change_journal_is_initialized_before_cache_and_build(self) -> None:
        journal = self.step(JOURNAL_STEP)
        checkout = next(step for step in self.steps if "checkout" in step)
        self.assertIs(True, journal.get("enabled", True))
        self.assertNotIn("condition", journal)
        self.assertLess(self.steps.index(checkout), self.steps.index(journal))
        self.assertLess(self.steps.index(journal), self.steps.index(self.step(CACHE_STEP)))
        self.assertLess(self.steps.index(journal), self.steps.index(self.step(BUILD_STEP)))

    def test_action_cache_uses_qualified_immutable_key_and_compatible_restore_prefix(self) -> None:
        inputs = self.step(CACHE_STEP)["inputs"]
        suffix = [
            '"$(Agent.OS)"',
            '"$(BuildXLConfiguration)"',
            r"eng\buildxl.ps1,eng\buildxl\config.dsc,eng\buildxl\msbuild.targets",
        ]
        self.assertEqual(
            ['"$(BuildXLCacheKeyPrefix)"'] + suffix
            + ["global.json", '"$(Build.BuildId)"', '"$(System.JobAttempt)"'],
            inputs["key"].split(" | "),
        )
        self.assertEqual(
            [
                " | ".join(['"buildxl-actions-v1"'] + suffix),
                " | ".join(
                    [
                        '"buildxl-actions-v1"',
                        '"$(Agent.OS)"',
                        '"$(BuildXLConfiguration)"',
                        "global.json",
                        r"eng\buildxl.ps1,eng\buildxl\config.dsc,eng\buildxl\msbuild.targets",
                    ]
                ),
            ],
            inputs["restoreKeys"].strip().splitlines(),
        )

    def test_pull_requests_save_under_a_prefix_no_restore_key_matches(self) -> None:
        # Non-PR runs save the snapshots every later run restores; PR saves must never be selected by restoreKeys.
        variables = self.job["variables"]
        self.assertEqual(
            {"BuildXLCacheKeyPrefix": "buildxl-pr-discard-v1"},
            variables["${{ if eq(variables['Build.Reason'], 'PullRequest') }}"],
        )
        self.assertEqual(
            {"BuildXLCacheKeyPrefix": "buildxl-actions-v1"}, variables["${{ else }}"]
        )
        restore_prefix = self.step(CACHE_STEP)["inputs"]["restoreKeys"].split(" | ")[0]
        self.assertEqual('"buildxl-actions-v1"', restore_prefix)

    def test_pull_request_cache_snapshot_is_discarded_last(self) -> None:
        gate = "${{ if eq(variables['Build.Reason'], 'PullRequest') }}"
        discard = self.step(DISCARD_STEP)
        self.assertEqual([[discard]], [entry[gate] for entry in self.raw_steps if gate in entry])
        self.assertEqual("succeeded()", discard["condition"])
        self.assertIs(discard, self.steps[-1])
        with tempfile.TemporaryDirectory(prefix="buildxl-pipeline-tests-") as directory:
            sources = Path(directory) / "source checkout"
            cache = sources / "artifacts" / "buildxl" / "cache"
            (cache / "EngineCache").mkdir(parents=True)
            (cache / "EngineCache" / "FingerprintStore").write_bytes(b"large snapshot")
            for run in (1, 2):
                with self.subTest(run=run):
                    process = self.run_step(DISCARD_STEP, sources, {})
                    self.assertEqual(0, process.returncode, process.stdout + process.stderr)
                    self.assertEqual(["discarded.txt"], [p.name for p in cache.iterdir()])
            discarded = [p for p in cache.parent.iterdir() if p.name.startswith("cache-discarded-")]
            self.assertEqual(2, len(discarded))
            self.assertEqual(
                [b"large snapshot"],
                [p.read_bytes() for d in discarded for p in d.rglob("FingerprintStore")],
            )

    def run_step(
        self,
        display_name: str,
        sources: Path,
        env: dict[str, str],
        working_directory: Path | None = None,
    ) -> subprocess.CompletedProcess:
        script = self.step(display_name)["pwsh"].replace(
            "$(Build.SourcesDirectory)", str(sources).replace("'", "''")
        ).replace("$(BuildXLConfiguration)", "Debug")
        self.assertNotRegex(script, r"\$\([A-Za-z][A-Za-z0-9.]*\)")
        command = base64.b64encode(
            ("$ErrorActionPreference = 'Stop'\n" + script).encode("utf-16-le")
        ).decode("ascii")
        return subprocess.run(
            ["pwsh", "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand", command],
            cwd=working_directory or sources.parent,
            capture_output=True,
            text=True,
            timeout=60,
            env={**os.environ, **env},
            check=False,
        )

    def test_cache_summary_runs_always_between_tests_and_collection(self) -> None:
        summary = self.step(SUMMARY_STEP)
        self.assertEqual("always()", summary["condition"])
        self.assertLess(self.steps.index(self.step(TEST_STEP)), self.steps.index(summary))
        self.assertLess(self.steps.index(summary), self.steps.index(self.step(COLLECT_STEP)))

    def test_cache_summary_reports_engine_reuse_and_pipeline_restore(self) -> None:
        with tempfile.TemporaryDirectory(prefix="buildxl-pipeline-tests-") as directory:
            sources = Path(directory) / "source checkout"
            logs = sources / "artifacts" / "buildxl" / "logs"
            logs.mkdir(parents=True)
            (logs / "BuildXL.stats").write_text(
                "\n".join(
                    [
                        "TimeToFirstPipMs=14446",
                        "PipExecution.CacheMissesForDescriptorsDueToStrongFingerprints=3",
                        "PipExecution.CacheMissesForDescriptorsDueToWeakFingerprints=187",
                        "PipExecution.CacheMissesForDescriptorsDueToStrongFingerprints_Frontier=1",
                        "PipExecution.CacheMissesForDescriptorsDueToWeakFingerprints_Frontier=3",
                        "TotalProcessPips=226",
                        "ProcessPipCacheHits=36",
                        "ProcessPipCacheMisses=190",
                        "TimeToEngineRunCompleteMs=766057",
                        "Malformed=not-a-number",
                    ]
                ),
                encoding="utf-8",
            )
            process = self.run_step(
                SUMMARY_STEP,
                sources,
                {
                    "BUILDXLCONFIGURATION": "Release",
                    "BUILD_REASON": "PullRequest",
                    "BUILDXLCACHERESTORED": "inexact",
                    "SYSTEM_JOBATTEMPT": "2",
                },
            )
            self.assertEqual(0, process.returncode, process.stdout + process.stderr)
            self.assertEqual(
                {
                    "SchemaVersion": 1,
                    "Configuration": "Release",
                    "BuildReason": "PullRequest",
                    "PipelineCacheRestored": "inexact",
                    "ProcessPips": 226,
                    "CacheHits": 36,
                    "CacheMisses": 190,
                    "HitRatePercent": 15.9,
                    "WeakFingerprintMisses": 187,
                    "StrongFingerprintMisses": 3,
                    "FrontierWeakFingerprintMisses": 3,
                    "FrontierStrongFingerprintMisses": 1,
                    "TimeToFirstPipMs": 14446,
                    "EngineRunMs": 766057,
                },
                json.loads((logs / "cache-summary.json").read_text(encoding="utf-8-sig")),
            )
            markdown = logs / "cache-summary.md"
            self.assertEqual(
                """## BuildXL cache (Release)

| Metric | Value |
| --- | ---: |
| Configuration | Release |
| BuildReason | PullRequest |
| PipelineCacheRestored | inexact |
| ProcessPips | 226 |
| CacheHits | 36 |
| CacheMisses | 190 |
| HitRatePercent | 15.9 |
| WeakFingerprintMisses | 187 |
| StrongFingerprintMisses | 3 |
| FrontierWeakFingerprintMisses | 3 |
| FrontierStrongFingerprintMisses | 1 |
| TimeToFirstPipMs | 14446 |
| EngineRunMs | 766057 |

Per-pip miss reasons: `logs/BuildXL.CacheMiss.log` in artifact `buildxl-Release-Attempt2`.
""",
                markdown.read_text(encoding="utf-8-sig").replace("\r\n", "\n"),
            )
            self.assertIn(f"##vso[task.uploadsummary]{markdown}", process.stdout.splitlines())

    def test_cache_summary_without_engine_statistics_succeeds_without_output(self) -> None:
        with tempfile.TemporaryDirectory(prefix="buildxl-pipeline-tests-") as directory:
            sources = Path(directory) / "source checkout"
            sources.mkdir()
            process = self.run_step(SUMMARY_STEP, sources, {})
            self.assertEqual(0, process.returncode, process.stdout + process.stderr)
            self.assertNotIn("##vso[", process.stdout)
            self.assertFalse((sources / "artifacts").exists())

    def test_native_build_explains_cache_misses_against_the_restored_fingerprint_store(self) -> None:
        driver = (ROOT / "eng" / "buildxl.ps1").read_text(encoding="utf-8")
        invocation = re.search(r"& \$bxl (?:.*`\r?\n)*.*", driver)
        self.assertIsNotNone(invocation)
        self.assertIn("/cacheMiss+", invocation.group(0).split())
        self.assertIn("\"/cacheDirectory:$(Join-Path $output 'cache')\"", invocation.group(0))

    def test_action_cache_restores_only_actions_between_checkout_and_native_build(self) -> None:
        cache = self.step(CACHE_STEP)
        self.assertEqual("Cache@2", cache["task"])
        self.assertEqual(
            [cache],
            [
                step for step in self.steps
                if step.get("task", "").partition("@")[0] == "Cache"
            ],
        )
        self.assertEqual(
            {"key", "restoreKeys", "path", "cacheHitVar"}, set(cache["inputs"])
        )
        self.assertEqual(
            r"$(Build.SourcesDirectory)\artifacts\buildxl\cache",
            cache["inputs"]["path"],
        )
        self.assertEqual("BuildXLCacheRestored", cache["inputs"]["cacheHitVar"])
        self.assertIs(True, cache.get("enabled", True))
        self.assertNotIn("condition", cache)
        checkout = next(step for step in self.steps if "checkout" in step)
        self.assertLess(self.steps.index(checkout), self.steps.index(cache))
        self.assertLess(self.steps.index(cache), self.steps.index(self.step(BUILD_STEP)))

    def test_action_cache_hit_never_skips_native_build(self) -> None:
        build = self.step(BUILD_STEP)
        self.assertIs(True, build.get("enabled", True))
        self.assertNotIn("condition", build)
        for node in mappings(self.job):
            self.assertNotIn("BuildXLCacheRestored", node.get("condition", ""))

    def test_public_project_retains_codeql_and_cg_injection_policy(self) -> None:
        self.assertEqual(
            {
                "Codeql.SkipTaskAutoInjection": True,
                "skipComponentGovernanceDetection": True,
            },
            self.job["variables"][
                "${{ if eq(variables['System.TeamProject'], 'public') }}"
            ],
        )

    def test_native_build_targets_full_solution_and_preserves_exit_code(self) -> None:
        # Pin the complete command: no redirection, wrapper, or fallback can replace it. Desktop MSBuild keeps UWP,
        # so the side-by-side leg packs the same packages as the Arcade Windows build.
        lines = self.step(BUILD_STEP)["pwsh"].strip().splitlines()
        self.assertEqual(
            "$statsPath = '$(Build.SourcesDirectory)\\artifacts\\buildxl\\logs\\BuildXL.stats'",
            lines[1],
        )
        self.assertEqual(
            "if (Test-Path -LiteralPath $statsPath -PathType Leaf) {",
            lines[2],
        )
        self.assertEqual(
            "  Remove-Item -LiteralPath $statsPath -Force",
            lines[3],
        )
        self.assertEqual("}", lines[4])
        self.assertEqual(
            r".\eng\buildxl.ps1 -Project TestFx.slnx -Configuration '$(BuildXLConfiguration)'"
            " -MSBuildRuntime FullFramework -Pack -FastAcceptanceTest -CI",
            lines[5],
        )
        self.assertEqual("exit $LASTEXITCODE", lines[6])

    def test_windows_side_by_side_leg_prepares_like_the_pilot_and_retains_packages(self) -> None:
        prepare = self.step("Prepare BuildXL SDK, runtimes and workloads")
        self.assertEqual(
            [
                r"& .\eng\common\build.ps1 -ci -restore -configuration '$(BuildXLConfiguration)'"
                + " -disablePipelineSetResult /t:InstallDotNetCore",
                "exit $LASTEXITCODE",
            ],
            prepare["pwsh"].strip().splitlines(),
        )
        self.assertNotIn("condition", prepare)
        # Desktop MSBuild builds the UAP projects, which need the Windows SDK the Arcade Windows job installs.
        validate_sdk = self.step("Validate Windows SDK installer")
        install_sdk = self.step("Install Windows SDK")
        self.assertEqual("./eng/validate-install-windows-sdk.ps1", validate_sdk["inputs"]["filePath"])
        self.assertEqual("./eng/install-windows-sdk.ps1", install_sdk["inputs"]["filePath"])
        for step in (validate_sdk, install_sdk):
            self.assertEqual("PowerShell@2", step["task"])
            self.assertTrue(step["inputs"]["failOnStderr"])
            self.assertNotIn("condition", step)
        self.assertLess(self.steps.index(validate_sdk), self.steps.index(install_sdk))
        self.assertLess(self.steps.index(install_sdk), self.steps.index(self.step(BUILD_STEP)))
        self.assertLess(self.steps.index(self.step(CACHE_STEP)), self.steps.index(prepare))
        self.assertLess(self.steps.index(prepare), self.steps.index(self.step(BUILD_STEP)))
        self.assertIn(
            "@('toolchain.json', 'config.dsc', 'logs', 'Out\\Logs\\MSBuild', 'packages')",
            self.step(COLLECT_STEP)["pwsh"],
        )

    def test_native_build_retry_does_not_publish_statistics_from_previous_attempt(self) -> None:
        with tempfile.TemporaryDirectory(prefix="buildxl-pipeline-tests-") as directory:
            sources = Path(directory) / "source checkout"
            logs = sources / "artifacts" / "buildxl" / "logs"
            logs.mkdir(parents=True)
            driver = sources / "eng" / "buildxl.ps1"
            driver.parent.mkdir(parents=True)
            driver.write_text(
                """
$logs = Join-Path $PSScriptRoot '..\\artifacts\\buildxl\\logs'
if ($env:BUILDXL_ATTEMPT -eq 'engine-failure') {
    @(
        'TotalProcessPips=226'
        'ProcessPipCacheHits=36'
        'ProcessPipCacheMisses=190'
    ) | Set-Content -LiteralPath (Join-Path $logs 'BuildXL.stats')
    Write-Host 'BuildXL engine failed after writing statistics.'
    exit 1
}
Write-Host 'NuGet restore failed before BuildXL.'
exit 1
""".lstrip(),
                encoding="utf-8",
            )
            stats = logs / "BuildXL.stats"

            first_attempt = self.run_step(
                BUILD_STEP,
                sources,
                {"BUILDXL_ATTEMPT": "engine-failure"},
                working_directory=sources,
            )
            self.assertNotEqual(0, first_attempt.returncode)
            self.assertTrue(stats.is_file())

            retry = self.run_step(
                BUILD_STEP,
                sources,
                {"BUILDXL_ATTEMPT": "restore-failure"},
                working_directory=sources,
            )
            self.assertNotEqual(0, retry.returncode)
            self.assertIn("NuGet restore failed before BuildXL.", retry.stdout + retry.stderr)

            summary = self.run_step(
                SUMMARY_STEP,
                sources,
                {
                    "BUILDXLCONFIGURATION": "Debug",
                    "BUILD_REASON": "PullRequest",
                    "BUILDXLCACHERESTORED": "inexact",
                    "SYSTEM_JOBATTEMPT": "2",
                },
            )
            self.assertEqual(0, summary.returncode, summary.stdout + summary.stderr)
            self.assertFalse(
                (logs / "cache-summary.json").exists(),
                "A pre-engine retry failure must not publish previous-attempt statistics.",
            )
            self.assertFalse((logs / "cache-summary.md").exists())
            self.assertIn("BuildXL.stats is absent", summary.stdout)
            self.assertNotIn("##vso[task.uploadsummary]", summary.stdout)
            self.assertFalse(stats.exists())

    def test_buildxl_failures_are_blocking_without_benchmark_or_msbuild_fallback(self) -> None:
        for node in mappings(self.job):
            self.assertNotIn("continueOnError", node)
            for key in ("pwsh", "powershell", "script", "bash"):
                if key in node:
                    self.assertNotRegex(
                        node[key],
                        r"(?i)benchmark\.ps1|\s-(?:Samples|TargetFramework|PrepareOnly)\b"
                        r"|(?:^|[\s;&|])(?:dotnet\s+)?msbuild(?:\.exe)?\b",
                    )

    def test_native_build_retry_is_bounded_and_preserves_failure(self) -> None:
        build = self.step(BUILD_STEP)
        self.assertEqual(1, build.get("retryCountOnTaskFailure", 0))
        self.assertNotIn("continueOnError", build)
        self.assertEqual("exit $LASTEXITCODE", build["pwsh"].strip().splitlines()[-1])
        self.assertEqual(
            [build],
            [step for step in self.steps if step.get("retryCountOnTaskFailure", 0)],
        )

    def test_buildxl_does_not_publish_synthetic_test_results(self) -> None:
        for node in mappings(self.job):
            self.assertNotRegex(node.get("task", ""), r"(?i)^PublishTestResults(?:@|$)")

    def test_unit_tests_run_only_after_a_successful_native_build_and_block_the_job(self) -> None:
        tests = self.step(TEST_STEP)
        # Pin the complete command: the build step's retry must not rerun tests and a failure must fail the job.
        self.assertEqual(
            [
                r".\eng\buildxl\run-unit-tests.ps1 -Configuration '$(BuildXLConfiguration)'",
                "exit $LASTEXITCODE",
            ],
            tests["pwsh"].strip().splitlines(),
        )
        self.assertIs(True, tests.get("enabled", True))
        # The default condition is succeeded(): never test outputs from a failed or partial build.
        self.assertNotIn("condition", tests)
        self.assertNotIn("continueOnError", tests)
        self.assertNotIn("retryCountOnTaskFailure", tests)
        # The step timeout leaves the job budget for evidence collection and publication.
        self.assertLess(tests["timeoutInMinutes"], self.job["timeoutInMinutes"])
        build_index = self.steps.index(self.step(BUILD_STEP))
        tests_index = self.steps.index(tests)
        self.assertLess(build_index, tests_index)
        self.assertLess(tests_index, self.steps.index(self.step(COLLECT_STEP)))

    def test_unit_test_runner_uses_the_bazel_dogfood_workload_and_matches_its_assemblies(self) -> None:
        workload = json.loads(
            (ROOT / "eng" / "bazel" / "dogfood-workload.json").read_text(encoding="utf-8")
        )
        runner = (ROOT / "eng" / "buildxl" / "run-unit-tests.ps1").read_text(encoding="utf-8")
        self.assertIn("eng\\bazel\\dogfood-workload.json", runner)
        self.assertIn("eng\\bazel\\dogfood-results.psm1", runner)
        self.assertEqual("net10.0", workload["targetFramework"])
        self.assertEqual(13, len(workload["tests"]))
        for test in workload["tests"]:
            project = ROOT / "test" / "UnitTests" / test["project"] / f"{test['project']}.csproj"
            self.assertTrue(project.is_file(), project)
        solution = (ROOT / "TestFx.slnx").read_text(encoding="utf-8")
        for test in workload["tests"]:
            self.assertIn(f"{test['project']}.csproj", solution, test["label"])

    def run_unit_test_runner(self, *arguments: str, env: dict[str, str] | None = None) -> subprocess.CompletedProcess:
        if sys.platform != "win32":
            self.skipTest("The BuildXL unit-test runner is Windows-only.")

        return subprocess.run(
            [
                "pwsh", "-NoLogo", "-NoProfile", "-NonInteractive", "-OutputFormat", "Text",
                "-File", str(ROOT / "eng" / "buildxl" / "run-unit-tests.ps1"), *arguments,
            ],
            cwd=ROOT,
            env=env,
            capture_output=True,
            text=True,
            timeout=120,
            check=False,
        )

    def test_unit_test_runner_fails_closed_without_build_output(self) -> None:
        output_id = "runner-missing-" + uuid.uuid4().hex[:12]
        output = ROOT / "artifacts" / "buildxl-runs" / output_id
        self.assertFalse(output.exists())
        process = self.run_unit_test_runner("-Configuration", "Debug", "-OutputId", output_id)
        self.assertEqual(1, process.returncode, process.stdout + process.stderr)
        self.assertIn("toolchain.json", process.stdout + process.stderr)
        self.assertFalse(output.exists(), "A failed precondition must not create evidence.")

    def test_unit_test_runner_auto_concurrency_can_exceed_explicit_limit(self) -> None:
        output_id = "runner-auto-limit-" + uuid.uuid4().hex[:12]
        output = ROOT / "artifacts" / "buildxl-runs" / output_id
        revision = subprocess.run(
            ["git", "-C", str(ROOT), "rev-parse", "HEAD"],
            capture_output=True, text=True, check=True,
        ).stdout.strip()
        try:
            evidence = output / "logs" / "unit-tests"
            evidence.mkdir(parents=True)
            (output / "toolchain.json").write_text(
                json.dumps(
                    {
                        "SourceRevision": revision,
                        "Sdk": "10.0.100",
                        "Engine": "BuildXL",
                        "Configuration": "Debug",
                        "DotNetRoot": str(ROOT / ".dotnet"),
                        "Project": "TestFx.slnx",
                        "TargetFramework": "Project defaults",
                    }
                ),
                encoding="utf-8",
            )
            (output / "logs" / "phase-timings.json").write_text(
                json.dumps(
                    {"RestoreExitCode": 0, "BuildExitCode": 0, "RestoreSeconds": 0, "BuildSeconds": 0}
                ),
                encoding="utf-8",
            )
            workload = output / "workload.json"
            workload.write_text(
                json.dumps(
                    {
                        "schemaVersion": 1,
                        "name": "auto-limit",
                        "identityPolicy": "trx",
                        "targetFramework": "net10.0",
                        "tests": [
                            {
                                "label": f"//:suite_{index}",
                                "project": f"Suite{index}",
                                "assembly": f"Suite{index}",
                                "runtime": "sdk",
                            }
                            for index in range(65)
                        ],
                    }
                ),
                encoding="utf-8",
            )
            process = self.run_unit_test_runner(
                "-OutputId", output_id, "-Workload", str(workload),
                env={**os.environ, "DOTNET_PROCESSOR_COUNT": "65"},
            )
            self.assertEqual(1, process.returncode, process.stdout + process.stderr)
            self.assertIn("Missing selected test assemblies", process.stdout + process.stderr)
            report = json.loads((evidence / "unit-test-timings.json").read_text(encoding="utf-8-sig"))
            self.assertEqual(65, report["TestJobs"])
            self.assertEqual([], report["Suites"])
        finally:
            shutil.rmtree(output, ignore_errors=True)

    def test_unit_test_runner_rejects_explicit_concurrency_above_limit(self) -> None:
        process = self.run_unit_test_runner("-TestJobs", "65")
        self.assertNotEqual(0, process.returncode, process.stdout + process.stderr)
        self.assertIn("TestJobs", process.stdout + process.stderr)

    def test_unit_test_runner_rejects_build_output_without_a_successful_build(self) -> None:
        output_id = "runner-partial-" + uuid.uuid4().hex[:12]
        output = ROOT / "artifacts" / "buildxl-runs" / output_id
        revision = subprocess.run(
            ["git", "-C", str(ROOT), "rev-parse", "HEAD"],
            capture_output=True, text=True, check=True,
        ).stdout.strip()
        try:
            (output / "logs").mkdir(parents=True)
            (output / "toolchain.json").write_text(
                json.dumps(
                    {
                        "SourceRevision": revision,
                        "Sdk": "0.0.0",
                        "Engine": "BuildXL",
                        "Configuration": "Debug",
                        "DotNetRoot": str(ROOT / ".dotnet"),
                        "Project": "TestFx.slnx",
                        "TargetFramework": "Project defaults",
                    }
                ),
                encoding="utf-8",
            )
            (output / "logs" / "phase-timings.json").write_text(
                json.dumps({"RestoreExitCode": 0, "BuildExitCode": 1}),
                encoding="utf-8",
            )
            process = self.run_unit_test_runner("-Configuration", "Debug", "-OutputId", output_id)
            self.assertEqual(1, process.returncode, process.stdout + process.stderr)
            self.assertIn("The build did not succeed", process.stdout + process.stderr)
            self.assertFalse(
                (output / "logs" / "unit-tests").exists(),
                "No suite may run against a failed build.",
            )
        finally:
            shutil.rmtree(output, ignore_errors=True)

    def test_unit_test_runner_rejects_build_output_narrower_than_the_workload(self) -> None:
        revision = subprocess.run(
            ["git", "-C", str(ROOT), "rev-parse", "HEAD"],
            capture_output=True, text=True, check=True,
        ).stdout.strip()
        cases = {
            "project": ("src\\MSTest\\TestFramework\\TestFramework.csproj", "Project defaults"),
            "framework": ("TestFx.slnx", "netstandard2.0"),
        }
        for case, (project, framework) in cases.items():
            with self.subTest(case=case):
                output_id = "runner-scope-" + uuid.uuid4().hex[:12]
                output = ROOT / "artifacts" / "buildxl-runs" / output_id
                try:
                    (output / "logs").mkdir(parents=True)
                    (output / "toolchain.json").write_text(
                        json.dumps(
                            {
                                "SourceRevision": revision,
                                "Sdk": "0.0.0",
                                "Engine": "MSBuild",
                                "Configuration": "Debug",
                                "DotNetRoot": str(ROOT / ".dotnet"),
                                "Project": project,
                                "TargetFramework": framework,
                            }
                        ),
                        encoding="utf-8",
                    )
                    (output / "logs" / "phase-timings.json").write_text(
                        json.dumps({"RestoreExitCode": 0, "BuildExitCode": 0}),
                        encoding="utf-8",
                    )
                    process = self.run_unit_test_runner("-Configuration", "Debug", "-OutputId", output_id)
                    self.assertEqual(1, process.returncode, process.stdout + process.stderr)
                    self.assertIn(
                        f"The build output covers {project} ({framework}), not the workload.",
                        process.stdout + process.stderr,
                    )
                    self.assertFalse(
                        (output / "logs" / "unit-tests").exists(),
                        "No suite may run against assemblies outside the recorded build scope.",
                    )
                finally:
                    shutil.rmtree(output, ignore_errors=True)

    def test_unit_test_summary_reports_pack_from_the_recorded_build_targets(self) -> None:
        if sys.platform != "win32":
            self.skipTest("The BuildXL unit-test runner is Windows-only.")
        dotnet_root = ROOT / ".dotnet"
        if not (dotnet_root / "dotnet.exe").is_file():
            self.skipTest("The repository-local .NET SDK is not restored.")
        runtimes = subprocess.run(
            [str(dotnet_root / "dotnet.exe"), "--list-runtimes"],
            capture_output=True, text=True, check=True,
        ).stdout
        major = re.search(r"^Microsoft\.NETCore\.App (\d+)\.", runtimes, re.MULTILINE).group(1)
        revision = subprocess.run(
            ["git", "-C", str(ROOT), "rev-parse", "HEAD"],
            capture_output=True, text=True, check=True,
        ).stdout.strip()
        cases = {
            "Build;Pack": ("| Build (includes Pack) | 34.5 |", "| Pack | included in Build |"),
            "Build": ("| Build | 34.5 |", "| Pack | not run |"),
            None: ("| Build | 34.5 |", "| Pack | not run |"),
        }
        for targets, (build_row, pack_row) in cases.items():
            with self.subTest(targets=targets):
                output_id = "runner-summary-" + uuid.uuid4().hex[:12]
                output = ROOT / "artifacts" / "buildxl-runs" / output_id
                try:
                    # A one-suite workload over a placeholder assembly reaches the summary without real build outputs;
                    # the suite itself fails because the placeholder is not a test host.
                    assembly = output / "bin" / "Placeholder.UnitTests" / "Debug" / "net10.0"
                    assembly.mkdir(parents=True)
                    (assembly / "Placeholder.UnitTests.dll").write_bytes(b"")
                    workload = output / "workload.json"
                    workload.write_text(
                        json.dumps(
                            {
                                "schemaVersion": 1,
                                "name": "summary",
                                "identityPolicy": "trx",
                                "targetFramework": "net10.0",
                                "tests": [
                                    {
                                        "label": "//:placeholder_tests",
                                        "project": "Placeholder.UnitTests",
                                        "assembly": "Placeholder.UnitTests",
                                        "runtime": "sdk",
                                    }
                                ],
                            }
                        ),
                        encoding="utf-8",
                    )
                    (output / "toolchain.json").write_text(
                        json.dumps(
                            {
                                "SourceRevision": revision,
                                "Sdk": f"{major}.0.100",
                                "Engine": "BuildXL",
                                "Configuration": "Debug",
                                "DotNetRoot": str(dotnet_root),
                                "Project": "TestFx.slnx",
                                "TargetFramework": "Project defaults",
                            }
                        ),
                        encoding="utf-8",
                    )
                    phases = {"RestoreExitCode": 0, "BuildExitCode": 0, "RestoreSeconds": 12.5, "BuildSeconds": 34.5}
                    if targets is not None:
                        phases["Targets"] = targets
                    (output / "logs").mkdir()
                    (output / "logs" / "phase-timings.json").write_text(json.dumps(phases), encoding="utf-8")
                    process = self.run_unit_test_runner(
                        "-Configuration", "Debug", "-OutputId", output_id, "-Workload", str(workload)
                    )
                    self.assertEqual(1, process.returncode, process.stdout + process.stderr)
                    summary = (output / "logs" / "unit-tests" / "unit-test-summary.md").read_text(
                        encoding="utf-8-sig"
                    ).replace("\r\n", "\n")
                    phase_table = re.sub(
                        r"(?m)^(\| Unit tests \(1 suites, 1 at a time\) \| )[\d.]+ \|$",
                        r"\1<seconds> |",
                        summary.split("\n\n")[1],
                    )
                    self.assertEqual(
                        "\n".join(
                            [
                                "| Phase | Seconds |",
                                "| --- | ---: |",
                                "| Restore | 12.5 |",
                                build_row,
                                "| Runtime bootstrap (outside the test phase) | 0 |",
                                "| Unit tests (1 suites, 1 at a time) | <seconds> |",
                                pack_row,
                            ]
                        ),
                        phase_table.strip(),
                    )
                finally:
                    shutil.rmtree(output, ignore_errors=True)

    def test_collector_runs_always_after_native_build(self) -> None:
        collector = self.step(COLLECT_STEP)
        self.assertEqual("always()", collector["condition"])
        self.assertLess(self.steps.index(self.step(BUILD_STEP)), self.steps.index(collector))
        self.assertLess(self.steps.index(collector), self.steps.index(self.step(PUBLISH_STEP)))

    def test_publication_requires_evidence_and_uses_configuration_attempt_identity(self) -> None:
        publisher = self.step(PUBLISH_STEP)
        self.assertEqual(
            [publisher],
            [step for step in self.steps if step.get("task") == "PublishPipelineArtifact@1"],
        )
        self.assertEqual(
            "and(always(), eq(variables.BuildXLHasEvidence, 'True'))",
            publisher["condition"],
        )
        self.assertEqual(
            r"$(Build.ArtifactStagingDirectory)\buildxl-"
            r"$(BuildXLConfiguration)-Attempt$(System.JobAttempt)",
            self.job["variables"]["BuildXLArtifacts"],
        )
        self.assertEqual("$(BuildXLArtifacts)", publisher["inputs"]["targetPath"])
        self.assertEqual(
            "buildxl-$(BuildXLConfiguration)-Attempt$(System.JobAttempt)",
            publisher["inputs"]["artifact"],
        )

    def initialize_change_journal(
        self, checkout: str, replies: list[dict]
    ) -> tuple[subprocess.CompletedProcess, list[list[str]]]:
        # With the pre-fix YAML, no setup runs and the journal remains untouched.
        setup = "\n".join(
            step["pwsh"] for step in self.steps
            if step.get("displayName") == JOURNAL_STEP
        )
        fixture = base64.b64encode(
            json.dumps(
                {"Checkout": checkout, "Replies": replies, "Setup": setup}
            ).encode("utf-8")
        ).decode("ascii")
        script = r"""
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$fixture = [Text.Encoding]::UTF8.GetString(
    [Convert]::FromBase64String('__FIXTURE__')) | ConvertFrom-Json -AsHashtable
$env:BUILD_SOURCESDIRECTORY = $fixture.Checkout
$calls = [Collections.Generic.List[object]]::new()
$global:LASTEXITCODE = 0
function fsutil.exe {
    $script:calls.Add([string[]] $args)
    if ($script:calls.Count -gt $script:fixture.Replies.Count) {
        throw 'Unexpected journal command.'
    }

    $reply = $script:fixture.Replies[$script:calls.Count - 1]
    $global:LASTEXITCODE = $reply.ExitCode
    Write-Output $reply.Output
}
try {
    & ([scriptblock]::Create($fixture.Setup))
}
finally {
    $result = @{ Calls = @($calls.ToArray()) }
    Write-Output ('BUILDXL_JOURNAL_RESULT=' + ($result | ConvertTo-Json -Depth 4 -Compress))
}
"""
        command = base64.b64encode(
            script.replace("__FIXTURE__", fixture).encode("utf-16-le")
        ).decode("ascii")
        process = subprocess.run(
            [
                "pwsh", "-NoLogo", "-NoProfile", "-NonInteractive",
                "-OutputFormat", "Text", "-EncodedCommand", command,
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
            timeout=30,
            check=False,
        )
        marker = "BUILDXL_JOURNAL_RESULT="
        results = [
            line.removeprefix(marker)
            for line in process.stdout.splitlines() if line.startswith(marker)
        ]
        self.assertEqual(1, len(results), process.stdout + process.stderr)
        return process, json.loads(results[0])["Calls"]

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_existing_change_journal_is_preserved(self) -> None:
        process, calls = self.initialize_change_journal(
            r"D:\checkout with spaces",
            [{"ExitCode": 0, "Output": "USN-Journal-ID : 0x56789"}],
        )
        self.assertEqual(0, process.returncode, process.stdout + process.stderr)
        self.assertEqual("", process.stderr.strip())
        self.assertEqual([["usn", "queryjournal", "D:"]], calls)

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_missing_change_journal_is_created_and_verified(self) -> None:
        for case, checkout, volume, diagnostic in (
            (
                "hosted-workspace", r"D:\a\_work\1\s", "D:",
                "Error 1179: The volume change journal is not active.",
            ),
            (
                "different-drive", r"T:\CI checkout's workspace\src", "T:",
                "Fehler 1179: Das Journal ist nicht aktiv.",
            ),
        ):
            with self.subTest(case=case):
                process, calls = self.initialize_change_journal(
                    checkout,
                    [
                        {"ExitCode": 1, "Output": diagnostic},
                        {"ExitCode": 0, "Output": "Journal created."},
                        {"ExitCode": 0, "Output": "USN-Journal-ID : 0x56789"},
                    ],
                )
                self.assertEqual(0, process.returncode, process.stdout + process.stderr)
                self.assertEqual("", process.stderr.strip())
                self.assertEqual(
                    [
                        ["usn", "queryjournal", volume],
                        ["usn", "createjournal", "m=0x20000000", "a=0x8000000", volume],
                        ["usn", "queryjournal", volume],
                    ],
                    calls,
                )

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_change_journal_query_failure_preserves_existing_journal(self) -> None:
        for case, diagnostic in (
            ("access-denied", "Error 5: Access is denied."),
            ("deletion-in-progress", "Error 1178: The volume change journal is being deleted."),
            ("unrecognized-output", "The volume change journal is not active."),
            ("journal-id-collision", "Usn Journal ID : 1179"),
        ):
            with self.subTest(case=case):
                process, calls = self.initialize_change_journal(
                    r"D:\a\_work\1\s",
                    [
                        {"ExitCode": 1, "Output": diagnostic},
                        {"ExitCode": 0, "Output": "An existing journal was resized."},
                        {"ExitCode": 0, "Output": "USN-Journal-ID : 0x56789"},
                    ],
                )
                self.assertNotEqual(0, process.returncode)
                self.assertEqual([["usn", "queryjournal", "D:"]], calls)
                self.assertIn(diagnostic, process.stdout)
                self.assertIn("exit 1", process.stderr)

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_change_journal_creation_failure_blocks_build(self) -> None:
        process, calls = self.initialize_change_journal(
            r"D:\a\_work\1\s",
            [
                {"ExitCode": 1, "Output": "Error 1179: The volume change journal is not active."},
                {"ExitCode": 5, "Output": "Access is denied."},
            ],
        )
        self.assertNotEqual(0, process.returncode)
        self.assertIn("Access is denied.", process.stdout)
        self.assertIn("exit 5", process.stderr)
        self.assertEqual(
            [
                ["usn", "queryjournal", "D:"],
                ["usn", "createjournal", "m=0x20000000", "a=0x8000000", "D:"],
            ],
            calls,
        )

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_change_journal_verification_failure_blocks_build(self) -> None:
        process, calls = self.initialize_change_journal(
            r"D:\a\_work\1\s",
            [
                {"ExitCode": 1, "Output": "Error 1179: The volume change journal is not active."},
                {"ExitCode": 0, "Output": "Journal created."},
                {"ExitCode": 1, "Output": "Journal is still unavailable."},
            ],
        )
        self.assertNotEqual(0, process.returncode)
        self.assertIn("Journal is still unavailable.", process.stdout)
        self.assertIn("exit 1", process.stderr)
        self.assertEqual(
            [
                ["usn", "queryjournal", "D:"],
                ["usn", "createjournal", "m=0x20000000", "a=0x8000000", "D:"],
                ["usn", "queryjournal", "D:"],
            ],
            calls,
        )

    def file_system_mode(
        self, paths: list[str], journals: dict[str, dict], no_journal: bool = False
    ) -> tuple[dict, str]:
        fixture = base64.b64encode(
            json.dumps(
                {"Paths": paths, "Journals": journals, "NoJournal": no_journal}
            ).encode("utf-8")
        ).decode("ascii")
        script = r"""
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    '__DRIVER__', [ref] $tokens, [ref] $parseErrors)
if ($parseErrors.Count -ne 0) { throw 'The driver must parse before extracting its helper.' }
$helpers = @($ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq 'Get-BuildXLFileSystemMode'
}, $true))
if ($helpers.Count -ne 1) { throw 'Expected exactly one Get-BuildXLFileSystemMode helper.' }
# Load only the actual helper; never execute driver setup, restore or build code.
. ([scriptblock]::Create($helpers[0].Extent.Text))
$fixture = [Text.Encoding]::UTF8.GetString(
    [Convert]::FromBase64String('__FIXTURE__')) | ConvertFrom-Json -AsHashtable
$queries = [Collections.Generic.List[string]]::new()
$global:LASTEXITCODE = 0
function fsutil.exe {
    if ($args.Count -ne 3 -or $args[0] -cne 'usn' -or $args[1] -cne 'queryjournal') {
        throw 'Only read-only fsutil usn queryjournal calls are permitted.'
    }

    $volume = [string] $args[2]
    $script:queries.Add($volume)
    if (-not $script:fixture.Journals.Contains($volume)) {
        throw "Unexpected journal volume: $volume"
    }

    $reply = $script:fixture.Journals[$volume]
    $global:LASTEXITCODE = $reply.ExitCode
    Write-Output $reply.Output
}
$mode = Get-BuildXLFileSystemMode -Paths $fixture.Paths -NoJournal:$fixture.NoJournal
$result = [ordered]@{ Mode = $mode; Queries = @($queries.ToArray()) }
Write-Output ('BUILDXL_FILE_SYSTEM_RESULT=' + ($result | ConvertTo-Json -Compress))
"""
        script = script.replace(
            "__DRIVER__", str(ROOT / "eng" / "buildxl.ps1").replace("'", "''")
        ).replace("__FIXTURE__", fixture)
        command = base64.b64encode(script.encode("utf-16-le")).decode("ascii")
        process = subprocess.run(
            [
                "pwsh", "-NoLogo", "-NoProfile", "-NonInteractive",
                "-OutputFormat", "Text", "-EncodedCommand", command,
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
            timeout=30,
            check=False,
        )
        self.assertEqual(0, process.returncode, process.stdout + process.stderr)
        self.assertEqual("", process.stderr.strip())
        marker = "BUILDXL_FILE_SYSTEM_RESULT="
        results = [
            line.removeprefix(marker)
            for line in process.stdout.splitlines() if line.startswith(marker)
        ]
        self.assertEqual(1, len(results), process.stdout)
        diagnostics = "\n".join(
            line for line in process.stdout.splitlines() if not line.startswith(marker)
        )
        return json.loads(results[0]), diagnostics

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_journal_mode_checks_every_relevant_volume_read_only(self) -> None:
        result, _ = self.file_system_mode(
            [
                r"C:\checkout with spaces", r"D:\pinned sdk", r"E:\packages",
                r"C:\checkout with spaces\artifacts\buildxl",
            ],
            {
                "C:\\": {"ExitCode": 0, "Output": "Usn Journal ID : 0x01234"},
                "D:\\": {"ExitCode": 0, "Output": "USN-Journal-ID : 0x56789"},
                "E:\\": {"ExitCode": 0, "Output": ""},
            },
        )
        self.assertEqual("Journal", result["Mode"])
        self.assertCountEqual(["C:\\", "D:\\", "E:\\"], result["Queries"])

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_missing_journal_falls_back_with_diagnostics(self) -> None:
        cases = (
            ("inactive-journal", 1, "The volume change journal is not active."),
            ("access-denied", 5, "Access is denied."),
            ("nonzero-with-journal-output", 1, "Usn Journal ID : 0x01234"),
        )
        for name, exit_code, output in cases:
            with self.subTest(case=name):
                result, diagnostics = self.file_system_mode(
                    [r"C:\checkout", r"D:\pinned sdk"],
                    {
                        "C:\\": {"ExitCode": 0, "Output": "Usn Journal ID : 0x56789"},
                        "D:\\": {"ExitCode": exit_code, "Output": output},
                    },
                )
                self.assertEqual("FullHashing", result["Mode"])
                self.assertIn("D:\\", result["Queries"])
                self.assertIn("D:\\", diagnostics)
                self.assertIn(f"exit {exit_code}", diagnostics)
                self.assertIn(output, diagnostics)

    @unittest.skipUnless(sys.platform == "win32", "Windows change journal required.")
    def test_no_journal_explicitly_forces_full_hashing(self) -> None:
        result, diagnostics = self.file_system_mode(
            [r"C:\checkout", r"D:\pinned sdk"],
            {
                "C:\\": {"ExitCode": 0, "Output": "Usn Journal ID : 0x01234"},
                "D:\\": {"ExitCode": 0, "Output": "Usn Journal ID : 0x56789"},
            },
            no_journal=True,
        )
        self.assertEqual("FullHashing", result["Mode"])
        self.assertEqual([], result["Queries"])
        self.assertIn("-NoJournal", diagnostics)

    def test_pack_disables_hardlinks_but_keeps_the_journal(self) -> None:
        lines = [
            line.strip()
            for line in (ROOT / "eng" / "buildxl.ps1").read_text(encoding="utf-8").splitlines()
        ]
        full_hashing = lines.index("if ($fileSystemMode -eq 'FullHashing') {")
        self.assertEqual("$journalArguments = @()", lines[full_hashing - 1])
        pack_blocks = [
            index for index, line in enumerate(lines)
            if index > full_hashing and line == "elseif ($Pack -and $fileSystemMode -eq 'Journal') {"
        ]
        self.assertEqual(1, len(pack_blocks), "Pack mode must select its own BuildXL file-system arguments.")
        pack = pack_blocks[0]
        block = lines[pack + 1:lines.index("}", pack)]
        # Hardlinked outputs make the NoBuild Pack rerun build targets whose rewrites BuildXL blocks.
        self.assertIn("$journalArguments = @('/useHardlinks-')", block)
        native_build = next(index for index, line in enumerate(lines) if line.startswith("& $bxl "))
        self.assertLess(pack, native_build)
        self.assertTrue(lines[native_build + 2].endswith("@journalArguments"))

    def test_wrapper_seeds_telemetry_mac_cache_only_before_native_buildxl(self) -> None:
        lines = [
            line.strip()
            for line in (ROOT / "eng" / "buildxl.ps1").read_text(encoding="utf-8").splitlines()
        ]
        calls = [index for index, line in enumerate(lines) if line == MAC_CACHE_HELPER]
        self.assertEqual(1, len(calls))
        prepare_only = lines.index("if ($PrepareOnly) {")
        msbuild_engine = lines.index("if ($Engine -eq 'MSBuild') {")
        native_build = [
            index for index, line in enumerate(lines) if line.startswith("& $bxl ")
        ]
        self.assertEqual(1, len(native_build))
        self.assertLess(prepare_only, msbuild_engine)
        self.assertLess(msbuild_engine, calls[0])
        self.assertLess(calls[0], native_build[0])

    def driver_settings(
        self, pack: bool, runtime: str = "DotNetCore", engine: str = "BuildXL", windows: bool = True
    ) -> dict:
        script = r"""
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    '__DRIVER__', [ref] $tokens, [ref] $parseErrors)
if ($parseErrors.Count -ne 0) { throw 'The driver must parse before extracting its settings.' }
$assignments = @($ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.AssignmentStatementAst]
}, $true))
$initial = @($assignments | Where-Object { $_.Left.Extent.Text -eq '$properties' -and $_.Operator -eq 'Equals' })
if ($initial.Count -ne 1) { throw 'Expected exactly one $properties initialization.' }
# Only the if statements that directly append to $properties; never execute restore or build code.
$updates = @($ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.IfStatementAst] -and $null -eq $node.ElseClause -and
        @($node.Clauses | ForEach-Object { $_.Item2.Statements } | Where-Object {
            $_ -is [System.Management.Automation.Language.AssignmentStatementAst] -and
                $_.Left.Extent.Text -eq '$properties' -and $_.Operator -eq 'PlusEquals'
        }).Count -gt 0
}, $true) | Sort-Object { $_.Extent.StartOffset })
function Get-AssignedValue([string] $Target) {
    $found = @($assignments | Where-Object { $_.Left.Extent.Text -eq $Target })
    if ($found.Count -ne 1) { throw "Expected exactly one assignment to $Target." }
    return & ([scriptblock]::Create($found[0].Right.Extent.Text.Replace('$IsWindows', '$fixtureIsWindows')))
}
$Configuration = 'Release'
$bin = 'BIN\'
$obj = 'OBJ\'
$msbuildTargets = 'MSBUILD.targets'
$packages = 'PACKAGES\'
$TargetFramework = ''
$AdditionalTargets = ''
$Pack = [switch]::new('__PACK__' -eq 'true')
$FastAcceptanceTest = [switch]::new($false)
$ConventionalLayout = [switch]::new($false)
$CI = [switch]::new($false)
$MSBuildRuntime = '__RUNTIME__'
$Engine = '__ENGINE__'
$fixtureIsWindows = '__WINDOWS__' -eq 'true'
$skipUap = Get-AssignedValue '$skipUap'
. ([scriptblock]::Create($initial[0].Extent.Text))
foreach ($update in $updates) {
    . ([scriptblock]::Create($update.Extent.Text))
}
$targets = @($ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.HashtableAst]
}, $true) | ForEach-Object { $_.KeyValuePairs } | Where-Object { $_.Item1.Extent.Text -eq 'Targets' } |
    ForEach-Object { & ([scriptblock]::Create($_.Item2.Extent.Text)) })
$msbuildTargetArguments = @($ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.ExpandableStringExpressionAst] -and $node.Value.StartsWith('/t:')
}, $true) | ForEach-Object { & ([scriptblock]::Create($_.Extent.Text)) })
$useSharedCompilation = Get-AssignedValue '$useSharedCompilation'
$recordedSharedCompilation = $ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.HashtableAst]
}, $true) | ForEach-Object { $_.KeyValuePairs } | Where-Object { $_.Item1.Extent.Text -eq 'UseSharedCompilation' } |
    ForEach-Object { & ([scriptblock]::Create($_.Item2.Extent.Text)) }
$result = [ordered]@{
    Properties = @($properties)
    PackEnvironment = Get-AssignedValue '$env:TESTFX_BUILDXL_PACK'
    PackagesEnvironment = Get-AssignedValue '$env:TESTFX_BUILDXL_PACKAGES'
    RuntimeEnvironment = Get-AssignedValue '$env:TESTFX_BUILDXL_RUNTIME'
    SkipUapEnvironment = Get-AssignedValue '$env:TESTFX_BUILDXL_SKIP_UAP'
    SharedCompilationEnvironment = Get-AssignedValue '$env:TESTFX_BUILDXL_SHARED_COMPILATION'
    RecordedSharedCompilation = $recordedSharedCompilation
    Targets = $targets
    MSBuildTargets = $msbuildTargetArguments
}
Write-Output ('BUILDXL_DRIVER_SETTINGS=' + ($result | ConvertTo-Json -Compress))
"""
        script = script.replace(
            "__DRIVER__", str(ROOT / "eng" / "buildxl.ps1").replace("'", "''")
        ).replace("__PACK__", "true" if pack else "false").replace("__RUNTIME__", runtime)
        script = script.replace("__ENGINE__", engine).replace("__WINDOWS__", str(windows).lower())
        command = base64.b64encode(script.encode("utf-16-le")).decode("ascii")
        process = subprocess.run(
            [
                "pwsh", "-NoLogo", "-NoProfile", "-NonInteractive",
                "-OutputFormat", "Text", "-EncodedCommand", command,
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
            timeout=30,
            check=False,
        )
        self.assertEqual(0, process.returncode, process.stdout + process.stderr)
        self.assertEqual("", process.stderr.strip())
        marker = "BUILDXL_DRIVER_SETTINGS="
        results = [
            line.removeprefix(marker)
            for line in process.stdout.splitlines() if line.startswith(marker)
        ]
        self.assertEqual(1, len(results), process.stdout)
        settings = json.loads(results[0])
        self.assertTrue(
            all(item.startswith("/p:") and "=" in item for item in settings["Properties"]),
            settings["Properties"],
        )
        settings["Properties"] = dict(
            item.removeprefix("/p:").split("=", 1) for item in settings["Properties"]
        )
        return settings

    def test_shared_compilation_provenance_matches_os_and_engine(self) -> None:
        config = (ROOT / "eng" / "buildxl" / "config.dsc").read_text(encoding="utf-8")
        self.assertIn(
            '["UseSharedCompilation", Environment.getStringValue("TESTFX_BUILDXL_SHARED_COMPILATION")]',
            config,
        )
        self.assertIn(
            'useManagedSharedCompilation: Environment.getStringValue("TESTFX_BUILDXL_SHARED_COMPILATION") === "true"',
            config,
        )
        for windows, engine, expected in (
            (False, "BuildXL", False),
            (True, "BuildXL", True),
            (False, "MSBuild", True),
            (True, "MSBuild", True),
        ):
            with self.subTest(windows=windows, engine=engine):
                settings = self.driver_settings(pack=False, engine=engine, windows=windows)
                self.assertIs(expected, settings["RecordedSharedCompilation"])
                self.assertEqual(str(expected).lower(), settings["SharedCompilationEnvironment"])
                self.assertEqual("true", settings["Properties"]["UseSharedCompilation"])

    def test_driver_preserves_path_after_sdk_bootstrap(self) -> None:
        driver = (ROOT / "eng" / "buildxl.ps1").read_text(encoding="utf-8-sig")
        start = driver.index("    $sdk = InitializeDotNetCli ")
        end = driver.index("    $dotnet = ", start)
        script = r"""
$ErrorActionPreference = 'Stop'
function InitializeDotNetCli([switch] $install, [switch] $createSdkLocationFile) {
    $env:PATH = "$env:FIXTURE_SDK;$env:PATH"
    return $env:FIXTURE_SDK
}
$originalEnvironment = @{ PATH = $env:FIXTURE_PATH }
$env:PATH = $originalEnvironment['PATH']
""" + driver[start:end] + """
ConvertTo-Json -Compress -InputObject $env:PATH
"""
        command = base64.b64encode(script.encode("utf-16-le")).decode("ascii")
        sdk = str(ROOT / ".dotnet")
        for entries in ([], [str(ROOT / "eng"), str(ROOT / "artifacts")]):
            with self.subTest(entries=entries):
                result = subprocess.run(
                    ["pwsh", "-NoProfile", "-NonInteractive", "-OutputFormat", "Text", "-EncodedCommand", command],
                    env={**os.environ, "FIXTURE_SDK": sdk, "FIXTURE_PATH": os.pathsep.join(entries)},
                    capture_output=True, text=True, timeout=30, check=False,
                )
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertEqual([sdk, *entries], json.loads(result.stdout).split(os.pathsep))

    def test_linux_buildxl_home_is_stable_and_isolated(self) -> None:
        script = r"""
$ErrorActionPreference = 'Stop'
$ast = [System.Management.Automation.Language.Parser]::ParseFile($env:FIXTURE_DRIVER, [ref] $null, [ref] $null)
$init = $ast.Find({
    param($node)
    $node -is [System.Management.Automation.Language.IfStatementAst] -and
        $node.Clauses[0].Item2.Extent.Text.Contains('$env:TESTFX_BUILDXL_HOME = $buildHome')
}, $true)
$homeSource = $init.Extent.Text.Replace('$IsWindows', '$fixtureIsWindows').Replace('$HOME', '$env:FIXTURE_PROFILE')
if ($IsWindows) {
    $homeSource = $homeSource.Replace('CreateDirectory($homeRoot, $privateMode)', 'CreateDirectory($homeRoot)')
    $homeSource = $homeSource.Replace('[IO.File]::GetUnixFileMode($homeRoot)', '$privateMode')
}
$initializeHome = [scriptblock]::Create($homeSource)
$fixtureIsWindows = $false
$Engine = 'BuildXL'
$output = Join-Path $env:FIXTURE_ROOT 'checkout-a' 'artifacts' 'buildxl'
. $initializeHome
$firstHome = $env:TESTFX_BUILDXL_HOME
$firstLock = $buildHomeLock
$marker = Join-Path $firstHome 'nuget.lock'
Set-Content -LiteralPath $marker 'active NuGet state'
try {
    $output = Join-Path $env:FIXTURE_ROOT 'checkout-b' 'artifacts' 'buildxl'
    . $initializeHome
    $secondHome = $env:TESTFX_BUILDXL_HOME
    if ($null -ne $buildHomeLock -and $buildHomeLock -ne $firstLock) {
        $buildHomeLock.Dispose()
    }

    $output = Join-Path $env:FIXTURE_ROOT 'checkout-a' 'artifacts' 'buildxl'
    $buildHomeLock = $null
    $diagnostic = $null
    try {
        . $initializeHome
    }
    catch [IO.IOException] {
        $diagnostic = $_.Exception.Message
    }
    finally {
        if ($null -ne $buildHomeLock) {
            $buildHomeLock.Dispose()
        }
    }
    $preserved = Test-Path -LiteralPath $marker
}
finally {
    if ($null -ne $firstLock) {
        $firstLock.Dispose()
    }
}
. $initializeHome
try {
    @{
        FirstHome = $firstHome
        SecondHome = $secondHome
        Preserved = $preserved
        Diagnostic = $diagnostic
        RetryHome = $env:TESTFX_BUILDXL_HOME
        RetryCleared = -not (Test-Path -LiteralPath $marker)
    } | ConvertTo-Json -Compress
}
finally {
    if ($null -ne $buildHomeLock) {
        $buildHomeLock.Dispose()
    }
}
"""
        command = base64.b64encode(script.encode("utf-16-le")).decode("ascii")
        with tempfile.TemporaryDirectory() as root:
            profile = Path(root).resolve() / "profile"
            result = subprocess.run(
                ["pwsh", "-NoProfile", "-NonInteractive", "-OutputFormat", "Text", "-EncodedCommand", command],
                env={
                    **os.environ, "TEMP": root, "TMP": root, "TMPDIR": root,
                    "FIXTURE_ROOT": root, "FIXTURE_PROFILE": str(profile),
                    "FIXTURE_DRIVER": str(ROOT / "eng" / "buildxl.ps1"),
                },
                capture_output=True, text=True, timeout=30, check=False,
            )
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        settings = json.loads(result.stdout)
        self.assertEqual(profile / ".testfx-buildxl-home", Path(settings["FirstHome"]).parent)
        self.assertNotEqual(settings["FirstHome"], settings["SecondHome"])
        self.assertTrue(settings["Preserved"])
        self.assertIn("Use a distinct -OutputId", settings["Diagnostic"] or "")
        self.assertEqual(settings["FirstHome"], settings["RetryHome"])
        self.assertTrue(settings["RetryCleared"])

    def test_pack_is_opt_in_and_every_driver_path_agrees_on_targets(self) -> None:
        build = self.driver_settings(pack=False)
        pack = self.driver_settings(pack=True)

        self.assertEqual("false", build["PackEnvironment"])
        self.assertEqual(["Build", "Build"], build["Targets"])
        self.assertEqual(["/t:Build"], build["MSBuildTargets"])
        self.assertEqual("false", build["Properties"]["UpdateXlfOnBuild"])
        self.assertFalse(set(PACK_ONLY_PROPERTIES) & set(build["Properties"]))

        self.assertEqual("true", pack["PackEnvironment"])
        self.assertEqual(["Build;Pack", "Build;Pack"], pack["Targets"])
        self.assertEqual(["/t:Build;Pack"], pack["MSBuildTargets"])
        self.assertEqual({**build["Properties"], **PACK_ONLY_PROPERTIES}, pack["Properties"])
        self.assertEqual(
            pack["Properties"]["ArtifactsPackagesDir"], pack["PackagesEnvironment"]
        )

    def test_native_config_mirrors_the_driver_build_and_pack_settings(self) -> None:
        config = (ROOT / "eng" / "buildxl" / "config.dsc").read_text(encoding="utf-8")
        # Pack mode changes the entry project, not the targets: the generated entry's Build target packs.
        self.assertIn('initialTargets: ["Build"],', config)
        self.assertIn('doubleWritePolicy: "allowSameContentDoubleWrites",', config)
        build = self.driver_settings(pack=False)
        pack = self.driver_settings(pack=True)

        block = config.split("globalProperties: Map.empty<string, string>().addRange(", 1)[1]
        block = block.split("logVerbosity:", 1)[0]
        unconditional, *conditional = block.split("...addIf<[string, string]>(")
        groups = {}
        for chunk in conditional:
            condition = re.match(
                r'Environment\.getStringValue\("(\w+)"\) (===|!==) "([^"]*)",', chunk
            )
            self.assertIsNotNone(condition, chunk)
            groups[condition.groups()] = chunk

        def names(text: str) -> set[str]:
            return set(re.findall(r'\[\s*"(\w+)",', text))

        def literals(text: str) -> dict[str, str]:
            return dict(re.findall(r'\[\s*"(\w+)",\s*"([^"]*)"\]', text))

        pack_group = groups[("TESTFX_BUILDXL_PACK", "===", "true")]
        self.assertEqual(set(build["Properties"]), names(unconditional))
        self.assertEqual(set(PACK_ONLY_PROPERTIES), names(pack_group))
        for name, value in {**literals(unconditional), **literals(pack_group)}.items():
            with self.subTest(property=name):
                self.assertEqual(pack["Properties"][name], value)
        self.assertIn(
            '["ArtifactsPackagesDir", Environment.getStringValue("TESTFX_BUILDXL_PACKAGES")]',
            pack_group,
        )
        # PR switches map to the same global properties as the Arcade command they replace.
        driver = (ROOT / "eng" / "buildxl.ps1").read_text(encoding="utf-8")
        for variable, switch, prop in (
            ("TESTFX_BUILDXL_FAST_ACCEPTANCE", "FastAcceptanceTest", "FastAcceptanceTest"),
            ("TESTFX_BUILDXL_CI", "CI", "ContinuousIntegrationBuild"),
        ):
            with self.subTest(switch=switch):
                self.assertEqual({prop: "true"}, literals(groups[(variable, "===", "true")]))
                self.assertIn(f"$properties += '/p:{prop}=true'", driver)
                self.assertRegex(driver, re.escape(f"$env:{variable} = ") + rf"(\${switch}\.IsPresent|\(\[bool\] \${switch}\))\.ToString\(\)\.ToLowerInvariant\(\)")

    def test_desktop_runtime_retains_classic_uwp_in_restore_and_graph(self) -> None:
        for runtime, skip in (("DotNetCore", "true"), ("FullFramework", "false")):
            for pack in (False, True):
                with self.subTest(runtime=runtime, pack=pack):
                    settings = self.driver_settings(pack=pack, runtime=runtime)
                    self.assertEqual(runtime, settings["RuntimeEnvironment"])
                    self.assertEqual(skip, settings["Properties"]["SkipUapTargetFramework"])
                    self.assertEqual(skip, settings["SkipUapEnvironment"])
        config = (ROOT / "eng" / "buildxl" / "config.dsc").read_text(encoding="utf-8")
        self.assertIn(
            'msBuildRuntime: Environment.getStringValue("TESTFX_BUILDXL_RUNTIME") === "FullFramework" ? "FullFramework" : "DotNetCore",',
            config,
        )
        self.assertIn(
            '["SkipUapTargetFramework", Environment.getStringValue("TESTFX_BUILDXL_SKIP_UAP")]',
            config,
        )

    def test_pack_targets_load_only_in_pack_mode_and_address_graph_nodes(self) -> None:
        buildxl = ROOT / "eng" / "buildxl"
        imports = ET.parse(buildxl / "msbuild.targets").getroot().findall("Import")
        self.assertEqual(
            [("pack.targets", "'$(TestFxBuildXLPack)' == 'true'")],
            [(item.get("Project"), " ".join(item.get("Condition", "").split())) for item in imports],
        )

        pack = ET.parse(buildxl / "pack.targets").getroot()
        no_build = [
            group for group in pack.findall("PropertyGroup")
            if " ".join(group.get("Condition", "").split()) == "'$(NoBuild)' == 'true'"
        ]
        self.assertEqual(1, len(no_build))
        # The pack stage must not rewrite the RAR state file that the graph's build node owns.
        self.assertEqual("true", no_build[0].findtext("DisableRarCache"))
        self.assertIsNotNone(no_build[0].find("ResolveAssemblyReferencesStateFile"))
        self.assertFalse((no_build[0].findtext("ResolveAssemblyReferencesStateFile") or "").strip())
        controller = [
            group for group in pack.findall("PropertyGroup")
            if "Microsoft.Testing.Extensions.PackagedApp.Controller" in group.get("Condition", "")
            and group.find("_GlobalPropertiesToRemoveFromProjectReferences") is not None
        ]
        self.assertEqual(1, len(controller))
        # Arcade's CI SymStore path omits the RID, so only the default RID may deploy the controller PDB.
        symstore = [
            group for group in pack.findall("PropertyGroup")
            if group.find("PublishWindowsPdb") is not None
        ]
        self.assertEqual(1, len(symstore))
        self.assertEqual("false", symstore[0].findtext("PublishWindowsPdb"))
        symstore_condition = " ".join(symstore[0].get("Condition", "").split())
        self.assertIn("'$(_PackagedAppControllerRuntimeIdentifier)' != ''", symstore_condition)
        self.assertIn("'$(_PackagedAppControllerRuntimeIdentifier)' != 'win-x64'", symstore_condition)
        removed = controller[0].findtext("_GlobalPropertiesToRemoveFromProjectReferences").split(";")
        self.assertEqual("$(_GlobalPropertiesToRemoveFromProjectReferences)", removed[0])
        product = ET.parse(
            ROOT / "src" / "MTP" / "Microsoft.Testing.Extensions.PackagedApp.MSBuild"
            / "Microsoft.Testing.Extensions.PackagedApp.MSBuild.csproj"
        ).getroot().find("Target[@Name='_AddPackagedAppControllerToPackage']/MSBuild")
        extra = {
            item.split("=", 1)[0] for item in product.get("Properties").split(";")
        } - {"Configuration", "TargetFramework"}
        # Every controller-only global must be stripped so its references hit the graph's cached configurations.
        self.assertEqual(extra, set(removed[1:]))
        address = pack.find("Target[@Name='_TestFxBuildXLAddressGraphInnerBuilds']")
        self.assertIsNotNone(address)
        self.assertEqual("_SdkPrepareProjectFlavorMatrix", address.get("AfterTargets"))
        self.assertEqual(
            ["%(_SdkProjectFlavorMatrixItem.UndefineProperties);BuildProjectReferences"],
            [item.text for item in address.iter("UndefineProperties")],
        )

    def test_classic_uwp_packaging_queries_the_negotiated_reference_framework(self) -> None:
        dotnet = ROOT / ".dotnet" / ("dotnet.exe" if sys.platform == "win32" else "dotnet")
        if not dotnet.is_file():
            self.skipTest("The repository-local .NET SDK is not restored.")
        with tempfile.TemporaryDirectory(prefix="testfx-buildxl-uwp-") as directory:
            fixture = Path(directory)
            targets = ROOT / "eng" / "buildxl" / "msbuild.targets"
            child = fixture / "dependency.proj"
            child.write_text(
                """<Project>
  <Target Name="GetPackagingOutputs">
    <WriteLinesToFile File="$(MSBuildProjectDirectory)/observed.txt"
                      Lines="$(TargetFramework)|$(Configuration)|$(Platform)" Overwrite="true" />
  </Target>
</Project>
""",
                encoding="utf-8",
            )
            parent = fixture / "parent.proj"
            project = ET.Element("Project")
            properties = ET.SubElement(project, "PropertyGroup")
            ET.SubElement(properties, "UwpMinimum").text = "uap10.0.16299"
            items = ET.SubElement(project, "ItemGroup")
            metadata = {
                "Include": str(child),
                "SetConfiguration": "Configuration=Release",
                "SetPlatform": "Platform=AnyCPU",
                "BuildReference": "true",
                "ReferenceOutputAssembly": "true",
            }
            ET.SubElement(items, "ProjectReferenceWithConfiguration", metadata)
            ET.SubElement(project, "Import", Project=str(targets))
            negotiate = ET.SubElement(
                project, "Target", Name="_GetProjectReferenceTargetFrameworkProperties"
            )
            negotiated = ET.SubElement(negotiate, "ItemGroup")
            ET.SubElement(
                negotiated, "_MSBuildProjectReferenceExistent",
                {**metadata, "SetTargetFramework": "TargetFramework=netstandard2.0"},
            )
            query = ET.SubElement(project, "Target", Name="GetPackagingOutputs")
            ET.SubElement(
                query, "MSBuild",
                Projects="@(ProjectReferenceWithConfiguration)",
                Targets="GetPackagingOutputs",
                Properties=(
                    "%(ProjectReferenceWithConfiguration.SetConfiguration);"
                    "%(ProjectReferenceWithConfiguration.SetPlatform)"
                ),
            )
            ET.ElementTree(project).write(parent, encoding="utf-8", xml_declaration=True)
            for framework, expected in (
                ("uap10.0.16299", "netstandard2.0"),
                ("net10.0", "net10.0"),
            ):
                with self.subTest(framework=framework):
                    process = subprocess.run(
                        [
                            str(dotnet), "msbuild", str(parent), "/t:GetPackagingOutputs",
                            f"/p:TargetFramework={framework}", "/nr:false", "/nologo",
                            f"/bl:{fixture / (framework + '.binlog')}",
                        ],
                        cwd=ROOT, capture_output=True, text=True, timeout=60, check=False,
                    )
                    self.assertEqual(0, process.returncode, process.stdout + process.stderr)
                    self.assertEqual(
                        f"{expected}|Release|AnyCPU\n",
                        (fixture / "observed.txt").read_text(encoding="utf-8-sig"),
                    )

    def test_controller_rid_does_not_leak_into_late_project_reference_queries(self) -> None:
        dotnet = ROOT / ".dotnet" / ("dotnet.exe" if sys.platform == "win32" else "dotnet")
        if not dotnet.is_file():
            self.skipTest("The repository-local .NET SDK is not restored.")
        with tempfile.TemporaryDirectory(prefix="testfx-buildxl-controller-") as directory:
            fixture = Path(directory)
            for name in ("direct", "transitive"):
                (fixture / f"{name}.proj").write_text(
                    """<Project>
  <Target Name="GetTargetFrameworks">
    <WriteLinesToFile File="$(MSBuildProjectFullPath).observed"
                      Lines="selector=$(_PackagedAppControllerRuntimeIdentifier)" Overwrite="true" />
  </Target>
</Project>
""",
                    encoding="utf-8",
                )
            parent = fixture / "Microsoft.Testing.Extensions.PackagedApp.Controller.proj"
            project = ET.Element("Project")
            items = ET.SubElement(project, "ItemGroup")
            ET.SubElement(items, "ProjectReference", Include=str(fixture / "direct.proj"))
            ET.SubElement(
                project, "Import", Project=str(ROOT / "eng" / "buildxl" / "pack.targets")
            )
            resolve = ET.SubElement(project, "Target", Name="ResolvePackageAssets")
            late = ET.SubElement(resolve, "ItemGroup")
            ET.SubElement(late, "ProjectReference", Include=str(fixture / "transitive.proj"))
            query = ET.SubElement(
                project, "Target", Name="Query", DependsOnTargets="ResolvePackageAssets"
            )
            ET.SubElement(
                query, "MSBuild", Projects="@(ProjectReference)", Targets="GetTargetFrameworks",
                RemoveProperties=(
                    "%(ProjectReference.GlobalPropertiesToRemove);"
                    "$(_GlobalPropertiesToRemoveFromProjectReferences)"
                ),
            )
            ET.ElementTree(project).write(parent, encoding="utf-8", xml_declaration=True)
            process = subprocess.run(
                [
                    str(dotnet), "msbuild", str(parent), "/t:Query", "/nr:false", "/nologo",
                    "/p:_PackagedAppControllerRuntimeIdentifier=win-arm64",
                    f"/bl:{fixture / 'queries.binlog'}",
                ],
                cwd=ROOT, capture_output=True, text=True, timeout=60, check=False,
            )
            self.assertEqual(0, process.returncode, process.stdout + process.stderr)
            for name in ("direct", "transitive"):
                with self.subTest(reference=name):
                    self.assertEqual(
                        "selector=\n",
                        (fixture / f"{name}.proj.observed").read_text(encoding="utf-8-sig"),
                    )

    def test_pack_overrides_track_the_product_targets_they_replace(self) -> None:
        def normalized(element: ET.Element | None, attribute: str) -> str:
            self.assertIsNotNone(element)
            return " ".join(element.get(attribute, "").split())

        overrides = ET.parse(ROOT / "eng" / "buildxl" / "pack.targets").getroot()
        analyzers = ET.parse(
            ROOT / "src" / "MSTest" / "MSTest.Analyzers.Package" / "MSTest.Analyzers.Package.csproj"
        ).getroot()
        product = analyzers.find("Target[@Name='_GenerateGlobalConfigs']/Exec")
        override = overrides.find("Target[@Name='_GenerateGlobalConfigs']")
        self.assertIsNotNone(override)
        generator = override.find("PropertyGroup/_TestFxGlobalConfigsGenerator")
        self.assertEqual(
            normalized(product, "EnvironmentVariables"),
            normalized(override.find("Exec"), "EnvironmentVariables"),
        )
        self.assertTrue(normalized(product, "WorkingDirectory").endswith(r"\MSTest.GlobalConfigsGenerator"))
        self.assertEqual(
            r"$(ArtifactsBinDir)MSTest.GlobalConfigsGenerator\$(Configuration)\$(NetCurrent)"
            r"\MSTest.GlobalConfigsGenerator.dll",
            generator.text,
        )
        generator_project = ET.parse(
            ROOT / "src" / "MSTest" / "MSTest.GlobalConfigsGenerator" / "MSTest.GlobalConfigsGenerator.csproj"
        ).getroot()
        self.assertEqual("$(NetCurrent)", generator_project.findtext("PropertyGroup/TargetFramework"))
        solution = ET.parse(ROOT / "TestFx.slnx").getroot()
        self.assertEqual(
            ["src/MSTest/MSTest.GlobalConfigsGenerator/MSTest.GlobalConfigsGenerator.csproj"],
            [
                dependency.get("Project")
                for dependency in solution.findall(
                    ".//Project[@Path='src/MSTest/MSTest.Analyzers.Package/MSTest.Analyzers.Package.csproj']"
                    "/BuildDependency"
                )
            ],
        )

        packaged_app = ET.parse(
            ROOT / "src" / "MTP" / "Microsoft.Testing.Extensions.PackagedApp.MSBuild"
            / "Microsoft.Testing.Extensions.PackagedApp.MSBuild.csproj"
        ).getroot()
        self.assertIsNone(overrides.find("Target[@Name='_AddPackagedAppControllerToPackage']"))
        controller_build = packaged_app.find("Target[@Name='_AddPackagedAppControllerToPackage']/MSBuild")
        # The pack stage runs with NoBuild=true; the per-RID controller layouts still have to be built.
        self.assertIn("NoBuild", controller_build.get("RemoveProperties").split(";"))
        sdk = ET.parse(ROOT / "src" / "MSTest" / "MSTest.Sdk" / "MSTest.Sdk.csproj").getroot()
        for owner, reference in (
            (sdk, "Microsoft.Testing.Extensions.PackagedApp.MSBuild.csproj"),
            (packaged_app, "Microsoft.Testing.Extensions.PackagedApp.Controller.csproj"),
        ):
            with self.subTest(reference=reference):
                matches = [
                    item for item in owner.iter("ProjectReference")
                    if item.get("Include", "").endswith(reference)
                ]
                self.assertEqual(1, len(matches))
                # Ordering-only references to multi-targeting projects would send GetTargetPath to an outer build.
                self.assertEqual("true", matches[0].get("SkipGetTargetFrameworkProperties"))
                self.assertEqual("false", matches[0].get("ReferenceOutputAssembly"))
                self.assertEqual(
                    "'$(NoBuild)' != 'true'", " ".join(matches[0].get("Condition", "").split())
                )

    def test_pack_entry_project_packs_every_solution_project_after_the_graph(self) -> None:
        script = r"""
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
$ast = [System.Management.Automation.Language.Parser]::ParseFile('__DRIVER__', [ref] $null, [ref] $null)
foreach ($name in 'Get-SolutionProjects', 'Get-BuildXLProjectItems', 'New-BuildXLPackEntryProject') {
    $function = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $name }, $true)
    if ($function) {
        . ([scriptblock]::Create($function.Extent.Text))
    }
}
$path = New-BuildXLPackEntryProject -Repo '__ROOT__' -ProjectPath '__SOLUTION__' -Output '__OUTPUT__'
Write-Output "ENTRY=$path"
"""
        with tempfile.TemporaryDirectory(prefix="testfx-buildxl-pack-entry-") as directory:
            script = (
                script.replace("__DRIVER__", str(ROOT / "eng" / "buildxl.ps1").replace("'", "''"))
                .replace("__ROOT__", str(ROOT).replace("'", "''"))
                .replace("__SOLUTION__", str(ROOT / "TestFx.slnx").replace("'", "''"))
                .replace("__OUTPUT__", directory.replace("'", "''"))
            )
            process = subprocess.run(
                [
                    "pwsh", "-NoLogo", "-NoProfile", "-NonInteractive", "-EncodedCommand",
                    base64.b64encode(script.encode("utf-16-le")).decode("ascii"),
                ],
                cwd=ROOT, capture_output=True, text=True, timeout=60, check=False,
            )
            self.assertEqual(0, process.returncode, process.stdout + process.stderr)
            entry = ET.parse(Path(directory) / "TestFx.BuildXL.Pack.proj").getroot()
            shards = {
                path.name: ET.parse(path).getroot()
                for path in Path(directory).glob("TestFx.BuildXL.Pack.*.proj")
            }

        solution = ET.parse(ROOT / "TestFx.slnx").getroot()
        expected = {
            str((ROOT / item.get("Path")).resolve()).lower()
            for item in solution.iter("Project") if item.get("Build") != "false"
        }
        excluded = {
            str((ROOT / item.get("Path")).resolve()).lower()
            for item in solution.iter("Project") if item.get("Build") == "false"
        }
        shard_paths = {str(Path(directory) / name).lower() for name in shards}
        references = [item.get("Include") for item in entry.findall("ItemGroup/ProjectReference")]
        self.assertEqual(len(references), len(set(references)))
        # The entry keeps the whole solution in the graph and schedules every shard; it does no work itself.
        self.assertEqual(expected | shard_paths, {reference.lower() for reference in references})
        self.assertTrue(excluded)
        self.assertFalse(excluded & {reference.lower() for reference in references})
        self.assertEqual(
            [{"Include": "Build", "Targets": "Build"}],
            [item.attrib for item in entry.findall("ItemGroup/ProjectReferenceTargets")],
        )
        self.assertEqual([], list(entry.find("Target[@Name='Build']")))

        src = str(ROOT / "src").lower() + os.sep
        mtp = str(ROOT / "src" / "MTP").lower() + os.sep
        test = str(ROOT / "test").lower() + os.sep
        packed: list[str] = []
        self.assertGreater(len(shards), 1)
        for name, shard in shards.items():
            with self.subTest(shard=name):
                shard_references = {
                    item.get("Include").lower() for item in shard.findall("ItemGroup/ProjectReference")
                }
                packs = [item.get("Include").lower() for item in shard.findall("ItemGroup/_TestFxPackProject")]
                self.assertTrue(packs)
                self.assertLessEqual(set(packs), shard_references)
                packed.extend(packs)
                if all(pack.startswith(mtp) for pack in packs):
                    # Microsoft.Testing.Platform packs only wait for src\MTP.
                    self.assertEqual({p for p in expected if p.startswith(mtp)}, shard_references)
                elif all(pack.startswith(src) for pack in packs):
                    # MSTest packs read companion and generator outputs from other src projects.
                    self.assertEqual({p for p in expected if p.startswith(src)}, shard_references)
                self.assertEqual(
                    [{"Include": "Build", "Targets": "Build"}],
                    [item.attrib for item in shard.findall("ItemGroup/ProjectReferenceTargets")],
                )
                self.assertEqual(
                    ["@(ProjectReference->'%(FullPath)')"],
                    [item.get("Include") for item in shard.findall("ItemGroup/GraphIsolationExemptReference")],
                )
                # Pack needs its own NoBuild configuration so items computed by cached build targets (satellites,
                # TFM-specific content) are recomputed instead of silently dropped.
                self.assertEqual(
                    [{"Projects": "@(_TestFxPackProject)", "Targets": "Pack", "Properties": "NoBuild=true"}],
                    [item.attrib for item in shard.findall("Target[@Name='Build']/MSBuild")],
                )

        # Every packable (non-test) solution project is packed exactly once.
        self.assertEqual(len(packed), len(set(packed)))
        self.assertEqual({p for p in expected if not p.startswith(test)}, set(packed))

    def telemetry_mac_cache(
        self, initial: dict | None, getmac: dict
    ) -> tuple[dict, str]:
        fixture = base64.b64encode(
            json.dumps({"Initial": initial, "GetMac": getmac}).encode("utf-8")
        ).decode("ascii")
        script = r"""
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
Set-StrictMode -Version 2.0
$tokens = $null
$parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile(
    '__DRIVER__', [ref] $tokens, [ref] $parseErrors)
if ($parseErrors.Count -ne 0) { throw 'The driver must parse before extracting its helper.' }
$helpers = @($ast.FindAll({
    param($node)
    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
        $node.Name -eq '__HELPER__'
}, $true))
if ($helpers.Count -ne 1) { throw 'Expected exactly one __HELPER__ helper.' }
# Load only the actual helper; never execute driver setup, restore or build code.
. ([scriptblock]::Create($helpers[0].Extent.Text))
$fixture = [Text.Encoding]::UTF8.GetString(
    [Convert]::FromBase64String('__FIXTURE__')) | ConvertFrom-Json -AsHashtable
# A unique per-test key keeps the real Visual Studio telemetry cache untouched.
$keyName = 'Software\TestFx.BuildXL.Tests.' + [Guid]::NewGuid().ToString('N')
$getmacCalls = 0
$global:LASTEXITCODE = 0
function getmac.exe {
    if ($args.Count -ne 0) { throw 'Visual Studio telemetry runs getmac without arguments.' }
    $script:getmacCalls++
    if ($script:fixture.GetMac.Throw) { throw 'getmac is unavailable.' }
    $global:LASTEXITCODE = $script:fixture.GetMac.ExitCode
    Write-Output ($script:fixture.GetMac.Output -split "`n")
}
try {
    if ($null -ne $fixture.Initial) {
        $key = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey($keyName)
        try {
            $kind = [Microsoft.Win32.RegistryValueKind] $fixture.Initial.Kind
            $key.SetValue('mac.address', $fixture.Initial.Value, $kind)
        }
        finally {
            $key.Dispose()
        }
    }

    __HELPER__ -KeyName $keyName
    $result = [ordered]@{ KeyExists = $false; Value = $null; Kind = $null; GetMacCalls = $getmacCalls }
    $key = [Microsoft.Win32.Registry]::CurrentUser.OpenSubKey($keyName)
    if ($null -ne $key) {
        try {
            $result.KeyExists = $true
            if ($key.GetValueNames() -contains 'mac.address') {
                $result.Value = $key.GetValue('mac.address')
                $result.Kind = $key.GetValueKind('mac.address').ToString()
            }
        }
        finally {
            $key.Dispose()
        }
    }
}
finally {
    [Microsoft.Win32.Registry]::CurrentUser.DeleteSubKeyTree($keyName, $false)
}
Write-Output ('BUILDXL_MAC_CACHE_RESULT=' + ($result | ConvertTo-Json -Compress))
"""
        script = (
            script.replace(
                "__DRIVER__", str(ROOT / "eng" / "buildxl.ps1").replace("'", "''")
            )
            .replace("__HELPER__", MAC_CACHE_HELPER)
            .replace("__FIXTURE__", fixture)
        )
        command = base64.b64encode(script.encode("utf-16-le")).decode("ascii")
        process = subprocess.run(
            [
                "pwsh", "-NoLogo", "-NoProfile", "-NonInteractive",
                "-OutputFormat", "Text", "-EncodedCommand", command,
            ],
            cwd=ROOT,
            capture_output=True,
            text=True,
            timeout=30,
            check=False,
        )
        self.assertEqual(0, process.returncode, process.stdout + process.stderr)
        self.assertEqual("", process.stderr.strip())
        marker = "BUILDXL_MAC_CACHE_RESULT="
        results = [
            line.removeprefix(marker)
            for line in process.stdout.splitlines() if line.startswith(marker)
        ]
        self.assertEqual(1, len(results), process.stdout)
        diagnostics = "\n".join(
            line for line in process.stdout.splitlines() if not line.startswith(marker)
        )
        return json.loads(results[0]), diagnostics

    @unittest.skipUnless(sys.platform == "win32", "Uses the current user's registry.")
    def test_missing_telemetry_mac_cache_is_seeded_with_visual_studio_hash(self) -> None:
        result, diagnostics = self.telemetry_mac_cache(
            None, {"Throw": False, "ExitCode": 0, "Output": GETMAC_OUTPUT}
        )
        self.assertEqual(
            {
                "KeyExists": True, "Value": SEEDED_MAC_HASH,
                "Kind": "String", "GetMacCalls": 1,
            },
            result,
        )
        self.assertIn("Cached the Visual Studio telemetry MAC hash", diagnostics)

    @unittest.skipUnless(sys.platform == "win32", "Uses the current user's registry.")
    def test_accepted_telemetry_mac_cache_is_preserved_without_getmac(self) -> None:
        cases = (
            ("string-prefix", "s:" + CACHED_HASH),
            ("repeated-string-prefix", "s:s:" + CACHED_HASH),
            ("unprefixed", CACHED_HASH),
            ("non-numeric-double-prefix", "d:" + CACHED_HASH),
        )
        for name, value in cases:
            with self.subTest(case=name):
                result, diagnostics = self.telemetry_mac_cache(
                    {"Kind": "String", "Value": value},
                    {"Throw": False, "ExitCode": 0, "Output": GETMAC_OUTPUT},
                )
                self.assertEqual(
                    {"KeyExists": True, "Value": value, "Kind": "String", "GetMacCalls": 0},
                    result,
                )
                self.assertEqual("", diagnostics.strip())

    @unittest.skipUnless(sys.platform == "win32", "Uses the current user's registry.")
    def test_rejected_telemetry_mac_cache_is_replaced(self) -> None:
        cases = (
            ("uppercase-hash", "String", "s:" + CACHED_HASH.upper()),
            ("short-hash", "String", "s:" + CACHED_HASH[:-1]),
            ("numeric-double", "String", "d:" + "1" * 64),
            ("dword", "DWord", 42),
        )
        for name, kind, value in cases:
            with self.subTest(case=name):
                result, _ = self.telemetry_mac_cache(
                    {"Kind": kind, "Value": value},
                    {"Throw": False, "ExitCode": 0, "Output": GETMAC_OUTPUT},
                )
                self.assertEqual(
                    {
                        "KeyExists": True, "Value": SEEDED_MAC_HASH,
                        "Kind": "String", "GetMacCalls": 1,
                    },
                    result,
                )

    @unittest.skipUnless(sys.platform == "win32", "Uses the current user's registry.")
    def test_unusable_getmac_result_writes_nothing_and_continues(self) -> None:
        cases = (
            ("nonzero-exit", {"Throw": False, "ExitCode": 1, "Output": GETMAC_OUTPUT},
             "getmac exited 1"),
            ("zero-address-only", {
                "Throw": False, "ExitCode": 0,
                "Output": "00-00-00-00-00-00   Media disconnected",
            }, "getmac exited 0"),
            ("empty-output", {"Throw": False, "ExitCode": 0, "Output": ""},
             "getmac exited 0"),
            ("unavailable", {"Throw": True, "ExitCode": 0, "Output": ""},
             "getmac is unavailable."),
        )
        for name, getmac, diagnostic in cases:
            with self.subTest(case=name):
                result, diagnostics = self.telemetry_mac_cache(None, getmac)
                self.assertEqual(
                    {"KeyExists": False, "Value": None, "Kind": None, "GetMacCalls": 1},
                    result,
                )
                self.assertIn("Visual Studio telemetry MAC hash not cached", diagnostics)
                self.assertIn(diagnostic, diagnostics)

    def assert_collected(
        self,
        source_files: dict[str, bytes],
        expected_files: dict[str, bytes],
        expected_evidence: bool,
        collections: int = 1,
    ) -> None:
        with tempfile.TemporaryDirectory(prefix="buildxl-pipeline-tests-") as directory:
            root = Path(directory)
            sources = root / "source checkout with spaces"
            sources.mkdir()
            buildxl = sources / "artifacts" / "buildxl"
            evidence = root / "artifact staging with spaces" / "buildxl-Debug-Attempt2"
            for relative, content in source_files.items():
                path = buildxl / relative
                path.parent.mkdir(parents=True, exist_ok=True)
                path.write_bytes(content)

            # Execute the shipping collector, not a Python implementation of its allowlist.
            script = self.step(COLLECT_STEP)["pwsh"]
            for variable, value in {
                "$(Build.SourcesDirectory)": sources,
                "$(BuildXLArtifacts)": evidence,
            }.items():
                script = script.replace(variable, str(value).replace("'", "''"))
            self.assertNotRegex(script, r"\$\([A-Za-z][A-Za-z0-9.]*\)")
            command = base64.b64encode(
                ("$ErrorActionPreference = 'Stop'\n" + script).encode("utf-16-le")
            ).decode("ascii")
            for collection in range(1, collections + 1):
                with self.subTest(collection=collection):
                    if collection > 1:
                        self.assertTrue(evidence.is_dir(), "Reuse the populated staging tree.")
                    process = subprocess.run(
                        [
                            "pwsh", "-NoLogo", "-NoProfile", "-NonInteractive",
                            "-OutputFormat", "Text", "-EncodedCommand", command,
                        ],
                        cwd=root,
                        capture_output=True,
                        text=True,
                        timeout=30,
                        check=False,
                    )
                    self.assertEqual(0, process.returncode, process.stdout + process.stderr)
                    self.assertEqual("", process.stderr.strip())
                    marker = "##vso[task.setvariable variable=BuildXLHasEvidence]"
                    self.assertEqual(
                        [marker + ("True" if expected_evidence else "False")],
                        [line for line in process.stdout.splitlines() if line.startswith(marker)],
                    )
                    self.assertEqual(expected_files, file_contents(evidence))
                    self.assertEqual(expected_evidence, evidence.exists())
                    for excluded in (
                        "bin", "cache", "Out/Bin", "Out/Cache",
                        "logs/logs", "Out/Logs/MSBuild/MSBuild",
                    ):
                        self.assertFalse((evidence / excluded).exists(), excluded)
                    self.assertEqual(
                        source_files, file_contents(buildxl), "Sources must be copied, not moved."
                    )
                    if not source_files:
                        self.assertFalse(buildxl.exists(), "A missing output root must remain absent.")

    def test_collector_retains_exact_complete_outputs_and_excludes_bin_and_cache(self) -> None:
        self.assert_collected(
            source_files={
                "toolchain.json": b'{"engine":"fixture","configuration":"Debug"}\n',
                "config.dsc": b"export const projects = ['TestFx.slnx'];\r\n",
                "logs/BuildXL.log": b"\x00engine log\r\n\xff",
                "logs/worker 01/BuildXL.stats": b"pip-count=17\n",
                "Out/Logs/MSBuild/graph.binlog": b"\x00\x01graph\xfe",
                "Out/Logs/MSBuild/project with spaces/build.log": b"project built\n",
                "bin/Debug/product.dll": b"not evidence: binary",
                "cache/actions/state": b"not evidence: action cache",
                "Out/Bin/product.dll": b"not evidence: engine output",
                "Out/Cache/fingerprints": b"not evidence: fingerprints",
                "Out/Logs/unrelated.log": b"not evidence: sibling log",
                "unrelated.json": b'{"not":"evidence"}',
            },
            expected_files={
                "toolchain.json": b'{"engine":"fixture","configuration":"Debug"}\n',
                "config.dsc": b"export const projects = ['TestFx.slnx'];\r\n",
                "logs/BuildXL.log": b"\x00engine log\r\n\xff",
                "logs/worker 01/BuildXL.stats": b"pip-count=17\n",
                "Out/Logs/MSBuild/graph.binlog": b"\x00\x01graph\xfe",
                "Out/Logs/MSBuild/project with spaces/build.log": b"project built\n",
            },
            expected_evidence=True,
        )

    def test_collector_repeated_collection_does_not_nest_log_directories(self) -> None:
        self.assert_collected(
            source_files={
                "toolchain.json": b'{"engine":"repeated-collection"}\n',
                "config.dsc": b"repeated configuration\r\n",
                "logs/BuildXL.log": b"\x00engine log\xff",
                "logs/worker 01/BuildXL.stats": b"pip-count=23\n",
                "Out/Logs/MSBuild/graph.binlog": b"\x00repeated graph\xfe",
                "Out/Logs/MSBuild/project with spaces/build.log": b"project built again\n",
                "bin/Debug/product.dll": b"excluded binary",
                "cache/state": b"excluded cache",
            },
            expected_files={
                "toolchain.json": b'{"engine":"repeated-collection"}\n',
                "config.dsc": b"repeated configuration\r\n",
                "logs/BuildXL.log": b"\x00engine log\xff",
                "logs/worker 01/BuildXL.stats": b"pip-count=23\n",
                "Out/Logs/MSBuild/graph.binlog": b"\x00repeated graph\xfe",
                "Out/Logs/MSBuild/project with spaces/build.log": b"project built again\n",
            },
            expected_evidence=True,
            collections=2,
        )

    def test_collector_retains_partial_failure_outputs_with_missing_directories(self) -> None:
        cases = (
            (
                "toolchain-only",
                {"toolchain.json": b'{"restore":"failed"}\n', "bin/drop.dll": b"excluded"},
                {"toolchain.json": b'{"restore":"failed"}\n'},
            ),
            (
                "configuration-only",
                {"config.dsc": b"partial configuration\r\n", "cache/state": b"excluded"},
                {"config.dsc": b"partial configuration\r\n"},
            ),
            (
                "engine-logs-only",
                {"logs/engine failure.log": b"\x00failed before project graph\xff"},
                {"logs/engine failure.log": b"\x00failed before project graph\xff"},
            ),
            (
                "project-logs-only",
                {"Out/Logs/MSBuild/failure.binlog": b"\x00project failure\xfe"},
                {"Out/Logs/MSBuild/failure.binlog": b"\x00project failure\xfe"},
            ),
        )
        for name, source_files, expected_files in cases:
            with self.subTest(case=name):
                self.assert_collected(source_files, expected_files, expected_evidence=True)

    def test_collector_handles_absent_outputs_without_secondary_failure(self) -> None:
        self.assert_collected({}, {}, expected_evidence=False)

    def test_collector_ignores_bin_and_cache_only_outputs(self) -> None:
        self.assert_collected(
            source_files={
                "bin/Release/product.dll": b"binary only",
                "cache/engine.state": b"cache only",
                "Out/Bin/native.dll": b"native binary only",
                "Out/Cache/fingerprints": b"fingerprints only",
                "Out/Logs/not-msbuild.log": b"unrelated log only",
            },
            expected_files={},
            expected_evidence=False,
        )


if __name__ == "__main__":
    unittest.main(verbosity=2)
