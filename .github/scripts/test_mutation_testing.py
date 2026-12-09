#!/usr/bin/env python3

import importlib.util
import json
import pathlib
import re
import subprocess
import tempfile
import unittest
import xml.etree.ElementTree as ET
from unittest.mock import call, patch


SCRIPT_PATH = pathlib.Path(__file__).with_name("mutation_testing.py")
REPOSITORY_ROOT = SCRIPT_PATH.parents[2]
SPEC = importlib.util.spec_from_file_location("mutation_testing", SCRIPT_PATH)
assert SPEC is not None
assert SPEC.loader is not None
MUTATION_TESTING = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(MUTATION_TESTING)


def module(module_id: str, *, legacy: bool = False) -> dict:
    return {
        "id": module_id,
        "displayName": module_id.replace("-", " ").title(),
        "project": f"src/{module_id}/{module_id}.csproj",
        "testProjects": [f"test/{module_id}.Tests/{module_id}.Tests.csproj"],
        "timeoutMinutes": 360,
        "enabled": True,
        "legacyReport": legacy,
        "day": "monday",
    }


def manifest(*modules: dict) -> dict:
    return {
        "schemaVersion": 1,
        "knownTargetCount": len(modules),
        "modules": list(modules),
    }


def declared_target_frameworks(
    project: ET.Element, properties: dict[str, str] | None = None
) -> set[str]:
    def expand_property(match: re.Match[str]) -> str:
        name = match.group(1)
        if properties is None or name not in properties:
            raise ValueError(f"Unknown target-framework property: {name}")
        return properties[name]

    return {
        framework.strip()
        for declaration in project.iter()
        if declaration.tag in ("TargetFramework", "TargetFrameworks")
        and declaration.text is not None
        for framework in re.sub(
            r"\$\(([^)]+)\)", expand_property, declaration.text
        ).split(";")
        if framework.strip()
    }


def write_mutation_report(path: pathlib.Path, statuses: list[str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(
        json.dumps(
            {
                "files": {
                    "src/Example.cs": {
                        "mutants": [
                            {"id": str(index), "status": status}
                            for index, status in enumerate(statuses)
                        ]
                    }
                }
            }
        ),
        encoding="utf-8",
    )


class MutationTestingTests(unittest.TestCase):
    def test_weekly_rotation_covers_each_shard_once(self) -> None:
        target_manifest = MUTATION_TESTING.load_manifest(
            REPOSITORY_ROOT / "eng" / "mutation-testing" / "modules.json"
        )
        expected_groups = {
            "monday": {"platform-core"},
            "tuesday": {"azure-foundry", "logging", "open-telemetry", "telemetry", "platform-ai"},
            "wednesday": {
                "configuration", "crash-dump", "hang-dump", "hosting",
                "hot-reload", "packaged-app", "retry",
                "video-recorder",
            },
            "thursday": {
                "azure-devops-report", "ctrf-report", "github-actions-report",
                "html-report", "junit-report", "trx-report", "trx-report-abstractions",
            },
            "friday": {
                "extension-msbuild", "vstest-bridge", "platform-msbuild",
                "adapter-hosting", "mstest-adapter", "adapter-platform-services",
            },
            "saturday": {
                "analyzer-code-fixes", "mstest-source-generation",
                "mstest-analyzers", "test-framework",
                "test-framework-source-generation", "global-configs-generator",
            },
            "sunday": {
                "server-mode-client", "mstest-winui", "mstest-uwp", "windows-ui-automation",
            },
        }
        selected_ids = []
        for day, expected in expected_groups.items():
            with self.subTest(day=day):
                matrix = MUTATION_TESTING.build_matrix(target_manifest, REPOSITORY_ROOT, day)
                self.assertEqual(
                    expected,
                    {shard.get("moduleId", shard["id"]) for shard in matrix["include"]},
                )
                selected_ids.extend(shard["id"] for shard in matrix["include"])
        all_shards = MUTATION_TESTING.build_matrix(target_manifest, REPOSITORY_ROOT)["include"]
        self.assertEqual(50, len(all_shards))
        self.assertCountEqual([shard["id"] for shard in all_shards], selected_ids)
        self.assertEqual(len(selected_ids), len(set(selected_ids)))
        for shard in all_shards:
            original = next(
                item for item in target_manifest["modules"]
                if item["id"] == shard.get("moduleId", shard["id"])
            )
            self.assertEqual(original["testProjects"], shard["testProjects"])

    def test_manifest_rejects_invalid_rotation_and_shard_counts(self) -> None:
        for changes in [
            {"day": None}, {"day": "Monday"}, {"day": "all"},
            {"shardCount": 0}, {"shardCount": 33}, {"shardCount": True},
            {"shardCount": 1.5},
        ]:
            with self.subTest(changes=changes), tempfile.TemporaryDirectory() as directory:
                path = pathlib.Path(directory) / "manifest.json"
                path.write_text(
                    json.dumps(manifest(module("one", legacy=True) | changes)),
                    encoding="utf-8",
                )
                with self.assertRaisesRegex(ValueError, "invalid (day|shardCount)"):
                    MUTATION_TESTING.load_manifest(path)

    def test_manifest_rejects_invalid_coverage_analysis(self) -> None:
        for value in ["perTestIsolated", "PerTest", None, True]:
            with self.subTest(value=value), tempfile.TemporaryDirectory() as directory:
                path = pathlib.Path(directory) / "manifest.json"
                path.write_text(
                    json.dumps(manifest(module("one", legacy=True) | {"coverageAnalysis": value})),
                    encoding="utf-8",
                )
                with self.assertRaisesRegex(ValueError, "invalid coverageAnalysis"):
                    MUTATION_TESTING.load_manifest(path)

    def test_create_config_applies_module_coverage_analysis_only_when_set(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory).resolve()
            base_config = root / "base.json"
            original = {"stryker-config": {"mutate": ["!**/*.g.cs"], "test-runner": "mtp"}}
            base_config.write_text(json.dumps(original), encoding="utf-8")
            for value in ["perTestInIsolation", "all"]:
                output = root / value
                target = module("one", legacy=True) | {"coverageAnalysis": value}
                MUTATION_TESTING.write_config(target, base_config, output, root, None)
                config = json.loads((output / "stryker-config.json").read_text())
                self.assertEqual(
                    original["stryker-config"] | {"coverage-analysis": value},
                    config["stryker-config"],
                )
            output = root / "default"
            MUTATION_TESTING.write_config(module("one", legacy=True), base_config, output, root, None)
            self.assertEqual(original, json.loads((output / "stryker-config.json").read_text()))
            self.assertEqual(original, json.loads(base_config.read_text()))

    def test_shard_files_are_stable_disjoint_and_include_linked_sources(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory).resolve()
            source_paths = [
                root / "src" / area / f"Source{index}.cs"
                for area in ("Core", "Polyfills", "Shared")
                for index in range(20)
            ]
            ignored = [
                root / "artifacts" / "obj" / "AssemblyInfo.cs",
                root / "src" / "Core" / "Source.g.cs",
                root / "src" / "Core" / "Source.generated.cs",
                root / "src" / "Core" / "Source.Generated.cs",
            ]
            items = [{"FullPath": str(path)} for path in source_paths + ignored]
            compile_items = {"Items": {"Compile": items + items[:1]}}
            buckets = MUTATION_TESTING.shard_files(compile_items, root, 4)
            self.assertTrue(all(buckets))
            self.assertCountEqual(
                [path.as_posix() for path in source_paths],
                [path for bucket in buckets for path in bucket],
            )
            compile_items["Items"]["Compile"].reverse()
            self.assertEqual(buckets, MUTATION_TESTING.shard_files(compile_items, root, 4))
            relocated = {
                "Items": {"Compile": [
                    {"FullPath": str(root / "relocated" / path.relative_to(root))}
                    for path in source_paths
                ]}
            }
            relocated_buckets = MUTATION_TESTING.shard_files(relocated, root / "relocated", 4)
            self.assertEqual(
                [[pathlib.Path(path).relative_to(root) for path in bucket] for bucket in buckets],
                [
                    [pathlib.Path(path).relative_to(root / "relocated") for path in bucket]
                    for bucket in relocated_buckets
                ],
            )

    def test_create_config_retains_exclusions_and_selects_exact_shard_files(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory).resolve()
            base_config = root / "base.json"
            original = {"stryker-config": {"mutate": ["!**/*.g.cs"], "test-runner": "mtp"}}
            base_config.write_text(json.dumps(original), encoding="utf-8")
            items = root / "compile.json"
            paths = [root / "src" / f"Source{index}.cs" for index in range(20)]
            items.write_text(json.dumps({
                "Items": {"Compile": [{"FullPath": str(path)} for path in paths]}
            }), encoding="utf-8")
            target = module("one", legacy=True) | {"shardCount": 2}
            selected = []
            for shard in MUTATION_TESTING.enabled_modules(manifest(target)):
                output = root / shard["id"]
                MUTATION_TESTING.write_config(shard, base_config, output, root, items)
                config = json.loads((output / "stryker-config.json").read_text())
                selection = json.loads((output / "shard-selection.json").read_text())
                self.assertEqual(shard["id"], selection["id"])
                self.assertEqual(
                    selection["files"] + ["!**/*.g.cs"], config["stryker-config"]["mutate"]
                )
                self.assertEqual("mtp", config["stryker-config"]["test-runner"])
                selected.extend(selection["files"])
            self.assertCountEqual([path.as_posix() for path in paths], selected)
            self.assertEqual(original, json.loads(base_config.read_text()))
            with self.assertRaisesRegex(ValueError, "require evaluated Compile items"):
                MUTATION_TESTING.write_config(shard, base_config, root / "missing", root, None)
            items.write_text('{"Items": {"Compile": []}}', encoding="utf-8")
            with self.assertRaisesRegex(ValueError, "selects no source files"):
                MUTATION_TESTING.write_config(shard, base_config, root / "empty", root, items)

    def test_create_config_retains_linked_source_spellings(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory).resolve()
            base_config = root / "base.json"
            base_config.write_text('{"stryker-config": {"mutate": ["!**/*.g.cs"]}}')
            linked = root / "src" / "Shared" / "Source.cs"
            project = root / "src" / "Core" / "Core.csproj"
            spellings = [
                (project.parent / ".." / "Shared" / "Source.cs").as_posix(),
                "../Shared/Source.cs",
            ]
            items = root / "compile.json"
            items.write_text(json.dumps({"Items": {"Compile": [
                {"FullPath": str(linked), "Identity": identity} for identity in spellings
            ]}}))
            target = module("one", legacy=True) | {
                "project": project.relative_to(root).as_posix(), "shardCount": 2,
            }
            shard = next(
                shard for shard, files in zip(
                    MUTATION_TESTING.enabled_modules(manifest(target)),
                    MUTATION_TESTING.shard_files(json.loads(items.read_text()), root, 2),
                ) if files
            )
            output = root / "output"
            MUTATION_TESTING.write_config(shard, base_config, output, root, items)
            config = json.loads((output / "stryker-config.json").read_text())
            self.assertCountEqual(
                [linked.as_posix(), spellings[0], "!**/*.g.cs"],
                config["stryker-config"]["mutate"],
            )
            selection = json.loads((output / "shard-selection.json").read_text())
            self.assertEqual([linked.as_posix()], selection["files"])

    def test_record_module_preserves_linked_source_mutants(self) -> None:
        for spelling in [
            "/repo/src/Core/../Shared/Source.cs",
            r"C:\repo\src\Core\..\Shared\Source.cs",
        ]:
            with self.subTest(spelling=spelling), tempfile.TemporaryDirectory() as directory:
                root = pathlib.Path(directory)
                canonical = spelling.replace("\\", "/").replace("Core/../", "")
                target_manifest = manifest(module("client", legacy=True) | {"shardCount": 2})
                (root / "shard-selection.json").write_text(json.dumps({
                    "id": "client-1", "files": [canonical],
                }))
                report_path = root / "mutation-report.json"
                report_path.write_text(json.dumps({"files": {
                    spelling: {"mutants": [{"id": "1", "status": "Killed"}]},
                    "/repo/src/Other.cs": {"mutants": [{"id": "2", "status": "Ignored"}]},
                }}))
                result = MUTATION_TESTING.record_module(
                    target_manifest, "client-1", root, "sha", 0, 10,
                )
                self.assertEqual("success", result["status"])
                self.assertEqual(1, result["counts"]["Killed"])
                self.assertEqual(0, result["counts"]["Ignored"])
                self.assertEqual([canonical], list(json.loads(report_path.read_text())["files"]))

    def test_daily_aggregate_does_not_require_other_days(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target_manifest = manifest(
                module("monday", legacy=True),
                module("tuesday") | {"day": "tuesday"},
            )
            artifact = root / "artifacts" / "tuesday"
            write_mutation_report(artifact / "reports" / "mutation-report.json", ["Killed"])
            MUTATION_TESTING.record_module(target_manifest, "tuesday", artifact, "sha", 0, 5)
            report = MUTATION_TESTING.aggregate_results(
                target_manifest, root / "artifacts", root / "full", "sha", "tuesday"
            )
            self.assertTrue(report["complete"])
            self.assertEqual((1, 1, 2), (
                report["expectedModules"], report["expectedProjects"], report["enabledProjects"]
            ))
            self.assertEqual(
                {"monday": ["monday"], "tuesday": ["tuesday"]}, report.get("shardLayouts")
            )
            self.assertEqual(["tuesday"], [item["id"] for item in report["modules"]])
            self.assertEqual(1, report["totals"]["Killed"])
            weekly = MUTATION_TESTING.aggregate_results(
                target_manifest, root / "artifacts", root / "weekly", "sha"
            )
            self.assertFalse(weekly["complete"])
            self.assertEqual(["`monday` did not upload a module result."], weekly["problems"])

    def test_shard_reports_and_legacy_merge_preserve_identity_without_double_counting(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target_manifest = manifest(module("client", legacy=True) | {"shardCount": 2})
            all_files = [f"/repo/src/Source{index}.cs" for index in range(2)]
            for index in range(2):
                shard_id = f"client-{index + 1}"
                artifact = root / "artifacts" / shard_id
                artifact.mkdir(parents=True)
                (artifact / "shard-selection.json").write_text(json.dumps({
                    "id": shard_id, "files": [all_files[index]],
                }), encoding="utf-8")
                report_path = artifact / "mutation-report.json"
                report_path.write_text(json.dumps({
                    "schemaVersion": "2",
                    "files": {
                        path: {"mutants": [{
                            "id": "0", "status": "Killed" if offset == index else "Ignored",
                            "coveredBy": ["test"], "killedBy": ["test"],
                        }]}
                        for offset, path in enumerate(all_files)
                    },
                    "testFiles": {"/repo/test/Test.cs": {"tests": [{"id": "test", "name": "Test"}]}},
                }), encoding="utf-8")
                result = MUTATION_TESTING.record_module(
                    target_manifest, shard_id, artifact, "sha", 0, 10
                )
                self.assertEqual("success", result["status"])
                self.assertEqual(1, result["counts"]["Killed"])
                self.assertEqual(0, result["counts"]["Ignored"])
                self.assertEqual([all_files[index]], list(
                    json.loads(report_path.read_text())["files"]
                ))
            report = MUTATION_TESTING.aggregate_results(
                target_manifest, root / "artifacts", root / "full", "sha"
            )
            self.assertTrue(report["complete"])
            self.assertEqual((2, 1, 2), (
                report["expectedModules"], report["expectedProjects"], report["totals"]["Killed"]
            ))
            self.assertEqual(2, report.get("enabledShards"))
            self.assertEqual({"client": ["client-1", "client-2"]}, report.get("shardLayouts"))
            legacy = root / "full" / "modules" / "client"
            combined = json.loads((legacy / "reports" / "mutation-report.json").read_text())
            self.assertEqual(all_files, list(combined["files"]))
            self.assertEqual(
                ["client-1:test", "client-2:test"],
                [test["id"] for test in combined["testFiles"]["/repo/test/Test.cs"]["tests"]],
            )
            for index, file in enumerate(combined["files"].values(), 1):
                self.assertEqual([{
                    "id": f"client-{index}:0", "status": "Killed",
                    "coveredBy": [f"client-{index}:test"], "killedBy": [f"client-{index}:test"],
                }], file["mutants"])
            metadata = json.loads((legacy / "module-result.json").read_text())
            self.assertEqual(("client", "sha", "success"), (
                metadata["module"]["id"], metadata["sourceCommit"], metadata["status"]
            ))
            for wrong_sha in ("sha", "other"):
                with self.subTest(source=wrong_sha):
                    if wrong_sha == "sha":
                        (root / "artifacts" / "client-2" / "module-result.json").unlink()
                    else:
                        MUTATION_TESTING.record_module(
                            target_manifest, "client-2", root / "artifacts" / "client-2",
                            wrong_sha, 0, 10,
                        )
                    partial_dir = root / f"partial-{wrong_sha}"
                    partial = MUTATION_TESTING.aggregate_results(
                        target_manifest, root / "artifacts", partial_dir, "sha"
                    )
                    self.assertFalse(partial["complete"])
                    self.assertFalse((partial_dir / "modules" / "client").exists())

    def test_shard_report_rejects_empty_or_wrong_selection(self) -> None:
        for selection in [
            {"id": "client-1", "files": ["/missing.cs"]},
            {"id": "wrong", "files": ["src/Example.cs"]},
        ]:
            with self.subTest(selection=selection), tempfile.TemporaryDirectory() as directory:
                root = pathlib.Path(directory)
                (root / "shard-selection.json").write_text(json.dumps(selection), encoding="utf-8")
                write_mutation_report(root / "mutation-report.json", ["Killed"])
                result = MUTATION_TESTING.record_module(
                    manifest(module("client", legacy=True) | {"shardCount": 2}),
                    "client-1", root, "sha", 0, 1,
                )
                self.assertEqual("invalid-report", result["status"])
                self.assertEqual(0, result["counts"]["Killed"])

    def test_repository_manifest_onboards_every_mtp_extension(self) -> None:
        target_manifest = MUTATION_TESTING.load_manifest(
            REPOSITORY_ROOT / "eng" / "mutation-testing" / "modules.json"
        )
        configured_projects = {
            target["project"]
            for target in target_manifest["modules"]
            if target["enabled"]
            and target["project"].startswith(
                "src/MTP/Microsoft.Testing.Extensions."
            )
        }
        extension_projects = {
            project.relative_to(REPOSITORY_ROOT).as_posix()
            for project in REPOSITORY_ROOT.glob(
                "src/MTP/Microsoft.Testing.Extensions.*/*.csproj"
            )
        }
        excluded_projects = {
            excluded["project"]
            for excluded in target_manifest.get("excludedProjects", [])
            if excluded["project"].startswith(
                "src/MTP/Microsoft.Testing.Extensions."
            )
        }

        self.assertEqual(extension_projects, configured_projects | excluded_projects)
        self.assertEqual(set(), configured_projects & excluded_projects)

    def test_repository_manifest_covers_every_source_project(self) -> None:
        target_manifest = MUTATION_TESTING.load_manifest(
            REPOSITORY_ROOT / "eng" / "mutation-testing" / "modules.json"
        )
        source_projects = {
            project.relative_to(REPOSITORY_ROOT).as_posix()
            for project in (REPOSITORY_ROOT / "src").rglob("*.csproj")
        }
        manifest_projects = {
            module["project"] for module in target_manifest["modules"]
        } | {
            excluded["project"]
            for excluded in target_manifest.get("excludedProjects", [])
        }

        self.assertEqual(source_projects, manifest_projects)
        self.assertEqual(len(source_projects), target_manifest["knownTargetCount"])
        # Keep the explicitly justified exclusions inventoried.
        self.assertEqual(
            {
                "src/MTP/Microsoft.Testing.Extensions.PackagedApp.MSBuild/Microsoft.Testing.Extensions.PackagedApp.MSBuild.csproj",
                "src/MTP/Microsoft.Testing.Extensions.PackagedApp.Controller/Microsoft.Testing.Extensions.PackagedApp.Controller.csproj",
                "src/MSTest/MSTest.Sdk/MSTest.Sdk.csproj",
                "src/MSTest/MSTest/MSTest.csproj",
                "src/MSTest/MSTest.Analyzers.Package/MSTest.Analyzers.Package.csproj",
                "src/MSTest/MSTest.TestFramework.Extensions/MSTest.TestFramework.Extensions.csproj",
            },
            {excluded["project"] for excluded in target_manifest["excludedProjects"]},
        )

    def test_build_matrix_rejects_excluded_project_with_new_sources(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target = module("example", legacy=True)
            excluded = {
                "project": "src/Package/Package.csproj",
                "reason": "Packaging only",
                "sourceFiles": ["Forwarders.cs"],
            }
            for path in [target["project"], *target["testProjects"], excluded["project"]]:
                project = root / path
                project.parent.mkdir(parents=True, exist_ok=True)
                project.touch()
            package = root / "src" / "Package"
            (package / "Forwarders.cs").touch()
            (package / "obj").mkdir()
            (package / "obj" / "Generated.cs").touch()
            target_manifest = manifest(target) | {
                "knownTargetCount": 2,
                "excludedProjects": [excluded],
            }

            MUTATION_TESTING.build_matrix(target_manifest, root)

            (package / "Feature.cs").touch()
            with self.assertRaisesRegex(ValueError, "onboard the project"):
                MUTATION_TESTING.build_matrix(target_manifest, root)

    def test_load_manifest_validates_runner_and_injected_reference(self) -> None:
        for case, overrides, message in [
            ("runner", {"runsOn": "macos-latest"}, "invalid runsOn"),
            ("flag", {"injectTestReference": "true"}, "invalid injectTestReference"),
            (
                "multiple-hosts",
                {"injectTestReference": True, "testProjects": ["a/A.csproj", "b/B.csproj"]},
                "exactly one test project",
            ),
        ]:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                path = pathlib.Path(directory) / "manifest.json"
                path.write_text(
                    json.dumps(manifest(module("one", legacy=True) | overrides)),
                    encoding="utf-8",
                )
                with self.assertRaisesRegex(ValueError, message):
                    MUTATION_TESTING.load_manifest(path)

    def test_build_matrix_emits_runner_and_injected_reference(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            injected = module("injected", legacy=True) | {
                "runsOn": "windows-latest",
                "injectTestReference": True,
            }
            plain = module("plain")
            for target in [injected, plain]:
                for path in [target["project"], *target["testProjects"]]:
                    project = root / path
                    project.parent.mkdir(parents=True, exist_ok=True)
                    project.touch()

            shards = {
                shard["id"]: shard
                for shard in MUTATION_TESTING.build_matrix(manifest(injected, plain), root)["include"]
            }

            self.assertEqual(
                ("windows-latest", pathlib.Path(injected["testProjects"][0]).stem, injected["project"]),
                tuple(shards["injected"][key] for key in ("runsOn", "testReferenceHost", "testReferenceProject")),
            )
            self.assertEqual(
                ("ubuntu-latest", "", ""),
                tuple(shards["plain"][key] for key in ("runsOn", "testReferenceHost", "testReferenceProject")),
            )

    def test_declared_target_frameworks_handles_project_layouts(self) -> None:
        for case, xml, expected in [
            (
                "multi-target",
                "<Project><PropertyGroup><TargetFrameworks>net8.0;net9.0</TargetFrameworks></PropertyGroup></Project>",
                {"net8.0", "net9.0"},
            ),
            (
                "later-conditioned-group",
                """<Project>
                  <PropertyGroup><TargetFrameworks>net8.0</TargetFrameworks></PropertyGroup>
                  <PropertyGroup Condition="'$(OS)' == 'Windows_NT'">
                    <TargetFrameworks>net9.0</TargetFrameworks>
                  </PropertyGroup>
                </Project>""",
                {"net8.0", "net9.0"},
            ),
            (
                "nested-conditioned-group",
                """<Project><Choose><When Condition="'$(OS)' != 'Windows_NT'">
                  <PropertyGroup><TargetFrameworks>net8.0;net9.0</TargetFrameworks></PropertyGroup>
                </When></Choose></Project>""",
                {"net8.0", "net9.0"},
            ),
            (
                "single-target",
                "<Project><PropertyGroup><TargetFramework>net9.0</TargetFramework></PropertyGroup></Project>",
                {"net9.0"},
            ),
            (
                "formatted-declaration",
                "<Project><PropertyGroup><TargetFrameworks> net8.0 ; net9.0 ; </TargetFrameworks></PropertyGroup></Project>",
                {"net8.0", "net9.0"},
            ),
            (
                "empty-declaration",
                "<Project><PropertyGroup><TargetFrameworks /></PropertyGroup></Project>",
                set(),
            ),
            (
                "missing-declaration",
                "<Project><PropertyGroup /></Project>",
                set(),
            ),
        ]:
            with self.subTest(case=case):
                self.assertEqual(expected, declared_target_frameworks(ET.fromstring(xml)))

    def test_declared_target_frameworks_expands_shared_properties(self) -> None:
        for case, declaration, shared_frameworks, expected in [
            (
                "shared-only",
                "<TargetFrameworks>$(SupportedNetFrameworks)</TargetFrameworks>",
                "net8.0;net9.0;net10.0;net11.0",
                {"net8.0", "net9.0", "net10.0", "net11.0"},
            ),
            (
                "mixed-literal-shared",
                "<TargetFrameworks> net472 ; $(SupportedNetFrameworks) ; net9.0 ; </TargetFrameworks>",
                " net8.0 ; net9.0 ; ",
                {"net472", "net8.0", "net9.0"},
            ),
            (
                "unused-property",
                "<TargetFramework>net8.0</TargetFramework>",
                "net9.0",
                {"net8.0"},
            ),
            (
                "empty-shared-property",
                "<TargetFrameworks>net472;$(SupportedNetFrameworks)</TargetFrameworks>",
                "",
                {"net472"},
            ),
        ]:
            with self.subTest(case=case):
                project = ET.fromstring(
                    f"<Project><PropertyGroup>{declaration}</PropertyGroup></Project>"
                )
                self.assertEqual(
                    expected,
                    declared_target_frameworks(
                        project, {"SupportedNetFrameworks": shared_frameworks}
                    ),
                )

    def test_declared_target_frameworks_rejects_unknown_properties(self) -> None:
        project = ET.fromstring(
            "<Project><PropertyGroup>"
            "<TargetFrameworks>$(SupportedNetFrameworks)</TargetFrameworks>"
            "</PropertyGroup></Project>"
        )
        for case, properties in [
            ("no-properties", None),
            ("unrelated-properties", {"OtherFrameworks": "net9.0"}),
        ]:
            with self.subTest(case=case):
                with self.assertRaisesRegex(
                    ValueError, "Unknown target-framework property: SupportedNetFrameworks"
                ):
                    declared_target_frameworks(project, properties)

    def test_repository_targets_only_supported_net_frameworks(self) -> None:
        project = ET.parse(REPOSITORY_ROOT / "Directory.Build.props").getroot()
        frameworks = project.findtext("PropertyGroup/SupportedNetFrameworks")
        self.assertEqual("net10.0;net11.0", frameworks)

    def test_repository_installs_only_supported_net_runtimes(self) -> None:
        global_json = json.loads(
            (REPOSITORY_ROOT / "global.json").read_text(encoding="utf-8")
        )
        for runtime, versions in global_json["tools"]["runtimes"].items():
            with self.subTest(runtime=runtime):
                self.assertEqual(
                    {"10", "11"}, {version.split(".")[0] for version in versions}
                )

    def test_repository_platform_core_uses_net10_direct_reference_tests(self) -> None:
        target_manifest = MUTATION_TESTING.load_manifest(
            REPOSITORY_ROOT / "eng" / "mutation-testing" / "modules.json"
        )
        matrix = MUTATION_TESTING.build_matrix(target_manifest, REPOSITORY_ROOT)
        core = next(
            target for target in matrix["include"]
            if target.get("moduleId") == "platform-core"
        )
        direct_test_project = (
            "test/UnitTests/MSTest.SelfRealExamples.UnitTests/"
            "MSTest.SelfRealExamples.UnitTests.csproj"
        )

        self.assertEqual("net10.0", core.get("targetFramework"))
        self.assertIn(direct_test_project, core["testProjects"])
        project = ET.parse(REPOSITORY_ROOT / direct_test_project).getroot()
        shared_props = ET.parse(REPOSITORY_ROOT / "Directory.Build.props").getroot()
        shared_frameworks = shared_props.findtext("PropertyGroup/SupportedNetFrameworks")
        if shared_frameworks is None:
            self.fail("Root Directory.Build.props must declare SupportedNetFrameworks")
        self.assertIn(
            core["targetFramework"],
            declared_target_frameworks(
                project, {"SupportedNetFrameworks": shared_frameworks}
            ),
        )
        self.assertIn(
            "$(RepoRoot)" + core["project"].replace("/", "\\"),
            [
                reference.get("Include")
                for reference in project.findall("ItemGroup/ProjectReference")
            ],
        )

    def test_workflow_uses_module_target_framework(self) -> None:
        workflow = (
            REPOSITORY_ROOT / ".github" / "workflows" / "mutation-testing.yml"
        ).read_text(encoding="utf-8")
        framework_options = [
            line.strip()
            for line in workflow.splitlines()
            if line.strip().startswith("--target-framework")
        ]

        self.assertEqual(
            ['--target-framework "$MutationTestingTargetFramework" \\'],
            framework_options,
        )
        self.assertIn(
            "MutationTestingTargetFramework: ${{ matrix.targetFramework }}",
            workflow,
        )

    def test_scheduled_reruns_use_original_utc_day_for_planning_and_improver(self) -> None:
        target_manifest = MUTATION_TESTING.load_manifest(
            REPOSITORY_ROOT / "eng" / "mutation-testing" / "modules.json"
        )
        for created_at, rerun_at, expected_day, expected_legacy in [
            ("2026-11-28T05:00:00Z", "2026-11-29T05:00:00Z", "saturday", False),
            ("2026-11-29T05:00:00Z", "2026-11-30T05:00:00Z", "sunday", True),
        ]:
            run = {
                "display_title": "Mutation testing (scheduled)",
                "created_at": created_at,
                "run_started_at": rerun_at,
            }
            with self.subTest(created_at=created_at, rerun_at=rerun_at):
                selected_day = MUTATION_TESTING.scheduled_run_day(run)
                selected_modules = {
                    shard.get("moduleId", shard["id"])
                    for shard in MUTATION_TESTING.build_matrix(
                        target_manifest, REPOSITORY_ROOT, selected_day
                    )["include"]
                }

                self.assertEqual(expected_day, selected_day)
                self.assertEqual(
                    expected_legacy, MUTATION_TESTING.includes_legacy_module(run)
                )
                self.assertEqual(expected_legacy, "server-mode-client" in selected_modules)

    def test_scheduled_workflow_plans_from_original_run_creation_time(self) -> None:
        workflow = (
            REPOSITORY_ROOT / ".github" / "workflows" / "mutation-testing.yml"
        ).read_text(encoding="utf-8")
        plan_job = workflow.split("  plan:\n", 1)[1].split("\n  stryker:", 1)[0]
        matrix_step = workflow.split("      - name: Create module matrix\n", 1)[1].split(
            "\n  stryker:", 1
        )[0]

        self.assertIn(
            "permissions:\n      actions: read\n      contents: read",
            plan_job,
        )
        self.assertIn("GH_TOKEN: ${{ github.token }}", matrix_step)
        self.assertIn(
            'gh api "repos/$GITHUB_REPOSITORY/actions/runs/$GITHUB_RUN_ID" --jq .created_at',
            matrix_step,
        )
        self.assertIn(
            'scheduled-day --created-at "$created_at"',
            matrix_step,
        )
        self.assertNotIn("date -u +%A", matrix_step)

    def test_workflow_bounds_native_memory_retention_while_mutating(self) -> None:
        workflow = (
            REPOSITORY_ROOT / ".github" / "workflows" / "mutation-testing.yml"
        ).read_text(encoding="utf-8")
        mutate_step = workflow.split("      - name: Run mutation tests\n", 1)[1].split(
            "\n      - name: ", 1
        )[0]

        self.assertIn("\n          MALLOC_MMAP_THRESHOLD_: 131072\n", mutate_step)
        self.assertLess(
            mutate_step.index("MALLOC_MMAP_THRESHOLD_"),
            mutate_step.index("dotnet-stryker"),
        )

    def test_mutation_build_uses_module_target_framework(self) -> None:
        project = ET.parse(REPOSITORY_ROOT / "test" / "Directory.Build.targets").getroot()
        framework = next(
            property
            for property in project.findall("PropertyGroup/TargetFrameworks")
            if property.get("Condition") == "'$(MutationTesting)' == 'true'"
        )

        self.assertEqual("$(MutationTestingTargetFramework)", framework.text)
        default = project.find("PropertyGroup/MutationTestingTargetFramework")
        self.assertIsNotNone(default)
        self.assertEqual("net10.0", default.text)
        self.assertEqual(
            "'$(MutationTesting)' == 'true' AND '$(MutationTestingTargetFramework)' == ''",
            default.get("Condition"),
        )

    def test_mutation_build_retains_mstest_analyzers_from_source(self) -> None:
        project = ET.parse(REPOSITORY_ROOT / "test" / "Directory.Build.targets").getroot()
        analyzer_project = (
            "$(RepoRoot)src\\MSTest\\MSTest.Analyzers\\MSTest.Analyzers.csproj"
        )
        references = [
            reference.attrib
            for group in project.findall("ItemGroup")
            if group.get("Condition") == "'$(_AddMSTestSourceReferenceForMutation)' == 'true'"
            for reference in group.findall("ProjectReference")
            if reference.get("Include") == analyzer_project
        ]

        self.assertEqual(
            [{
                "Include": analyzer_project,
                "IsTestInfrastructure": "true",
                "PrivateAssets": "all",
                "ReferenceOutputAssembly": "false",
                "OutputItemType": "Analyzer",
            }],
            references,
        )

    def test_mutation_build_delay_signs_platform_core(self) -> None:
        project = ET.parse(REPOSITORY_ROOT / "Directory.Build.targets").getroot()
        condition = (
            "'$(MutationTesting)' == 'true' and "
            "'$(MSBuildProjectName)' == 'Microsoft.Testing.Platform'"
        )
        signing_options = {
            property.tag: property.text
            for group in project.findall("PropertyGroup")
            if group.get("Condition") == condition
            for property in group
            if property.tag in ("PublicSign", "DelaySign")
        }

        self.assertEqual(
            {"PublicSign": "false", "DelaySign": "true"},
            signing_options,
        )

    def test_build_matrix_rejects_unconfigured_source_projects(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target = module("configured", legacy=True)
            for path in [target["project"], *target["testProjects"]]:
                project = root / path
                project.parent.mkdir(parents=True, exist_ok=True)
                project.touch()
            unconfigured = root / "src" / "unconfigured" / "unconfigured.csproj"
            unconfigured.parent.mkdir(parents=True, exist_ok=True)
            unconfigured.touch()

            with self.assertRaisesRegex(
                ValueError, "unconfigured src projects: src/unconfigured/unconfigured.csproj"
            ):
                MUTATION_TESTING.build_matrix(manifest(target), root)

    def test_build_matrix_rejects_unknown_source_projects(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target = module("unknown", legacy=True)
            for path in target["testProjects"]:
                project = root / path
                project.parent.mkdir(parents=True, exist_ok=True)
                project.touch()

            with self.assertRaises(ValueError) as error:
                MUTATION_TESTING.build_matrix(manifest(target), root)

            self.assertEqual(
                "Mutation manifest project inventory mismatch "
                "(projects not found under src: src/unknown/unknown.csproj)",
                str(error.exception),
            )

    def test_build_matrix_rejects_duplicate_source_projects(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target = module("configured", legacy=True)
            duplicate = module("duplicate") | {"project": target["project"]}
            for path in [
                target["project"],
                *target["testProjects"],
                *duplicate["testProjects"],
            ]:
                project = root / path
                project.parent.mkdir(parents=True, exist_ok=True)
                project.touch()

            with self.assertRaises(ValueError) as error:
                MUTATION_TESTING.build_matrix(manifest(target, duplicate), root)

            self.assertEqual(
                "Mutation manifest project inventory mismatch "
                "(duplicate manifest projects: src/configured/configured.csproj)",
                str(error.exception),
            )

    def test_build_matrix_reports_multiple_duplicate_projects_in_order(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            zulu = module("zulu", legacy=True)
            alpha = module("alpha")
            targets = [
                zulu,
                module("zulu-duplicate") | {"project": zulu["project"]},
                alpha,
                module("alpha-duplicate") | {"project": alpha["project"]},
                module("alpha-third") | {"project": alpha["project"]},
                module("unique"),
            ]
            for target in targets:
                for path in [target["project"], *target["testProjects"]]:
                    project = root / path
                    project.parent.mkdir(parents=True, exist_ok=True)
                    project.touch()

            with self.assertRaises(ValueError) as error:
                MUTATION_TESTING.build_matrix(manifest(*targets), root)

            self.assertEqual(
                "Mutation manifest project inventory mismatch "
                "(duplicate manifest projects: src/alpha/alpha.csproj, src/zulu/zulu.csproj)",
                str(error.exception),
            )

    def test_build_matrix_rejects_stale_known_target_count(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target = module("configured", legacy=True)
            for path in [target["project"], *target["testProjects"]]:
                project = root / path
                project.parent.mkdir(parents=True, exist_ok=True)
                project.touch()

            with self.assertRaisesRegex(ValueError, "knownTargetCount must match"):
                MUTATION_TESTING.build_matrix(
                    manifest(target) | {"knownTargetCount": 2},
                    root,
                )

    def test_load_manifest_validates_explicit_exclusions(self) -> None:
        target = module("one", legacy=True)
        for exclusions, count, message in [
            ([{"project": "excluded.csproj", "reason": ""}], 2, "project and reason"),
            ([{"project": "excluded.csproj", "reason": "Unsupported"}], 2, "sourceFiles"),
            ([{"project": target["project"], "reason": "Unsupported", "sourceFiles": []}], 2, "both configured"),
            ([{"project": "excluded.csproj", "reason": "Unsupported", "sourceFiles": []}], 1, "every module and exclusion"),
            ([{"project": "excluded.csproj", "reason": "Unsupported", "sourceFiles": []}] * 2, 3, "Duplicate excluded"),
        ]:
            with self.subTest(message=message), tempfile.TemporaryDirectory() as directory:
                data = manifest(target) | {
                    "excludedProjects": exclusions,
                    "knownTargetCount": count,
                }
                path = pathlib.Path(directory) / "manifest.json"
                path.write_text(json.dumps(data), encoding="utf-8")
                with self.assertRaisesRegex(ValueError, message):
                    MUTATION_TESTING.load_manifest(path)

    def test_load_manifest_rejects_invalid_target_framework(self) -> None:
        for case, framework in [
            ("null", None),
            ("empty", ""),
            ("whitespace", " "),
            ("leading-whitespace", " net9.0"),
            ("trailing-whitespace", "net9.0 "),
            ("number", 9),
            ("boolean", True),
            ("list", ["net9.0"]),
        ]:
            with self.subTest(case=case), tempfile.TemporaryDirectory() as directory:
                target = module("one", legacy=True) | {"targetFramework": framework}
                path = pathlib.Path(directory) / "manifest.json"
                path.write_text(json.dumps(manifest(target)), encoding="utf-8")

                with self.assertRaisesRegex(ValueError, "invalid targetFramework"):
                    MUTATION_TESTING.load_manifest(path)

    def test_load_manifest_requires_one_legacy_module(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            path = pathlib.Path(directory) / "manifest.json"
            path.write_text(
                json.dumps(manifest(module("one"), module("two"))),
                encoding="utf-8",
            )

            with self.assertRaisesRegex(ValueError, "Exactly one"):
                MUTATION_TESTING.load_manifest(path)

    def test_build_matrix_validates_and_returns_enabled_modules(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            enabled = module("enabled", legacy=True)
            disabled = module("disabled")
            disabled["enabled"] = False
            for path in [
                enabled["project"],
                *enabled["testProjects"],
                disabled["project"],
                *disabled["testProjects"],
            ]:
                project = root / path
                project.parent.mkdir(parents=True, exist_ok=True)
                project.touch()

            matrix = MUTATION_TESTING.build_matrix(
                manifest(enabled, disabled),
                root,
            )

            self.assertEqual(
                [
                    enabled | {
                        "targetFramework": "net10.0",
                        "runsOn": "ubuntu-latest",
                        "testReferenceHost": "",
                        "testReferenceProject": "",
                    }
                ],
                matrix["include"],
            )
            self.assertNotIn("targetFramework", enabled)

    def test_build_matrix_uses_module_target_framework(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target = module("example", legacy=True) | {"targetFramework": "net9.0"}
            for path in [target["project"], *target["testProjects"]]:
                project = root / path
                project.parent.mkdir(parents=True, exist_ok=True)
                project.touch()
            path = root / "manifest.json"
            path.write_text(json.dumps(manifest(target)), encoding="utf-8")

            matrix = MUTATION_TESTING.build_matrix(
                MUTATION_TESTING.load_manifest(path),
                root,
            )

            self.assertEqual(["net9.0"], [shard["targetFramework"] for shard in matrix["include"]])

    def test_write_solution_contains_source_and_test_projects(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            output = pathlib.Path(directory) / "MutationTesting.generated.slnx"
            target = module("example", legacy=True)

            MUTATION_TESTING.write_solution(target, output)

            self.assertEqual(
                [
                    "<Solution>",
                    '  <Project Path="src/example/example.csproj" />',
                    '  <Project Path="test/example.Tests/example.Tests.csproj" />',
                    "</Solution>",
                ],
                output.read_text(encoding="utf-8").splitlines(),
            )

    def test_record_module_computes_stryker_score(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            artifact_dir = pathlib.Path(directory)
            write_mutation_report(
                artifact_dir / "reports" / "mutation-report.json",
                ["Killed", "Timeout", "Survived", "NoCoverage", "CompileError"],
            )

            result = MUTATION_TESTING.record_module(
                manifest(module("example", legacy=True)),
                "example",
                artifact_dir,
                "abc123",
                0,
                42,
            )

            self.assertEqual("success", result["status"])
            self.assertAlmostEqual(50.0, result["mutationScore"])
            self.assertEqual(1, result["counts"]["CompileError"])
            self.assertTrue((artifact_dir / "module-result.json").is_file())

    def test_record_module_retains_pre_stryker_failure_diagnostics(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            artifact_dir = root / "artifacts" / "example"
            target_manifest = manifest(module("example", legacy=True))
            reason = "Mutation execution did not complete (build: failure)."
            result = MUTATION_TESTING.record_module(
                target_manifest, "example", artifact_dir, "abc123", 1, 0, reason
            )
            report = MUTATION_TESTING.aggregate_results(
                target_manifest, root / "artifacts", root / "full", "abc123"
            )

            self.assertEqual("failed", result["status"])
            self.assertEqual(reason, result["error"])
            self.assertIsNone(result["reportPath"])
            self.assertFalse(report["complete"])
            self.assertEqual(0, report["successfulModules"])
            self.assertIsNone(report["mutationScore"])
            self.assertIn(reason, report["problems"][0])
            self.assertIn(reason, (artifact_dir / "module-summary.md").read_text())

    def test_aggregate_results_sums_counts_and_copies_reports(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            artifacts = root / "artifacts"
            first_dir = artifacts / "mutation-testing-module-first"
            second_dir = artifacts / "mutation-testing-module-second"
            target_manifest = manifest(
                module("first", legacy=True),
                module("second"),
            )
            write_mutation_report(
                first_dir / "reports" / "mutation-report.json",
                ["Killed", "Survived"],
            )
            write_mutation_report(
                second_dir / "reports" / "mutation-report.json",
                ["Killed", "Timeout", "NoCoverage"],
            )
            MUTATION_TESTING.record_module(
                target_manifest, "first", first_dir, "abc123", 0, 10
            )
            MUTATION_TESTING.record_module(
                target_manifest, "second", second_dir, "abc123", 0, 20
            )

            output = root / "full"
            report = MUTATION_TESTING.aggregate_results(
                target_manifest,
                artifacts,
                output,
                "abc123",
            )

            self.assertTrue(report["complete"])
            self.assertEqual(2, report["totals"]["Killed"])
            self.assertEqual(1, report["totals"]["Timeout"])
            self.assertAlmostEqual(60.0, report["mutationScore"])
            self.assertTrue(
                (
                    output
                    / "modules"
                    / "first"
                    / "reports"
                    / "mutation-report.json"
                ).is_file()
            )

    def test_aggregate_results_marks_missing_module_as_partial(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            target_manifest = manifest(
                module("first", legacy=True),
                module("second"),
            )
            first_dir = root / "artifacts" / "mutation-testing-module-first"
            write_mutation_report(
                first_dir / "reports" / "mutation-report.json",
                ["Killed"],
            )
            MUTATION_TESTING.record_module(
                target_manifest, "first", first_dir, "abc123", 0, 10
            )

            report = MUTATION_TESTING.aggregate_results(
                target_manifest,
                root / "artifacts",
                root / "full",
                "abc123",
            )

            self.assertFalse(report["complete"])
            self.assertEqual(1, report["successfulModules"])
            self.assertIn("second", report["problems"][0])

    def test_aggregate_results_reports_excluded_targets(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            exclusions = [{"project": "src/Windows.csproj", "reason": "Windows only"}]
            target_manifest = manifest(module("example", legacy=True)) | {
                "knownTargetCount": 2,
                "excludedProjects": exclusions,
            }
            report = MUTATION_TESTING.aggregate_results(
                target_manifest, root / "artifacts", root / "full", "abc123"
            )
            self.assertEqual(exclusions, report["excludedProjects"])
            self.assertEqual(2, report["knownTargetCount"])
            self.assertIn("`src/Windows.csproj`: Windows only", (root / "full" / "summary.md").read_text())
            self.assertIn("<code>src/Windows.csproj</code>: Windows only", (root / "full" / "index.html").read_text())

    def test_aggregate_results_excludes_commit_mismatch_from_totals(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            artifacts = root / "artifacts"
            matching_dir = artifacts / "mutation-testing-module-matching"
            mismatched_dir = artifacts / "mutation-testing-module-mismatched"
            target_manifest = manifest(
                module("matching", legacy=True),
                module("mismatched"),
            )
            write_mutation_report(
                matching_dir / "reports" / "mutation-report.json",
                ["Killed"],
            )
            write_mutation_report(
                mismatched_dir / "reports" / "mutation-report.json",
                ["Survived"],
            )
            MUTATION_TESTING.record_module(
                target_manifest, "matching", matching_dir, "abc123", 0, 10
            )
            MUTATION_TESTING.record_module(
                target_manifest, "mismatched", mismatched_dir, "different", 0, 20
            )

            report = MUTATION_TESTING.aggregate_results(
                target_manifest,
                artifacts,
                root / "full",
                "abc123",
            )

            self.assertFalse(report["complete"])
            self.assertEqual(1, report["successfulModules"])
            self.assertEqual(1, report["totals"]["Killed"])
            self.assertEqual(0, report["totals"]["Survived"])
            mismatched = next(
                module_result
                for module_result in report["modules"]
                if module_result["id"] == "mismatched"
            )
            self.assertEqual("commit-mismatch", mismatched["status"])
            self.assertIn("different", report["problems"][0])
            self.assertIn("abc123", report["problems"][0])

    def prepare_input(
        self, root: pathlib.Path, *, manual: bool = False,
        conclusion: str = "success", expired: bool = False,
        missing: bool = False, metadata: dict | list | None = None,
        corrupt: bool = False, download_error: Exception | None = None,
        run_changes: dict | None = None,
        manual_runs: list[dict] | None = None,
    ) -> tuple[dict, object, object]:
        run = {
            "id": 42,
            "run_attempt": 2,
            "path": ".github/workflows/mutation-testing.yml",
            "repository": {"full_name": "microsoft/testfx"},
            "head_repository": {"full_name": "microsoft/testfx"},
            "head_branch": "main",
            "head_sha": "a" * 40,
            "status": "completed",
            "conclusion": conclusion,
        } | (run_changes or {})
        inventory = {
            "total_count": 0 if missing else 1,
            "artifacts": [] if missing else [
                {"id": 99, "name": "mutation-testing-report", "expired": expired}
            ],
        }
        responses = (
            (manual_runs if manual_runs is not None else [{"databaseId": 42}]), run, inventory
        ) if manual else (run, inventory)
        def download(arguments: list[str], **kwargs) -> None:
            if download_error:
                raise download_error
            artifact_dir = pathlib.Path(arguments[-1])
            report_path = artifact_dir / "reports" / "mutation-report.json"
            write_mutation_report(report_path, ["Killed", "Survived"])
            if corrupt:
                report_path.write_text("\ufffdnot a ZIP or JSON", encoding="utf-8")
            if metadata is not None:
                (artifact_dir / "module-result.json").write_text(json.dumps(metadata))

        with patch.object(MUTATION_TESTING, "gh_json", side_effect=responses) as lookup:
            with patch.object(MUTATION_TESTING.subprocess, "run", side_effect=download) as transfer:
                prepared = MUTATION_TESTING.prepare_improver_input(
                    "microsoft/testfx",
                    "workflow_dispatch" if manual else "workflow_run",
                    {} if manual else {"workflow_run": {"id": 42}},
                    root / "input",
                )
        self.assertEqual(prepared, json.loads((root / "input" / "input.json").read_text()))
        return prepared, lookup, transfer

    def test_prepare_improver_stages_legacy_report_for_exact_run(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            prepared, lookup, transfer = self.prepare_input(root)
            self.assertEqual("available", prepared["artifactStatus"])
            self.assertEqual((42, 2, "a" * 40, 99), (
                prepared["runId"], prepared["runAttempt"], prepared["sourceCommit"], prepared["artifactId"]
            ))
            self.assertEqual("stryker-report/reports/mutation-report.json", prepared["reportPath"])
            self.assertEqual([
                call("api", "repos/microsoft/testfx/actions/runs/42"),
                call("api", "repos/microsoft/testfx/actions/runs/42/artifacts?per_page=100"),
            ], lookup.call_args_list)
            self.assertEqual([
                "gh", "run", "download", "42", "--repo", "microsoft/testfx",
                "--name", "mutation-testing-report", "--dir", str(root / "input" / "stryker-report"),
            ], transfer.call_args.args[0])

    def test_prepare_improver_resolves_manual_run_on_main(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            prepared, lookup, _ = self.prepare_input(pathlib.Path(directory), manual=True)
            self.assertEqual("available", prepared["artifactStatus"])
            self.assertEqual(call(
                "run", "list", "--repo", "microsoft/testfx", "--workflow", "mutation-testing.yml",
                "--branch", "main", "--status", "completed", "--limit", "30",
                "--json", "databaseId,displayTitle,createdAt",
            ), lookup.call_args_list[0])

    def test_prepare_improver_skips_intentionally_unselected_groups(self) -> None:
        for title, created, expected in [
            ("Mutation testing (tuesday)", "2026-12-01T05:00:00Z", "not-scheduled"),
            ("Mutation testing (scheduled)", "2026-12-02T05:00:00Z", "not-scheduled"),
            ("Mutation testing (scheduled)", "2026-11-29T05:00:00Z", "unavailable"),
            ("Mutation testing (sunday)", "2026-12-02T05:00:00Z", "unavailable"),
            ("Mutation testing (all)", "2026-12-02T05:00:00Z", "unavailable"),
        ]:
            with self.subTest(title=title, created=created), tempfile.TemporaryDirectory() as directory:
                prepared, _, transfer = self.prepare_input(
                    pathlib.Path(directory), missing=True, run_changes={
                        "display_title": title, "created_at": created,
                    },
                )
                self.assertEqual(expected, prepared["artifactStatus"])
                self.assertIsNone(prepared["reportPath"])
                if expected == "not-scheduled":
                    self.assertIsNone(prepared["error"])
                else:
                    self.assertEqual("Mutation report artifact is missing or expired", prepared["error"])
                transfer.assert_not_called()

    def test_prepare_improver_manual_selection_finds_latest_servermode_group(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            prepared, lookup, _ = self.prepare_input(
                pathlib.Path(directory), manual=True, manual_runs=[
                    {"databaseId": 44, "displayTitle": "Mutation testing (tuesday)"},
                    {"databaseId": 43, "displayTitle": "Mutation testing (scheduled)",
                     "createdAt": "2026-11-30T05:00:00Z"},
                    {"databaseId": 42, "displayTitle": "Mutation testing (sunday)"},
                    {"databaseId": 41, "displayTitle": "Mutation testing (all)"},
                ],
            )
            self.assertEqual(42, prepared["runId"])
            self.assertEqual("available", prepared["artifactStatus"])
            self.assertEqual(
                call("api", "repos/microsoft/testfx/actions/runs/42"),
                lookup.call_args_list[1],
            )

    def test_prepare_improver_accepts_successful_module_from_failed_aggregate(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            prepared, _, _ = self.prepare_input(
                pathlib.Path(directory), conclusion="failure", metadata={
                    "schemaVersion": 1, "module": {"id": "server-mode-client"},
                    "status": "success", "sourceCommit": "a" * 40,
                },
            )
            self.assertEqual("failure", prepared["conclusion"])
            self.assertEqual("available", prepared["artifactStatus"])

    def test_prepare_improver_rejects_unproven_or_mismatched_module(self) -> None:
        valid = {
            "schemaVersion": 1, "module": {"id": "server-mode-client"},
            "status": "success", "sourceCommit": "a" * 40,
        }
        for metadata in [
            None, [], valid | {"status": "failed"}, valid | {"sourceCommit": "b" * 40},
            valid | {"module": {"id": "other"}}, valid | {"schemaVersion": 2},
        ]:
            with self.subTest(metadata=metadata), tempfile.TemporaryDirectory() as directory:
                prepared, _, _ = self.prepare_input(
                    pathlib.Path(directory), conclusion="failure", metadata=metadata
                )
                self.assertEqual("unavailable", prepared["artifactStatus"])
                self.assertIsNone(prepared["reportPath"])
                self.assertIn("Invalid mutation artifact:", prepared["error"])

    def test_prepare_improver_missing_or_expired_artifact_is_not_downloaded(self) -> None:
        for changes in [{"missing": True}, {"expired": True}]:
            with self.subTest(changes=changes), tempfile.TemporaryDirectory() as directory:
                prepared, _, transfer = self.prepare_input(pathlib.Path(directory), **changes)
                self.assertEqual("unavailable", prepared["artifactStatus"])
                self.assertEqual("Mutation report artifact is missing or expired", prepared["error"])
                transfer.assert_not_called()

    def test_prepare_improver_download_failure_or_corruption_preserves_reporting(self) -> None:
        for changes, expected in [
            ({"download_error": subprocess.CalledProcessError(4, ["gh"])}, "download failed (exit 4)"),
            ({"download_error": subprocess.TimeoutExpired(["gh"], 180)}, "download timed out"),
            ({"corrupt": True}, "Invalid mutation artifact:"),
        ]:
            with self.subTest(changes=changes), tempfile.TemporaryDirectory() as directory:
                prepared, _, _ = self.prepare_input(pathlib.Path(directory), **changes)
                self.assertEqual("unavailable", prepared["artifactStatus"])
                self.assertIsNone(prepared["reportPath"])
                self.assertIn(expected, prepared["error"])
                self.assertEqual(42, prepared["runId"])

    def test_prepare_improver_rejects_wrong_run_identity(self) -> None:
        for changes in [
            {"head_branch": "other"}, {"head_sha": "not a commit"},
            {"head_repository": {"full_name": "other/fork"}},
            {"path": ".github/workflows/other.yml"}, {"status": "in_progress"},
        ]:
            with self.subTest(changes=changes), tempfile.TemporaryDirectory() as directory:
                root = pathlib.Path(directory)
                with self.assertRaisesRegex(ValueError, "Upstream run"):
                    self.prepare_input(root, run_changes=changes)
                self.assertFalse((root / "input").exists())

    def test_prepare_improver_required_lookup_failure_is_not_empty_data(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            with patch.object(MUTATION_TESTING, "gh_json", side_effect=subprocess.CalledProcessError(4, ["gh"])):
                with self.assertRaises(subprocess.CalledProcessError):
                    MUTATION_TESTING.prepare_improver_input(
                        "microsoft/testfx", "workflow_run", {"workflow_run": {"id": 42}}, root / "input"
                    )
            self.assertFalse((root / "input").exists())


def monthly_summary(day: str, commit: str, modules: list[dict]) -> dict:
    return {
        "complete": all(item["status"] == "success" for item in modules),
        "day": day,
        "enabledProjects": 3,
        "enabledShards": 3,
        "expectedModules": len(modules),
        "successfulModules": sum(item["status"] == "success" for item in modules),
        "sourceCommit": commit,
        "mutationScore": None,
        "modules": modules,
    }


def monthly_module(module_id: str, status: str = "success", killed: int = 0, survived: int = 0) -> dict:
    counts = MUTATION_TESTING.empty_counts() | {"Killed": killed, "Survived": survived}
    return {
        "id": module_id,
        "displayName": module_id,
        "status": status,
        "counts": counts,
        "mutationScore": MUTATION_TESTING.mutation_score(counts) if status == "success" else None,
        "reportLink": f"modules/{module_id}/reports/mutation-report.html" if status == "success" else None,
    }


def monthly_run(run_id: int, created_at: str, attempt: int = 1) -> dict:
    return {
        "id": run_id,
        "attempt": attempt,
        "url": f"https://github.com/microsoft/testfx/actions/runs/{run_id}",
        "createdAt": created_at,
    }


def monthly_issue(number: int, month: str, body: str = "") -> dict:
    return {
        "number": number,
        "title": f"[mutation-testing] Monthly Report {month}",
        "body": body,
        "author": {"login": "app/github-actions", "is_bot": True},
    }


def set_task_type_call(issue_id: str):
    return call(
        "api", "graphql", "-f",
        "query=mutation($issue:ID!,$type:ID!){updateIssueIssueType(input:{issueId:$issue,issueTypeId:$type}){issue{number}}}",
        "-F", f"issue={issue_id}", "-F", "type=T_TASK",
    )


MONTHLY_ISSUE_BODY_TEST_LIMIT = 65536


class MonthlyReportTests(unittest.TestCase):
    def test_merge_keeps_latest_result_per_module_and_deduplicates_runs(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            state = MUTATION_TESTING.parse_monthly_state(None, "2026-12")
            state = MUTATION_TESTING.merge_monthly_state(
                state,
                monthly_summary("monday", "a" * 40, [monthly_module("alpha", killed=3, survived=1)]),
                monthly_run(10, "2026-12-07T05:00:00Z"),
                reports,
            )
            state = MUTATION_TESTING.merge_monthly_state(
                state,
                monthly_summary("tuesday", "b" * 40, [monthly_module("beta", killed=1, survived=1)]),
                monthly_run(11, "2026-12-08T05:00:00Z"),
                reports,
            )
            # A rerun of the Monday group fails: the failure is shown, the last measurement is kept.
            state = MUTATION_TESTING.merge_monthly_state(
                state,
                monthly_summary("monday", "c" * 40, [monthly_module("alpha", status="failure")]),
                monthly_run(12, "2026-12-14T05:00:00Z"),
                reports,
            )
            # An older run replayed later must not overwrite newer module data.
            state = MUTATION_TESTING.merge_monthly_state(
                state,
                monthly_summary("tuesday", "d" * 40, [monthly_module("beta", killed=9)]),
                monthly_run(9, "2026-12-01T05:00:00Z"),
                reports,
            )
            self.assertEqual(
                (11, 1), (state["modules"]["beta"]["runId"], state["modules"]["beta"]["counts"]["Killed"])
            )
            # Re-attempt of run 11 replaces its history entry; a stale attempt is ignored.
            state = MUTATION_TESTING.merge_monthly_state(
                state,
                monthly_summary("tuesday", "b" * 40, [monthly_module("beta", killed=2, survived=1)]),
                monthly_run(11, "2026-12-08T05:00:00Z", attempt=2),
                reports,
            )
            state = MUTATION_TESTING.merge_monthly_state(
                state,
                monthly_summary("tuesday", "e" * 40, [monthly_module("beta", killed=50)]),
                monthly_run(11, "2026-12-08T05:00:00Z", attempt=1),
                reports,
            )

        self.assertEqual(
            [(9, 1), (10, 1), (11, 2), (12, 1)],
            [(run["id"], run["attempt"]) for run in state["runs"]],
        )
        alpha = state["modules"]["alpha"]
        self.assertEqual(("failure", 12, 10), (alpha["status"], alpha["runId"], alpha["lastSuccessRunId"]))
        self.assertEqual((3, 1), (alpha["counts"]["Killed"], alpha["counts"]["Survived"]))
        self.assertEqual("a" * 40, alpha["sourceCommit"])
        beta = state["modules"]["beta"]
        self.assertEqual(("success", 11), (beta["status"], beta["runId"]))
        self.assertEqual((2, 1), (beta["counts"]["Killed"], beta["counts"]["Survived"]))
        body = MUTATION_TESTING.render_monthly_report(state, 3)
        self.assertIn(
            "| `alpha` | failure | 75.00% | 3 | 0 | 1 | 0 | "
            "latest failure [run 12, 2026-12-14](https://github.com/microsoft/testfx/actions/runs/12/attempts/1); "
            "retained measurement [run 10, 2026-12-07]"
            "(https://github.com/microsoft/testfx/actions/runs/10/attempts/1) |",
            body,
        )
        self.assertIn(
            "Investigate [`alpha`](https://github.com/microsoft/testfx/actions/runs/12/attempts/1)",
            body,
        )
        self.assertIn(
            "Strengthen tests for [`alpha`](https://github.com/microsoft/testfx/actions/runs/10/attempts/1)",
            body,
        )

    def test_merge_replaces_changed_shard_layout_and_ignores_delayed_old_layout(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            state = MUTATION_TESTING.parse_monthly_state(None, "2026-12")
            old_layout = [f"client-{index}" for index in range(1, 5)]
            new_layout = old_layout[:2]
            for run_id, shards, modules in (
                (10, old_layout, [
                    *[monthly_module(shard, killed=10) for shard in old_layout],
                    monthly_module("alpha", killed=7),
                ]),
                (12, new_layout, [
                    monthly_module("client-1", killed=1),
                    monthly_module("client-2", status="failure"),
                ]),
                (11, old_layout, [monthly_module(shard, killed=100) for shard in old_layout]),
            ):
                summary = monthly_summary("all", "a" * 40, modules) | {
                    "enabledShards": len(shards) + 1,
                    "shardLayouts": {"client": shards, "alpha": ["alpha"]},
                }
                state = MUTATION_TESTING.merge_monthly_state(
                    state, summary, monthly_run(run_id, f"2026-12-{run_id}T05:00:00Z"), reports
                )
                body = MUTATION_TESTING.render_monthly_report(state, summary["enabledShards"])
                state = MUTATION_TESTING.parse_monthly_state(body, "2026-12")

        self.assertEqual(["alpha", "client-1", "client-2"], sorted(state["modules"]))
        self.assertEqual([10, 11, 12], [run["id"] for run in state["runs"]])
        self.assertEqual(
            "- Shards measured this month: **2 / 3**\n"
            "- Combined mutation score: **100.00%** (Killed 8, Timeout 0, Survived 0, NoCoverage 0)",
            body.split("### Summary\n\n", 1)[1].split("\n- Runs recorded:", 1)[0],
        )
        self.assertEqual(
            "| `client-2` | failure | n/a | - | - | - | - | "
            "latest failure [run 12, 2026-12-12](https://github.com/microsoft/testfx/actions/runs/12/attempts/1) |",
            next(line for line in body.splitlines() if line.startswith("| `client-2` |")),
        )

    def test_failed_rerun_links_retained_measurement_to_successful_attempt(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            state = MUTATION_TESTING.parse_monthly_state(None, "2026-12")
            for attempt, result in (
                (1, monthly_module("alpha", killed=3, survived=1)),
                (2, monthly_module("alpha", status="failure")),
            ):
                state = MUTATION_TESTING.merge_monthly_state(
                    state,
                    monthly_summary("monday", "a" * 40, [result]),
                    monthly_run(10, "2026-12-07T05:00:00Z", attempt=attempt),
                    reports,
                )
                state = MUTATION_TESTING.parse_monthly_state(
                    MUTATION_TESTING.render_monthly_report(state, 3), "2026-12"
                )

        self.assertEqual([(10, 2)], [(run["id"], run["attempt"]) for run in state["runs"]])
        body = MUTATION_TESTING.render_monthly_report(state, 3)
        self.assertEqual(
            "| `alpha` | failure | 75.00% | 3 | 0 | 1 | 0 | "
            "latest failure [run 10, 2026-12-07](https://github.com/microsoft/testfx/actions/runs/10/attempts/2); "
            "retained measurement [run 10, 2026-12-07](https://github.com/microsoft/testfx/actions/runs/10/attempts/1) |",
            next(line for line in body.splitlines() if line.startswith("| `alpha` |")),
        )
        self.assertIn(
            "- [ ] Strengthen tests for [`alpha`](https://github.com/microsoft/testfx/actions/runs/10/attempts/1) (score 75.00%).",
            body.splitlines(),
        )

    def test_publication_retry_uses_downloaded_aggregate_attempt(self) -> None:
        run_url = "https://github.com/microsoft/testfx/actions/runs/10"
        type_result = {
            "data": {"repository": {"issue": {"id": "I_7"}, "issueTypes": {
                "nodes": [{"id": "T_TASK", "name": "Task"}],
            }}},
        }
        for aggregate_attempt, label, link in (
            (1, "10#1", f"{run_url}/attempts/1"),
            (None, "10", run_url),
        ):
            with self.subTest(aggregate_attempt=aggregate_attempt), tempfile.TemporaryDirectory() as directory:
                root = pathlib.Path(directory)
                target_manifest = manifest(module("alpha", legacy=True))
                manifest_file = root / "modules.json"
                manifest_file.write_text(json.dumps(target_manifest), encoding="utf-8")
                artifacts = root / "artifacts"
                artifact = artifacts / "alpha"
                write_mutation_report(artifact / "reports" / "mutation-report.json", ["Killed"])
                MUTATION_TESTING.record_module(target_manifest, "alpha", artifact, "sha", 0, 5)
                reports = root / "full"
                aggregate_args = [
                    str(SCRIPT_PATH), "aggregate", "--manifest", str(manifest_file),
                    "--artifacts-dir", str(artifacts), "--output-dir", str(reports),
                    "--source-commit", "sha",
                ]
                if aggregate_attempt is not None:
                    aggregate_args += ["--run-attempt", str(aggregate_attempt)]
                with patch("sys.argv", aggregate_args):
                    self.assertEqual(0, MUTATION_TESTING.main())

                body_file = root / "body.md"
                with patch("sys.argv", [
                    str(SCRIPT_PATH), "monthly-report", "--repository", "microsoft/testfx",
                    "--reports-dir", str(reports), "--run-id", "10", "--run-url", run_url,
                    "--created-at", "2026-12-07T05:00:00Z", "--body-file", str(body_file),
                ]), patch.dict("os.environ", {"GITHUB_RUN_ATTEMPT": "2"}), \
                        patch.object(MUTATION_TESTING, "gh_json", side_effect=[[], [], type_result]), \
                        patch.object(MUTATION_TESTING, "gh_run", side_effect=[
                            "https://github.com/microsoft/testfx/issues/7\n", "",
                        ]):
                    self.assertEqual(0, MUTATION_TESTING.main())

                body = body_file.read_text(encoding="utf-8")
                state = MUTATION_TESTING.parse_monthly_state(body, "2026-12")
                self.assertEqual(
                    [(10, aggregate_attempt)], [(run["id"], run["attempt"]) for run in state["runs"]]
                )
                self.assertEqual(
                    [
                        f"- [ ] Strengthen tests for [`alpha`]({link}) (score 100.00%).",
                        "| `alpha` | success | 100.00% | 1 | 0 | 0 | 0 | "
                        f"[run 10, 2026-12-07]({link}) |",
                        f"| 2026-12-07 | all | [{label}]({link}) | 1 / 1 | 100.00% | `sha` |",
                    ],
                    [line for line in body.splitlines() if line.startswith(
                        ("- [ ] Strengthen tests for ", "| `alpha` |", "| 2026-12-07 |")
                    )],
                )

    def test_render_monthly_report_and_round_trip_state(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            report = reports / "modules" / "alpha" / "reports" / "mutation-report.json"
            report.parent.mkdir(parents=True)
            report.write_text(
                json.dumps(
                    {
                        "projectRoot": "/home/runner/work/testfx/testfx/src/Alpha",
                        "files": {
                            "B.cs": {
                                "mutants": [{"status": "Survived"}, {"status": "Killed"}]
                            },
                            "/home/runner/work/testfx/testfx/src/Shared/A.cs": {
                                "mutants": [{"status": "Survived"}, {"status": "NoCoverage"}]
                            },
                            "C.cs": {
                                "mutants": [{"status": "Killed"}]
                            },
                        },
                    }
                ),
                encoding="utf-8",
            )
            state = MUTATION_TESTING.merge_monthly_state(
                MUTATION_TESTING.parse_monthly_state(None, "2026-12"),
                monthly_summary(
                    "monday",
                    "abcdef1234" + "0" * 30,
                    [monthly_module("alpha", killed=3, survived=1), monthly_module("beta", status="missing")],
                ),
                monthly_run(10, "2026-12-07T05:00:00Z"),
                reports,
            )

        body = MUTATION_TESTING.render_monthly_report(state, 3)
        visible, marker = body.rsplit("\n\n", 1)
        self.assertEqual(
            """Deterministic monthly roll-up of the rotating [Mutation testing](https://github.com/microsoft/testfx/actions/workflows/mutation-testing.yml) runs for 2026-12. Each module keeps its most recent result this month; earlier daily runs are listed in the run history. Download the `mutation-testing-full-report` artifact of a run for the HTML reports.

### Summary

- Shards measured this month: **1 / 3**
- Combined mutation score: **75.00%** (Killed 3, Timeout 0, Survived 1, NoCoverage 0)
- Runs recorded: **1**

### Suggested Actions

- [ ] Investigate [`beta`](https://github.com/microsoft/testfx/actions/runs/10/attempts/1): latest run ended with `missing`.
- [ ] Strengthen tests for [`alpha`](https://github.com/microsoft/testfx/actions/runs/10/attempts/1) (score 75.00%).

### Module Scores

| Module | Status | Score | Killed | Timeout | Survived | NoCoverage | Latest Run / Measurement |
| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |
| `alpha` | success | 75.00% | 3 | 0 | 1 | 0 | [run 10, 2026-12-07](https://github.com/microsoft/testfx/actions/runs/10/attempts/1) |
| `beta` | missing | n/a | - | - | - | - | latest missing [run 10, 2026-12-07](https://github.com/microsoft/testfx/actions/runs/10/attempts/1) |

### Top Survived-Mutant Hotspots

| Module | File | Survived | NoCoverage |
| --- | --- | ---: | ---: |
| `alpha` | `src/Shared/A.cs` | 1 | 1 |
| `alpha` | `src/Alpha/B.cs` | 1 | 0 |

### Run History

| Date (UTC) | Group | Run | Modules | Score | Commit |
| --- | --- | --- | --- | ---: | --- |
| 2026-12-07 | monday | [10#1](https://github.com/microsoft/testfx/actions/runs/10/attempts/1) | 1 / 2 (partial) | n/a | `abcdef1` |""",
            visible,
        )
        self.assertTrue(marker.startswith(MUTATION_TESTING.MONTHLY_STATE_PREFIX))
        self.assertEqual(state, MUTATION_TESTING.parse_monthly_state(body, "2026-12"))
        legacy_marker = (
            MUTATION_TESTING.MONTHLY_STATE_PREFIX
            + json.dumps(state, sort_keys=True, separators=(",", ":"))
            + MUTATION_TESTING.MONTHLY_STATE_SUFFIX
        )
        self.assertEqual(
            state,
            MUTATION_TESTING.parse_monthly_state(visible + "\n\n" + legacy_marker, "2026-12"),
        )
        with self.assertRaisesRegex(ValueError, "another month"):
            MUTATION_TESTING.parse_monthly_state(body, "2027-01")

    def test_hotspots_keep_enough_per_module_for_the_global_top_ten(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            modules = [monthly_module("alpha"), monthly_module("beta")]
            for module_id, scores in (("alpha", range(20, 10, -1)), ("beta", range(10, 0, -1))):
                report = reports / "modules" / module_id / "reports" / "mutation-report.json"
                report.parent.mkdir(parents=True)
                report.write_text(
                    json.dumps(
                        {
                            "projectRoot": "/repo/src/Example",
                            "files": {
                                f"File{index:02}.cs": {
                                    "mutants": [{"status": "Survived"}] * score
                                }
                                for index, score in enumerate(scores)
                            },
                        }
                    ),
                    encoding="utf-8",
                )
            state = MUTATION_TESTING.merge_monthly_state(
                MUTATION_TESTING.parse_monthly_state(None, "2026-12"),
                monthly_summary("monday", "a" * 40, modules),
                monthly_run(10, "2026-12-07T05:00:00Z"),
                reports,
            )

        body = MUTATION_TESTING.render_monthly_report(state, 3)
        section = body.split("### Top Survived-Mutant Hotspots\n\n", 1)[1].split(
            "\n### Run History", 1
        )[0]
        rows = [line for line in section.splitlines() if line.startswith("|")]
        hotspot_rows = rows[2:]
        self.assertEqual(10, len(hotspot_rows))
        self.assertTrue(all("| `alpha` |" in row for row in hotspot_rows))
        self.assertEqual(20, int(hotspot_rows[0].split("|")[3].strip()))
        self.assertEqual(11, int(hotspot_rows[-1].split("|")[3].strip()))

    def test_full_month_all_shards_state_fits_issue_body_limit_without_losing_hotspots(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            modules = []
            for shard_index in range(50):
                module_id = f"shard-{shard_index:02}"
                modules.append(monthly_module(module_id, killed=1, survived=1))
                report = reports / "modules" / module_id / "reports" / "mutation-report.json"
                report.parent.mkdir(parents=True)
                files = {}
                for file_index in range(10):
                    score = 70 - shard_index // 2 - file_index
                    file_path = (
                        f"/home/runner/work/testfx/testfx/src/MSTest/{module_id}/"
                        f"Deeply/Nested/DirectoryWithLongStableNames/"
                        f"MutationCandidate_{shard_index:02}_{file_index:02}_"
                        "WithAnIntentionallyLongProjectRelativePath.cs"
                    )
                    files[file_path] = {
                        "mutants": [{"status": "Survived"}] * score
                    }
                report.write_text(
                    json.dumps(
                        {
                            "projectRoot": f"/home/runner/work/testfx/testfx/src/MSTest/{module_id}",
                            "files": files,
                        }
                    ),
                    encoding="utf-8",
                )

            state = MUTATION_TESTING.parse_monthly_state(None, "2026-12")
            for day in range(1, 32):
                first_module = (day - 1) * 2
                summary = monthly_summary(
                    "monday", "a" * 40, modules[first_module:first_module + 2]
                ) | {"enabledShards": 50}
                state = MUTATION_TESTING.merge_monthly_state(
                    state,
                    summary,
                    monthly_run(999 + day, f"2026-12-{day:02}T05:00:00Z"),
                    reports,
                )

        raw_state = json.dumps(state, sort_keys=True, separators=(",", ":"))
        self.assertGreater(len(raw_state), MONTHLY_ISSUE_BODY_TEST_LIMIT)
        body = MUTATION_TESTING.render_monthly_report(state, 50)
        self.assertLessEqual(len(body), MONTHLY_ISSUE_BODY_TEST_LIMIT)
        restored = MUTATION_TESTING.parse_monthly_state(body, "2026-12")
        self.assertEqual(31, len(restored["runs"]))
        self.assertEqual(50, len(restored["modules"]))
        self.assertEqual(
            500,
            sum(len(entry["hotspots"]) for entry in restored["modules"].values()),
        )
        section = body.split("### Top Survived-Mutant Hotspots\n\n", 1)[1].split(
            "\n### Run History", 1
        )[0]
        rows = [line for line in section.splitlines() if line.startswith("|")]
        expected = sorted(
            (
                (
                    -(spot["survived"] + spot["noCoverage"]),
                    module_id,
                    spot["file"],
                    spot,
                )
                for module_id, entry in restored["modules"].items()
                for spot in entry["hotspots"]
            )
        )[:10]
        self.assertEqual(
            [
                f"| `{module_id}` | `{file}` | {spot['survived']} | {spot['noCoverage']} |"
                for _, module_id, file, spot in expected
            ],
            rows[2:],
        )

    def test_render_rejects_complete_body_over_github_issue_limit(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            state = MUTATION_TESTING.merge_monthly_state(
                MUTATION_TESTING.parse_monthly_state(None, "2026-12"),
                monthly_summary("monday", "a" * 40, [monthly_module("alpha")]),
                monthly_run(10, "2026-12-07T05:00:00Z"),
                pathlib.Path(directory),
            )
        state["modules"]["alpha"]["hotspots"] = [
            {
                "file": "x" * MONTHLY_ISSUE_BODY_TEST_LIMIT,
                "survived": 1,
                "noCoverage": 0,
            }
        ]
        with self.assertRaisesRegex(ValueError, "GitHub issue bodies are limited to 65536"):
            MUTATION_TESTING.render_monthly_report(state, 1)

    def test_oversized_monthly_report_does_not_mutate_issue_state(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            report = reports / "modules" / "alpha" / "reports" / "mutation-report.json"
            report.parent.mkdir(parents=True)
            long_path = "x" * MONTHLY_ISSUE_BODY_TEST_LIMIT
            report.write_text(
                json.dumps(
                    {
                        "projectRoot": "/repo/src/Alpha",
                        "files": {
                            f"/repo/src/Alpha/{long_path}": {
                                "mutants": [{"status": "Survived"}]
                            }
                        },
                    }
                ),
                encoding="utf-8",
            )
            previous_body = MUTATION_TESTING.render_monthly_report(
                MUTATION_TESTING.parse_monthly_state(None, "2026-12"),
                1,
            )
            body_file = reports / "body.md"
            with patch.object(
                MUTATION_TESTING,
                "gh_json",
                side_effect=[
                    [],
                    [monthly_issue(8, "2026-12", previous_body)],
                    {
                        "data": {
                            "repository": {
                                "issue": {"id": "I_8"},
                                "issueTypes": {"nodes": [{"id": "T_TASK", "name": "Task"}]},
                            }
                        }
                    },
                ],
            ), patch.object(MUTATION_TESTING, "gh_run") as gh_run:
                with self.assertRaisesRegex(ValueError, "GitHub issue bodies are limited to 65536"):
                    MUTATION_TESTING.publish_monthly_report(
                        "microsoft/testfx",
                        monthly_summary("monday", "a" * 40, [monthly_module("alpha")]),
                        monthly_run(10, "2026-12-07T05:00:00Z"),
                        reports,
                        body_file,
                    )

        gh_run.assert_not_called()
        self.assertFalse(body_file.exists())

    def test_sharded_monthly_summary_uses_enabled_shards_as_denominator(self) -> None:
        summary = monthly_summary(
            "monday",
            "a" * 40,
            [monthly_module("client-1"), monthly_module("client-2")],
        ) | {"enabledShards": 5}
        type_result = {
            "data": {
                "repository": {
                    "issue": {"id": "I_7"},
                    "issueTypes": {"nodes": [{"id": "T_TASK", "name": "Task"}]},
                }
            }
        }
        with tempfile.TemporaryDirectory() as directory:
            body_file = pathlib.Path(directory) / "body.md"
            with patch.object(MUTATION_TESTING, "gh_json", side_effect=[[], [], type_result]), \
                    patch.object(MUTATION_TESTING, "gh_run", side_effect=[
                        "https://github.com/microsoft/testfx/issues/7\n", ""
                    ]):
                MUTATION_TESTING.publish_monthly_report(
                    "microsoft/testfx",
                    summary,
                    monthly_run(10, "2026-12-07T05:00:00Z"),
                    pathlib.Path(directory),
                    body_file,
                )
            body = body_file.read_text(encoding="utf-8")

        self.assertIn("- Shards measured this month: **2 / 5**", body)
        self.assertNotIn("Modules measured this month", body)

    def test_delayed_success_refreshes_measurement_without_replacing_latest_failure(self) -> None:
        with tempfile.TemporaryDirectory() as directory:
            reports = pathlib.Path(directory)
            scenarios = [
                [
                    (monthly_run(1, "2026-12-01T05:00:00Z"), "success", 1),
                    (monthly_run(3, "2026-12-03T05:00:00Z"), "failure", 0),
                    (monthly_run(2, "2026-12-02T05:00:00Z"), "success", 7),
                ],
                [
                    (monthly_run(3, "2026-12-03T05:00:00Z"), "failure", 0),
                    (monthly_run(2, "2026-12-02T05:00:00Z"), "success", 7),
                ],
            ]
            for scenario in scenarios:
                with self.subTest(scenario=[item[0]["id"] for item in scenario]):
                    state = MUTATION_TESTING.parse_monthly_state(None, "2026-12")
                    for run, status, killed in scenario:
                        result = monthly_module(
                            "alpha",
                            status=status,
                            killed=killed,
                        )
                        state = MUTATION_TESTING.merge_monthly_state(
                            state,
                            monthly_summary(
                                "monday", "a" * 40, [result]
                            ),
                            run,
                            reports,
                        )

                    alpha = state["modules"]["alpha"]
                    self.assertEqual(("failure", 3), (alpha["status"], alpha["runId"]))
                    self.assertEqual(7, alpha.get("counts", {}).get("Killed"))
                    self.assertEqual(2, alpha.get("lastSuccessRunId"))

    def test_publish_creates_issue_with_type_and_closes_previous_month(self) -> None:
        previous_body = MUTATION_TESTING.render_monthly_report(
            MUTATION_TESTING.parse_monthly_state(None, "2026-11"), 3
        )
        gh_json_results = [
            [
                monthly_issue(5, "2026-11", previous_body),
                monthly_issue(6, "2026-11") | {"title": "[mutation-test-improver] Monthly Report 2026-11"},
            ],
            [],
            {"data": {"repository": {"issue": {"id": "I_7"}, "issueTypes": {"nodes": [
                {"id": "T_BUG", "name": "Bug"}, {"id": "T_TASK", "name": "Task"}]}}}},
        ]
        with tempfile.TemporaryDirectory() as directory, \
                patch.object(MUTATION_TESTING, "gh_json", side_effect=gh_json_results), \
                patch.object(MUTATION_TESTING, "gh_run", return_value="https://github.com/microsoft/testfx/issues/7\n") as gh_run:
            body_file = pathlib.Path(directory) / "body.md"
            number = MUTATION_TESTING.publish_monthly_report(
                "microsoft/testfx",
                monthly_summary("monday", "a" * 40, [monthly_module("alpha", killed=1)]),
                monthly_run(10, "2026-12-01T05:00:00Z"),
                pathlib.Path(directory),
                body_file,
            )
            body = body_file.read_text(encoding="utf-8")

        self.assertEqual(7, number)
        self.assertIn("runs for 2026-12.", body)
        self.assertEqual(
            [
                call("issue", "create", "--repo", "microsoft/testfx",
                     "--title", "[mutation-testing] Monthly Report 2026-12",
                     "--body-file", str(body_file),
                     "--label", "type/automation", "--label", "type/test-gap"),
                set_task_type_call("I_7"),
                call("issue", "close", "5", "--repo", "microsoft/testfx", "--comment", "Superseded by #7."),
            ],
            gh_run.call_args_list,
        )

    def test_publish_ignores_unowned_open_and_closed_report_issues(self) -> None:
        human = {"author": {"login": "contributor", "is_bot": False}}
        other_app = {"author": {"login": "app/another-app", "is_bot": True}}
        unrelated_body = MUTATION_TESTING.render_monthly_report(
            MUTATION_TESTING.parse_monthly_state(None, "2026-12"), 3
        )
        type_result = {
            "data": {"repository": {"issue": {"id": "I_7"}, "issueTypes": {
                "nodes": [{"id": "T_TASK", "name": "Task"}],
            }}},
        }
        for has_open_lookalike in (True, False):
            open_issues = [monthly_issue(5, "2026-11") | other_app]
            if has_open_lookalike:
                open_issues.append(monthly_issue(8, "2026-12", unrelated_body) | human)

            def fake_gh_json(*args):
                if args[:2] == ("issue", "list"):
                    if args[args.index("--state") + 1] == "open":
                        return open_issues
                    return [monthly_issue(9, "2026-12", unrelated_body) | human]
                return type_result

            with self.subTest(has_open_lookalike=has_open_lookalike), \
                    tempfile.TemporaryDirectory() as directory, \
                    patch.object(MUTATION_TESTING, "gh_json", side_effect=fake_gh_json) as gh_json, \
                    patch.object(MUTATION_TESTING, "gh_run", return_value="https://github.com/microsoft/testfx/issues/7\n") as gh_run:
                reports = pathlib.Path(directory)
                body_file = reports / "body.md"
                number = MUTATION_TESTING.publish_monthly_report(
                    "microsoft/testfx",
                    monthly_summary("monday", "a" * 40, [monthly_module("alpha")]),
                    monthly_run(10, "2026-12-01T05:00:00Z"),
                    reports,
                    body_file,
                )

                self.assertEqual(7, number)
                self.assertEqual(
                    [
                        call("issue", "list", "--repo", "microsoft/testfx", "--state", "open",
                             "--author", "app/github-actions",
                             "--search", '"[mutation-testing] Monthly Report" in:title',
                             "--json", "number,title,body,author", "--limit", "50"),
                        call("issue", "list", "--repo", "microsoft/testfx", "--state", "closed",
                             "--author", "app/github-actions",
                             "--search", '"[mutation-testing] Monthly Report 2026-12" in:title',
                             "--json", "number,title,body,author", "--limit", "10"),
                    ],
                    gh_json.call_args_list[:2],
                )
                self.assertEqual(
                    [
                        call("issue", "create", "--repo", "microsoft/testfx",
                             "--title", "[mutation-testing] Monthly Report 2026-12",
                             "--body-file", str(body_file),
                             "--label", "type/automation", "--label", "type/test-gap"),
                        set_task_type_call("I_7"),
                    ],
                    gh_run.call_args_list,
                )

    def test_publish_updates_existing_issue_from_its_state(self) -> None:
        existing = MUTATION_TESTING.render_monthly_report(
            MUTATION_TESTING.merge_monthly_state(
                MUTATION_TESTING.parse_monthly_state(None, "2026-12"),
                monthly_summary("monday", "a" * 40, [monthly_module("alpha", killed=1)]),
                monthly_run(10, "2026-12-01T05:00:00Z"),
                pathlib.Path("."),
            ),
            3,
        )
        with tempfile.TemporaryDirectory() as directory, \
                patch.object(MUTATION_TESTING, "gh_json", side_effect=[
                    [monthly_issue(8, "2026-12", existing)],
                    {"data": {"repository": {"issue": {"id": "I_8"}, "issueTypes": {"nodes": [
                        {"id": "T_TASK", "name": "Task"}]}}}},
                ]), \
                patch.object(MUTATION_TESTING, "gh_run", return_value="") as gh_run:
            body_file = pathlib.Path(directory) / "body.md"
            MUTATION_TESTING.publish_monthly_report(
                "microsoft/testfx",
                monthly_summary("tuesday", "b" * 40, [monthly_module("beta", killed=1)]),
                monthly_run(11, "2026-12-02T05:00:00Z"),
                pathlib.Path(directory),
                body_file,
            )
            state = MUTATION_TESTING.parse_monthly_state(body_file.read_text(encoding="utf-8"), "2026-12")

        self.assertEqual(["alpha", "beta"], sorted(state["modules"]))
        self.assertEqual([10, 11], [run["id"] for run in state["runs"]])
        self.assertEqual(
            [
                call("issue", "edit", "8", "--repo", "microsoft/testfx", "--body-file", str(body_file)),
                set_task_type_call("I_8"),
            ],
            gh_run.call_args_list,
        )

    def test_publish_updates_closed_historical_issue_without_reopening_it(self) -> None:
        closed_body = MUTATION_TESTING.render_monthly_report(
            MUTATION_TESTING.parse_monthly_state(None, "2026-12"), 3
        )
        type_result = {
            "data": {
                "repository": {
                    "issue": {"id": "I_8"},
                    "issueTypes": {"nodes": [{"id": "T_TASK", "name": "Task"}]},
                }
            }
        }
        with tempfile.TemporaryDirectory() as directory, \
                patch.object(MUTATION_TESTING, "gh_json", side_effect=[
                    [monthly_issue(9, "2027-01")],
                    [monthly_issue(8, "2026-12", closed_body)],
                    type_result,
                ]), \
                patch.object(MUTATION_TESTING, "gh_run", return_value="") as gh_run:
            body_file = pathlib.Path(directory) / "body.md"
            number = MUTATION_TESTING.publish_monthly_report(
                "microsoft/testfx",
                monthly_summary("monday", "a" * 40, [monthly_module("alpha", killed=1)]),
                monthly_run(10, "2026-12-01T05:00:00Z"),
                pathlib.Path(directory),
                body_file,
            )
            updated_body = body_file.read_text(encoding="utf-8")

        self.assertEqual(8, number)
        updated_state = MUTATION_TESTING.parse_monthly_state(updated_body, "2026-12")
        self.assertEqual([10], [run["id"] for run in updated_state["runs"]])
        self.assertEqual(["alpha"], list(updated_state["modules"]))
        self.assertEqual(
            [
                call("issue", "edit", "8", "--repo", "microsoft/testfx", "--body-file", str(body_file)),
                set_task_type_call("I_8"),
            ],
            gh_run.call_args_list,
        )

    def test_publish_reopens_current_month_before_editing(self) -> None:
        closed_body = MUTATION_TESTING.render_monthly_report(
            MUTATION_TESTING.parse_monthly_state(None, "2026-12"), 3
        )
        type_result = {
            "data": {"repository": {"issue": {"id": "I_8"}, "issueTypes": {
                "nodes": [{"id": "T_TASK", "name": "Task"}],
            }}},
        }
        with tempfile.TemporaryDirectory() as directory, \
                patch.object(MUTATION_TESTING, "gh_json", side_effect=[
                    [],
                    [monthly_issue(8, "2026-12", closed_body)],
                    type_result,
                ]), patch.object(MUTATION_TESTING, "gh_run", return_value="") as gh_run:
            reports = pathlib.Path(directory)
            body_file = reports / "body.md"
            number = MUTATION_TESTING.publish_monthly_report(
                "microsoft/testfx",
                monthly_summary("monday", "a" * 40, [monthly_module("alpha")]),
                monthly_run(10, "2026-12-01T05:00:00Z"),
                reports,
                body_file,
            )

        self.assertEqual(8, number)
        self.assertEqual(
            [
                call("issue", "reopen", "8", "--repo", "microsoft/testfx"),
                call("issue", "edit", "8", "--repo", "microsoft/testfx", "--body-file", str(body_file)),
                set_task_type_call("I_8"),
            ],
            gh_run.call_args_list,
        )

    def test_publish_retries_issue_type_assignment_after_failure(self) -> None:
        type_result = {
            "data": {
                "repository": {
                    "issue": {"id": "I_7"},
                    "issueTypes": {"nodes": [{"id": "T_TASK", "name": "Task"}]},
                }
            }
        }
        with tempfile.TemporaryDirectory() as directory:
            body_file = pathlib.Path(directory) / "body.md"
            with patch.object(MUTATION_TESTING, "gh_json", side_effect=[
                [],
                [],
                type_result,
            ]), patch.object(MUTATION_TESTING, "gh_run", side_effect=[
                "https://github.com/microsoft/testfx/issues/7\n",
                subprocess.CalledProcessError(1, ["gh", "api", "graphql"]),
            ]) as first_run:
                with self.assertRaises(subprocess.CalledProcessError):
                    MUTATION_TESTING.publish_monthly_report(
                        "microsoft/testfx",
                        monthly_summary("monday", "a" * 40, [monthly_module("alpha", killed=1)]),
                        monthly_run(10, "2026-12-01T05:00:00Z"),
                        pathlib.Path(directory),
                        body_file,
                    )

            created_body = body_file.read_text(encoding="utf-8")
            with patch.object(MUTATION_TESTING, "gh_json", side_effect=[
                [monthly_issue(7, "2026-12", created_body)],
                type_result,
            ]), patch.object(MUTATION_TESTING, "gh_run", return_value="") as retry_run:
                number = MUTATION_TESTING.publish_monthly_report(
                    "microsoft/testfx",
                    monthly_summary("monday", "a" * 40, [monthly_module("alpha", killed=1)]),
                    monthly_run(10, "2026-12-01T05:00:00Z"),
                    pathlib.Path(directory),
                    body_file,
                )

        self.assertEqual(7, number)
        self.assertEqual(2, len(first_run.call_args_list))
        self.assertEqual(
            [
                call("issue", "edit", "7", "--repo", "microsoft/testfx", "--body-file", str(body_file)),
                set_task_type_call("I_7"),
            ],
            retry_run.call_args_list,
        )

    def test_workflow_feeds_monthly_report_from_main_runs(self) -> None:
        workflow = (
            REPOSITORY_ROOT / ".github" / "workflows" / "mutation-testing.yml"
        ).read_text(encoding="utf-8")
        workflow_concurrency = workflow.split("concurrency:\n", 1)[1].split(
            "\njobs:\n", 1
        )[0]
        job_match = re.search(
            r"(?ms)^  monthly-report:\n(?P<job>.*?)(?=^  [\w-]+:\n|\Z)",
            workflow,
        )
        self.assertIsNotNone(job_match, "workflow must define the monthly-report job")
        job = job_match.group("job") if job_match else ""
        job_concurrency = (
            job.split("    concurrency:\n", 1)[1].split("\n    steps:\n", 1)[0]
            if "    concurrency:\n" in job
            else ""
        )

        self.assertIn(
            "group: mutation-testing-${{ github.ref }}-${{ inputs.day || 'scheduled' }}",
            workflow_concurrency,
        )
        self.assertIn(
            "group: mutation-testing-monthly-report-${{ github.ref }}",
            job_concurrency,
        )
        self.assertNotIn("inputs.day", job_concurrency)
        self.assertIn("cancel-in-progress: false", job_concurrency)
        self.assertIn("queue: max", job_concurrency)
        self.assertIn("github.ref == 'refs/heads/main'", job)
        self.assertIn("always()", job)
        self.assertIn("issues: write", job)
        self.assertIn("name: mutation-testing-full-report", job)
        self.assertIn("mutation_testing.py monthly-report", job)
        aggregate_job = workflow.split("\n  aggregate:\n", 1)[1].split("\n  monthly-report:\n", 1)[0]
        self.assertRegex(
            aggregate_job,
            r'(?m)^\s*--run-attempt "\$GITHUB_RUN_ATTEMPT"$',
            "aggregate must stamp the producing attempt on its artifact",
        )
        self.assertNotIn("GITHUB_RUN_ATTEMPT", job, "publisher must use the artifact's attempt")
        self.assertRegex(
            job,
            r"(?m)^    needs:\n(?:      [^\n]*\n)*?      - aggregate\s*$",
            "monthly-report must wait for the aggregate job",
        )

        download_step_match = re.search(
            r"(?ms)^      - name: Download full mutation report\n"
            r"(?P<step>.*?)(?=^      - |\Z)",
            job,
        )
        self.assertIsNotNone(
            download_step_match,
            "monthly-report must download the full mutation report artifact",
        )
        download_step = download_step_match.group("step") if download_step_match else ""
        download_path_match = re.search(
            r"(?m)^          path:\s*(\S+)\s*$",
            download_step,
        )
        self.assertIsNotNone(
            download_path_match,
            "full mutation report download must declare its path",
        )

        reports_dir_match = re.search(
            r"(?m)^\s*--reports-dir\s+(\S+)",
            job,
        )
        self.assertIsNotNone(
            reports_dir_match,
            "monthly-report command must declare --reports-dir",
        )
        download_path = download_path_match.group(1) if download_path_match else None
        reports_dir = reports_dir_match.group(1) if reports_dir_match else None
        self.assertEqual(
            download_path,
            reports_dir,
            "monthly-report --reports-dir must match the artifact download path",
        )


if __name__ == "__main__":
    unittest.main()
