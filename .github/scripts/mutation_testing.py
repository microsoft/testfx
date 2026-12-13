#!/usr/bin/env python3

"""Plan, record, and aggregate repository mutation-testing runs."""

from __future__ import annotations

import argparse
import base64
import collections
import datetime
import hashlib
import html
import json
import posixpath
import shutil
import subprocess
import sys
import zlib
from pathlib import Path
from typing import Any
from xml.sax.saxutils import escape


SCHEMA_VERSION = 1
DEFAULT_TARGET_FRAMEWORK = "net10.0"
DEFAULT_RUNNER = "ubuntu-latest"
RUNNERS = ("ubuntu-latest", "windows-latest")
COVERAGE_ANALYSIS_MODES = ("off", "all", "perTest", "perTestInIsolation")
WEEKDAYS = ("monday", "tuesday", "wednesday", "thursday", "friday", "saturday", "sunday")
MUTANT_STATUSES = (
    "Killed",
    "Survived",
    "Timeout",
    "NoCoverage",
    "CompileError",
    "RuntimeError",
    "Ignored",
)


def load_manifest(path: Path) -> dict[str, Any]:
    manifest = json.loads(path.read_text(encoding="utf-8"))
    if not isinstance(manifest, dict):
        raise ValueError("Mutation manifest root must be an object")
    if manifest.get("schemaVersion") != SCHEMA_VERSION:
        raise ValueError(
            f"Unsupported mutation manifest schema: {manifest.get('schemaVersion')!r}"
        )

    modules = manifest.get("modules")
    if not isinstance(modules, list) or not modules:
        raise ValueError("Mutation manifest must contain at least one module")
    excluded_projects = manifest.get("excludedProjects", [])
    if not isinstance(excluded_projects, list):
        raise ValueError("Mutation manifest excludedProjects must be a list")
    excluded_paths: set[str] = set()
    for excluded in excluded_projects:
        if not isinstance(excluded, dict) or not all(
            isinstance(excluded.get(field), str) and excluded[field].strip()
            for field in ("project", "reason")
        ):
            raise ValueError("Excluded mutation projects require a project and reason")
        source_files = excluded.get("sourceFiles")
        if not isinstance(source_files, list) or not all(
            isinstance(source_file, str) and source_file for source_file in source_files
        ):
            raise ValueError(
                f"Excluded mutation project {excluded['project']} must list its C# sourceFiles"
            )
        if excluded["project"] in excluded_paths:
            raise ValueError(f"Duplicate excluded mutation project: {excluded['project']}")
        excluded_paths.add(excluded["project"])

    known_target_count = manifest.get("knownTargetCount")
    if (
        not isinstance(known_target_count, int)
        or isinstance(known_target_count, bool)
        or known_target_count < len(modules) + len(excluded_projects)
    ):
        raise ValueError(
            "Mutation manifest knownTargetCount must cover every module and exclusion"
        )

    module_ids: set[str] = set()
    legacy_modules = 0
    for index, module in enumerate(modules):
        if not isinstance(module, dict):
            raise ValueError(f"Mutation module {index} must be an object")

        for field in ("id", "displayName", "project"):
            value = module.get(field)
            if not isinstance(value, str) or not value:
                raise ValueError(f"Mutation module {index} has an invalid {field}")

        module_id = module["id"]
        if module["project"] in excluded_paths:
            raise ValueError(f"Mutation project is both configured and excluded: {module['project']}")
        if module_id in module_ids:
            raise ValueError(f"Duplicate mutation module id: {module_id}")
        module_ids.add(module_id)
        if module.get("day") not in WEEKDAYS:
            raise ValueError(f"Mutation module {module_id} has an invalid day")
        shard_count = module.get("shardCount", 1)
        if (
            not isinstance(shard_count, int)
            or isinstance(shard_count, bool)
            or not 1 <= shard_count <= 32
        ):
            raise ValueError(f"Mutation module {module_id} has an invalid shardCount")

        test_projects = module.get("testProjects")
        if (
            not isinstance(test_projects, list)
            or not test_projects
            or not all(isinstance(project, str) and project for project in test_projects)
        ):
            raise ValueError(
                f"Mutation module {module_id} must have one or more test projects"
            )

        target_framework = module.get("targetFramework", DEFAULT_TARGET_FRAMEWORK)
        if (
            not isinstance(target_framework, str)
            or not target_framework
            or target_framework != target_framework.strip()
        ):
            raise ValueError(
                f"Mutation module {module_id} has an invalid targetFramework"
            )

        if module.get("runsOn", DEFAULT_RUNNER) not in RUNNERS:
            raise ValueError(f"Mutation module {module_id} has an invalid runsOn")
        inject_test_reference = module.get("injectTestReference", False)
        if not isinstance(inject_test_reference, bool):
            raise ValueError(
                f"Mutation module {module_id} has an invalid injectTestReference flag"
            )
        if inject_test_reference and len(test_projects) != 1:
            raise ValueError(
                f"Mutation module {module_id} must have exactly one test project "
                "when injectTestReference is set"
            )

        if (
            "coverageAnalysis" in module
            and module["coverageAnalysis"] not in COVERAGE_ANALYSIS_MODES
        ):
            raise ValueError(
                f"Mutation module {module_id} has an invalid coverageAnalysis"
            )

        timeout = module.get("timeoutMinutes")
        if not isinstance(timeout, int) or isinstance(timeout, bool) or timeout <= 0:
            raise ValueError(
                f"Mutation module {module_id} has an invalid timeoutMinutes"
            )

        enabled = module.get("enabled")
        if not isinstance(enabled, bool):
            raise ValueError(f"Mutation module {module_id} has an invalid enabled flag")

        legacy_report = module.get("legacyReport", False)
        if not isinstance(legacy_report, bool):
            raise ValueError(
                f"Mutation module {module_id} has an invalid legacyReport flag"
            )
        if enabled and legacy_report:
            legacy_modules += 1

    if legacy_modules != 1:
        raise ValueError(
            "Exactly one enabled mutation module must have legacyReport set to true"
        )

    return manifest


def enabled_modules(
    manifest: dict[str, Any], day: str = "all"
) -> list[dict[str, Any]]:
    if day != "all" and day not in WEEKDAYS:
        raise ValueError(f"Unknown mutation day: {day}")
    result = []
    for module in manifest["modules"]:
        if not module["enabled"] or (day != "all" and module["day"] != day):
            continue
        count = module.get("shardCount", 1)
        if count == 1:
            result.append(module)
        else:
            for index in range(count):
                result.append(module | {
                    "id": f"{module['id']}-{index + 1}",
                    "moduleId": module["id"],
                    "displayName": f"{module['displayName']} ({index + 1}/{count})",
                    "shardIndex": index,
                })
    ids = [module["id"] for module in result]
    if len(set(ids)) != len(ids):
        raise ValueError("Mutation shard ids must be unique")
    return result


def find_module(manifest: dict[str, Any], module_id: str) -> dict[str, Any]:
    for module in manifest["modules"]:
        if module["id"] == module_id:
            return module
    for module in enabled_modules(manifest):
        if module["id"] == module_id:
            return module
    raise ValueError(f"Unknown mutation module: {module_id}")


def validate_module_paths(module: dict[str, Any], repository_root: Path) -> None:
    paths = [module["project"], *module["testProjects"]]
    missing = [path for path in paths if not (repository_root / path).is_file()]
    if missing:
        raise ValueError(
            f"Mutation module {module['id']} references missing projects: "
            + ", ".join(missing)
        )


def validate_project_coverage(
    manifest: dict[str, Any], repository_root: Path
) -> None:
    source_root = repository_root / "src"
    source_projects = {
        project.relative_to(repository_root).as_posix()
        for project in source_root.rglob("*.csproj")
    }
    manifest_projects = [
        module["project"] for module in manifest["modules"]
    ] + [
        excluded["project"] for excluded in manifest.get("excludedProjects", [])
    ]
    project_counts = collections.Counter(manifest_projects)
    configured_projects = set(project_counts)
    unconfigured_projects = sorted(source_projects - configured_projects)
    unknown_projects = sorted(configured_projects - source_projects)
    duplicate_projects = sorted(
        project
        for project, count in project_counts.items()
        if count > 1
    )

    if unconfigured_projects or unknown_projects or duplicate_projects:
        details = []
        if unconfigured_projects:
            details.append("unconfigured src projects: " + ", ".join(unconfigured_projects))
        if unknown_projects:
            details.append("projects not found under src: " + ", ".join(unknown_projects))
        if duplicate_projects:
            details.append("duplicate manifest projects: " + ", ".join(duplicate_projects))
        raise ValueError("Mutation manifest project inventory mismatch (" + "; ".join(details) + ")")

    for excluded in manifest.get("excludedProjects", []):
        project_directory = (repository_root / excluded["project"]).parent
        actual_files = sorted(
            path.relative_to(project_directory).as_posix()
            for path in project_directory.rglob("*.cs")
            if not {"bin", "obj"} & set(path.relative_to(project_directory).parts)
        )
        if actual_files != sorted(excluded["sourceFiles"]):
            raise ValueError(
                f"Excluded mutation project {excluded['project']} C# files changed "
                f"(expected {sorted(excluded['sourceFiles'])}, found {actual_files}); "
                "onboard the project as a mutation module or justify the new files"
            )

    if manifest["knownTargetCount"] != len(source_projects):
        raise ValueError(
            "Mutation manifest knownTargetCount must match the "
            f"{len(source_projects)} projects under src"
        )


def build_matrix(
    manifest: dict[str, Any], repository_root: Path, day: str = "all"
) -> dict[str, Any]:
    validate_project_coverage(manifest, repository_root)
    for module in enabled_modules(manifest):
        validate_module_paths(module, repository_root)
    modules = enabled_modules(manifest, day)
    if not modules or len(modules) > 256:
        raise ValueError("Mutation matrix must contain between 1 and 256 shards")
    for excluded in manifest.get("excludedProjects", []):
        if not (repository_root / excluded["project"]).is_file():
            raise ValueError(f"Excluded mutation project does not exist: {excluded['project']}")
    return {
        "include": [
            module | {
                "targetFramework": module.get(
                    "targetFramework", DEFAULT_TARGET_FRAMEWORK
                ),
                "runsOn": module.get("runsOn", DEFAULT_RUNNER),
                # Attach otherwise unreferenced projects only to the selected test host.
                "testReferenceHost": (
                    Path(module["testProjects"][0]).stem
                    if module.get("injectTestReference", False)
                    else ""
                ),
                "testReferenceProject": (
                    module["project"]
                    if module.get("injectTestReference", False)
                    else ""
                ),
            }
            for module in modules
        ]
    }


def shard_files(
    compile_items: dict[str, Any], repository_root: Path, shard_count: int
) -> list[list[str]]:
    buckets: list[list[str]] = [[] for _ in range(shard_count)]
    paths = {Path(item["FullPath"]).resolve() for item in compile_items["Items"]["Compile"]}
    for path in sorted(paths):
        # Ignore intermediate/generated files using the same exclusions as Stryker.
        if (
            path.suffix != ".cs"
            or "obj" in path.parts
            or path.name.endswith((".g.cs", ".generated.cs", ".Generated.cs"))
        ):
            continue
        relative = path.relative_to(repository_root.resolve()).as_posix()
        bucket = int(hashlib.sha256(relative.encode("utf-8")).hexdigest(), 16) % shard_count
        buckets[bucket].append(path.as_posix())
    return buckets


def write_config(
    module: dict[str, Any], base_config: Path, output_dir: Path,
    repository_root: Path, compile_items_path: Path | None,
) -> None:
    config = json.loads(base_config.read_text(encoding="utf-8"))
    if "coverageAnalysis" in module:
        config["stryker-config"]["coverage-analysis"] = module["coverageAnalysis"]
    if "shardIndex" in module:
        if compile_items_path is None:
            raise ValueError("Sharded modules require evaluated Compile items")
        filters = config["stryker-config"]["mutate"]
        if any(not pattern.startswith("!") for pattern in filters):
            raise ValueError("Sharding requires an exclusion-only base mutate configuration")
        compile_items = json.loads(compile_items_path.read_text(encoding="utf-8-sig"))
        buckets = shard_files(compile_items, repository_root, module["shardCount"])
        selected = buckets[module["shardIndex"]]
        if not selected:
            raise ValueError(f"Mutation shard {module['id']} selects no source files")
        patterns = set(selected)
        project_dir = (repository_root / module["project"]).resolve().parent
        for item in compile_items["Items"]["Compile"]:
            if Path(item["FullPath"]).resolve().as_posix() in patterns:
                # Stryker retains ../ in linked Compile identities when matching filters.
                identity = Path(item.get("Identity", item["FullPath"]))
                patterns.add((identity if identity.is_absolute() else project_dir / identity).as_posix())
        config["stryker-config"]["mutate"] = sorted(patterns) + filters
        output_dir.mkdir(parents=True, exist_ok=True)
        (output_dir / "shard-selection.json").write_text(
            json.dumps({
                "id": module["id"], "files": selected,
                "shardIndex": module["shardIndex"], "shardCount": module["shardCount"],
            }, indent=2) + "\n", encoding="utf-8",
        )
    output_dir.mkdir(parents=True, exist_ok=True)
    (output_dir / "stryker-config.json").write_text(
        json.dumps(config, indent=2) + "\n", encoding="utf-8",
    )


def write_solution(module: dict[str, Any], output: Path) -> None:
    project_paths = [module["project"], *module["testProjects"]]
    lines = ["<Solution>"]
    lines.extend(f'  <Project Path="{escape(path)}" />' for path in project_paths)
    lines.append("</Solution>")
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text("\n".join(lines) + "\n", encoding="utf-8")


def empty_counts() -> dict[str, int]:
    return {status: 0 for status in MUTANT_STATUSES} | {"Other": 0}


def parse_report(report_path: Path) -> dict[str, int]:
    report = json.loads(report_path.read_text(encoding="utf-8-sig"))
    if not isinstance(report, dict):
        raise ValueError(f"{report_path} root must be an object")
    files = report.get("files")
    if not isinstance(files, dict):
        raise ValueError(f"{report_path} has no files object")

    counts = empty_counts()
    for file_path, file_report in files.items():
        if not isinstance(file_report, dict):
            raise ValueError(f"{report_path} has invalid data for {file_path}")
        mutants = file_report.get("mutants")
        if not isinstance(mutants, list):
            raise ValueError(f"{report_path} has no mutant list for {file_path}")
        for mutant in mutants:
            if not isinstance(mutant, dict):
                raise ValueError(f"{report_path} contains an invalid mutant")
            status = mutant.get("status")
            if status in counts:
                counts[status] += 1
            else:
                counts["Other"] += 1

    return counts


def mutation_score(counts: dict[str, int]) -> float | None:
    detected = counts["Killed"] + counts["Timeout"]
    denominator = detected + counts["Survived"] + counts["NoCoverage"]
    return None if denominator == 0 else detected / denominator * 100


def format_score(score: float | None) -> str:
    return "n/a" if score is None else f"{score:.2f}%"


def find_report(artifact_dir: Path) -> Path | None:
    reports = sorted(artifact_dir.rglob("mutation-report.json"))
    if not reports:
        return None
    if len(reports) > 1:
        raise ValueError(
            f"Multiple mutation reports found under {artifact_dir}: "
            + ", ".join(str(report) for report in reports)
        )
    return reports[0]


def record_module(
    manifest: dict[str, Any],
    module_id: str,
    artifact_dir: Path,
    source_commit: str,
    exit_code: int,
    duration_seconds: int,
    failure_reason: str | None = None,
) -> dict[str, Any]:
    module = find_module(manifest, module_id)
    report_path = find_report(artifact_dir)
    counts = empty_counts()
    status = "failed" if exit_code != 0 else "missing-report"
    error = failure_reason

    if report_path is not None:
        try:
            if "shardIndex" in module:
                selection = json.loads(
                    (artifact_dir / "shard-selection.json").read_text(encoding="utf-8")
                )
                if selection["id"] != module_id:
                    raise ValueError("Mutation shard selection identity mismatch")
                report = json.loads(report_path.read_text(encoding="utf-8-sig"))
                selected = set(selection["files"])
                report["files"] = {
                    posixpath.normpath(path.replace("\\", "/")): data
                    for path, data in report["files"].items()
                    if posixpath.normpath(path.replace("\\", "/")) in selected
                }
                if not report["files"] or not any(
                    file["mutants"] for file in report["files"].values()
                ):
                    raise ValueError("Mutation shard report contains no selected mutants")
                shutil.copyfile(report_path, report_path.with_suffix(".unfiltered.json"))
                report_path.write_text(json.dumps(report) + "\n", encoding="utf-8")
            counts = parse_report(report_path)
            if exit_code == 0:
                status = "success"
        except (OSError, json.JSONDecodeError, TypeError, ValueError) as exception:
            status = "invalid-report"
            error = str(exception)

    result = {
        "schemaVersion": SCHEMA_VERSION,
        "module": {
            "id": module["id"],
            "displayName": module["displayName"],
            "project": module["project"],
            "testProjects": module["testProjects"],
            "legacyReport": module.get("legacyReport", False),
            "moduleId": module.get("moduleId", module["id"]),
        },
        "sourceCommit": source_commit,
        "status": status,
        "exitCode": exit_code,
        "durationSeconds": duration_seconds,
        "reportPath": (
            report_path.relative_to(artifact_dir).as_posix()
            if report_path is not None
            else None
        ),
        "counts": counts,
        "mutationScore": mutation_score(counts),
        "error": error,
    }
    artifact_dir.mkdir(parents=True, exist_ok=True)
    (artifact_dir / "module-result.json").write_text(
        json.dumps(result, indent=2, sort_keys=True) + "\n",
        encoding="utf-8",
    )
    (artifact_dir / "module-summary.md").write_text(
        build_module_summary(result),
        encoding="utf-8",
    )
    return result


def build_module_summary(result: dict[str, Any]) -> str:
    counts = result["counts"]
    return "\n".join(
        [
            f"## Mutation testing: {result['module']['displayName']}",
            "",
            f"Status: **{result['status']}**; mutation score: "
            f"**{format_score(result['mutationScore'])}**; duration: "
            f"**{result['durationSeconds']}s**.",
            "",
            *([f"Failure: {result['error']}", ""] if result["error"] else []),
            "| Killed | Survived | No coverage | Timeout | Compile error | Runtime error | Ignored |",
            "| ---: | ---: | ---: | ---: | ---: | ---: | ---: |",
            f"| {counts['Killed']} | {counts['Survived']} | "
            f"{counts['NoCoverage']} | {counts['Timeout']} | "
            f"{counts['CompileError']} | {counts['RuntimeError']} | "
            f"{counts['Ignored']} |",
            "",
        ]
    )


def load_module_results(artifacts_dir: Path) -> dict[str, tuple[dict[str, Any], Path]]:
    results: dict[str, tuple[dict[str, Any], Path]] = {}
    for result_path in sorted(artifacts_dir.rglob("module-result.json")):
        result = json.loads(result_path.read_text(encoding="utf-8"))
        if not isinstance(result, dict) or result.get("schemaVersion") != SCHEMA_VERSION:
            raise ValueError(f"Invalid module result: {result_path}")
        module = result.get("module")
        module_id = module.get("id") if isinstance(module, dict) else None
        if not isinstance(module_id, str) or not module_id:
            raise ValueError(f"Module result has no module id: {result_path}")
        if module_id in results:
            raise ValueError(f"Duplicate module result for {module_id}")
        results[module_id] = (result, result_path.parent)
    return results


def sum_counts(results: list[dict[str, Any]]) -> dict[str, int]:
    totals = empty_counts()
    for result in results:
        for status in totals:
            totals[status] += int(result["counts"].get(status, 0))
    return totals


def build_aggregate_summary(report: dict[str, Any]) -> str:
    completion = "Complete" if report["complete"] else "Partial"
    totals = report["totals"]
    lines = [
        "## Mutation testing report",
        "",
        f"Status: **{completion}**; source commit: `{report['sourceCommit']}`; "
        f"modules: **{report['successfulModules']}/{report['expectedModules']} "
        f"successful shards**; selection: **{report['day']}**; selected projects: "
        f"**{report['expectedProjects']}/{report['enabledProjects']} enabled** "
        f"({report['knownTargetCount']} inventoried source projects).",
        "",
        f"Aggregate mutation score for available results: "
        f"**{format_score(report['mutationScore'])}**.",
        "",
        "| Module | Status | Score | Duration | Killed | Survived | No coverage | Timeout | Invalid |",
        "| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |",
    ]
    for module in report["modules"]:
        counts = module["counts"]
        invalid = counts["CompileError"] + counts["RuntimeError"] + counts["Other"]
        lines.append(
            f"| `{module['id']}` | {module['status']} | "
            f"{format_score(module['mutationScore'])} | "
            f"{module['durationSeconds']}s | {counts['Killed']} | "
            f"{counts['Survived']} | {counts['NoCoverage']} | "
            f"{counts['Timeout']} | {invalid} |"
        )

    lines.extend(
        [
            "",
            "| Total killed | Total survived | Total no coverage | Total timeout |",
            "| ---: | ---: | ---: | ---: |",
            f"| {totals['Killed']} | {totals['Survived']} | "
            f"{totals['NoCoverage']} | {totals['Timeout']} |",
            "",
        ]
    )
    if report["problems"]:
        lines.extend(["### Incomplete modules", ""])
        lines.extend(f"- {problem}" for problem in report["problems"])
        lines.append("")
    if report["excludedProjects"]:
        lines.extend(["### Explicitly excluded targets", ""])
        lines.extend(
            f"- `{excluded['project']}`: {excluded['reason']}"
            for excluded in report["excludedProjects"]
        )
        lines.append("")
    lines.append(
        "Download the `mutation-testing-full-report` artifact for the aggregate "
        "JSON, HTML index, module logs, and detailed Stryker reports."
    )
    lines.append("")
    return "\n".join(lines)


def build_aggregate_html(report: dict[str, Any]) -> str:
    rows = []
    for module in report["modules"]:
        report_link = module.get("reportLink")
        module_name = html.escape(module["displayName"])
        if report_link is not None:
            module_name = (
                f'<a href="{html.escape(report_link)}">{module_name}</a>'
            )
        rows.append(
            "<tr>"
            f"<td>{module_name}</td>"
            f"<td>{html.escape(module['status'])}</td>"
            f"<td>{format_score(module['mutationScore'])}</td>"
            f"<td>{module['durationSeconds']}s</td>"
            f"<td>{module['counts']['Killed']}</td>"
            f"<td>{module['counts']['Survived']}</td>"
            f"<td>{module['counts']['NoCoverage']}</td>"
            f"<td>{module['counts']['Timeout']}</td>"
            "</tr>"
        )

    problems = "".join(f"<li>{html.escape(problem)}</li>" for problem in report["problems"])
    problem_section = f"<h2>Incomplete modules</h2><ul>{problems}</ul>" if problems else ""
    exclusions = "".join(
        f"<li><code>{html.escape(excluded['project'])}</code>: "
        f"{html.escape(excluded['reason'])}</li>"
        for excluded in report["excludedProjects"]
    )
    exclusion_section = (
        f"<h2>Explicitly excluded targets</h2><ul>{exclusions}</ul>" if exclusions else ""
    )
    completion = "Complete" if report["complete"] else "Partial"
    return f"""<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <title>Mutation testing report</title>
  <style>
    body {{ font-family: sans-serif; margin: 2rem; }}
    table {{ border-collapse: collapse; width: 100%; }}
    th, td {{ border: 1px solid #bbb; padding: 0.4rem; text-align: right; }}
    th:first-child, td:first-child, th:nth-child(2), td:nth-child(2) {{ text-align: left; }}
  </style>
</head>
<body>
  <h1>Mutation testing report</h1>
  <p>Status: <strong>{completion}</strong>; source commit:
  <code>{html.escape(report['sourceCommit'])}</code>; aggregate score:
  <strong>{format_score(report['mutationScore'])}</strong>; selection:
  <strong>{html.escape(report['day'])}</strong>; selected projects:
  <strong>{report['expectedProjects']}/{report['enabledProjects']}</strong> enabled
  ({report['knownTargetCount']} inventoried source projects).</p>
  <table>
    <thead><tr><th>Module</th><th>Status</th><th>Score</th><th>Duration</th>
    <th>Killed</th><th>Survived</th><th>No coverage</th><th>Timeout</th></tr></thead>
    <tbody>{''.join(rows)}</tbody>
  </table>
  {problem_section}
  {exclusion_section}
</body>
</html>
"""


def aggregate_results(
    manifest: dict[str, Any],
    artifacts_dir: Path,
    output_dir: Path,
    source_commit: str,
    day: str = "all",
    *,
    run_attempt: int | None = None,
) -> dict[str, Any]:
    expected = enabled_modules(manifest, day)
    loaded_results = load_module_results(artifacts_dir)
    output_dir.mkdir(parents=True, exist_ok=True)

    modules: list[dict[str, Any]] = []
    problems: list[str] = []
    successful_results: list[dict[str, Any]] = []
    for expected_module in expected:
        module_id = expected_module["id"]
        loaded = loaded_results.get(module_id)
        if loaded is None:
            problems.append(f"`{module_id}` did not upload a module result.")
            modules.append(
                {
                    "id": module_id,
                    "displayName": expected_module["displayName"],
                    "status": "missing",
                    "durationSeconds": 0,
                    "counts": empty_counts(),
                    "mutationScore": None,
                    "reportLink": None,
                }
            )
            continue

        result, artifact_root = loaded
        module_copy = output_dir / "modules" / module_id
        shutil.copytree(artifact_root, module_copy, dirs_exist_ok=True)
        result_commit = result.get("sourceCommit")
        status = result.get("status")
        if result_commit != source_commit:
            status = "commit-mismatch"
            problems.append(
                f"`{module_id}` reported commit `{result_commit}` instead of "
                f"`{source_commit}`."
            )
        elif status != "success":
            detail = f" {result['error']}" if result.get("error") else ""
            problems.append(f"`{module_id}` completed with status `{status}`.{detail}")
        else:
            successful_results.append(result)

        report_path = result.get("reportPath")
        report_link = (
            f"modules/{module_id}/{report_path}"
            if isinstance(report_path, str) and report_path
            else None
        )
        modules.append(
            {
                "id": module_id,
                "displayName": expected_module["displayName"],
                "status": status,
                "durationSeconds": result.get("durationSeconds", 0),
                "counts": result.get("counts", empty_counts()),
                "mutationScore": result.get("mutationScore"),
                "reportLink": (
                    report_link.removesuffix(".json") + ".html"
                    if report_link is not None
                    else None
                ),
            }
        )

    unexpected = sorted(set(loaded_results) - {module["id"] for module in expected})
    problems.extend(f"Unexpected module result: `{module_id}`." for module_id in unexpected)

    shard_layouts: dict[str, list[str]] = {}
    for shard in enabled_modules(manifest):
        shard_layouts.setdefault(shard.get("moduleId", shard["id"]), []).append(shard["id"])

    totals = sum_counts(successful_results)
    report = {
        "schemaVersion": SCHEMA_VERSION,
        "sourceCommit": source_commit,
        "complete": not problems,
        "expectedModules": len(expected),
        "expectedProjects": len({module["project"] for module in expected}),
        "enabledProjects": sum(module["enabled"] for module in manifest["modules"]),
        "enabledShards": sum(map(len, shard_layouts.values())),
        "shardLayouts": shard_layouts,
        "day": day,
        "knownTargetCount": manifest["knownTargetCount"],
        "excludedProjects": manifest.get("excludedProjects", []),
        "successfulModules": len(successful_results),
        "totals": totals,
        "mutationScore": mutation_score(totals),
        "modules": modules,
        "problems": problems,
    }
    if run_attempt is not None:
        report["runAttempt"] = run_attempt
    write_legacy_report(manifest, successful_results, output_dir, source_commit)
    (output_dir / "mutation-testing-summary.json").write_text(
        json.dumps(report, indent=2, sort_keys=True) + "\n",
        encoding="utf-8",
    )
    (output_dir / "summary.md").write_text(
        build_aggregate_summary(report),
        encoding="utf-8",
    )
    (output_dir / "index.html").write_text(
        build_aggregate_html(report),
        encoding="utf-8",
    )
    return report


def write_legacy_report(
    manifest: dict[str, Any], results: list[dict[str, Any]],
    output_dir: Path, source_commit: str,
) -> None:
    legacy = next(module for module in manifest["modules"] if module.get("legacyReport"))
    shards = [
        module for module in enabled_modules(manifest)
        if module.get("moduleId", module["id"]) == legacy["id"]
    ]
    successful = {result["module"]["id"]: result for result in results}
    if not all(shard["id"] in successful for shard in shards):
        return
    if len(shards) == 1:
        return  # The original module directory already contains the legacy artifact.
    combined: dict[str, Any] | None = None
    for shard in shards:
        result = successful[shard["id"]]
        source = output_dir / "modules" / shard["id"] / result["reportPath"]
        report = json.loads(source.read_text(encoding="utf-8"))
        prefix = shard["id"] + ":"
        for file in report["files"].values():
            for mutant in file["mutants"]:
                mutant["id"] = prefix + mutant["id"]
                for field in ("coveredBy", "killedBy"):
                    if field in mutant:
                        mutant[field] = [prefix + test_id for test_id in mutant[field]]
        for file in report.get("testFiles", {}).values():
            for test in file["tests"]:
                test["id"] = prefix + test["id"]
        if combined is None:
            combined = report
        else:
            overlap = combined["files"].keys() & report["files"].keys()
            if overlap:
                raise ValueError("Legacy mutation shard reports contain overlapping files")
            combined["files"].update(report["files"])
            for path, file in report.get("testFiles", {}).items():
                if path in combined.setdefault("testFiles", {}):
                    combined["testFiles"][path]["tests"].extend(file["tests"])
                else:
                    combined["testFiles"][path] = file
    legacy_dir = output_dir / "modules" / legacy["id"]
    report_path = legacy_dir / "reports" / "mutation-report.json"
    report_path.parent.mkdir(parents=True, exist_ok=True)
    report_path.write_text(json.dumps(combined) + "\n", encoding="utf-8")
    record_module(
        manifest, legacy["id"], legacy_dir, source_commit, 0,
        sum(successful[shard["id"]]["durationSeconds"] for shard in shards),
    )


def gh_json(*arguments: str) -> Any:
    result = subprocess.run(
        ["gh", *arguments],
        check=True,
        capture_output=True,
        text=True,
        encoding="utf-8",
        timeout=60,
    )
    return json.loads(result.stdout)


def scheduled_run_day(run: dict[str, Any]) -> str:
    created = run.get("created_at", run.get("createdAt"))
    if not isinstance(created, str):
        raise ValueError("Scheduled mutation run is missing its creation time")
    timestamp = datetime.datetime.fromisoformat(created.replace("Z", "+00:00"))
    if timestamp.tzinfo is None:
        raise ValueError("Scheduled mutation run creation time must include a timezone")
    return WEEKDAYS[timestamp.astimezone(datetime.timezone.utc).weekday()]


def includes_legacy_module(run: dict[str, Any]) -> bool:
    title = run.get("display_title", run.get("displayTitle"))
    if title == "Mutation testing (scheduled)":
        return scheduled_run_day(run) == "sunday"
    return title not in {
        f"Mutation testing ({day})" for day in WEEKDAYS if day != "sunday"
    }


def prepare_improver_input(
    repository: str, event_name: str, event: dict[str, Any], output_dir: Path
) -> dict[str, Any]:
    if event_name == "workflow_run":
        run_id = event["workflow_run"]["id"]
    elif event_name == "workflow_dispatch":
        runs = gh_json(
            "run", "list", "--repo", repository, "--workflow", "mutation-testing.yml",
            "--branch", "main", "--status", "completed", "--limit", "30",
            "--json", "databaseId,displayTitle,createdAt",
        )
        if not isinstance(runs, list):
            raise ValueError("Invalid completed mutation run inventory")
        candidates = [run for run in runs if includes_legacy_module(run)]
        if not candidates:
            raise ValueError("No completed main-branch ServerMode mutation run was found (last 30 runs)")
        run_id = candidates[0]["databaseId"]
    else:
        raise ValueError(f"Unsupported mutation improver event: {event_name}")

    if not isinstance(run_id, int) or isinstance(run_id, bool) or run_id <= 0:
        raise ValueError("Invalid upstream mutation run id")
    run = gh_json("api", f"repos/{repository}/actions/runs/{run_id}")
    if (
        run.get("id") != run_id
        or run.get("path") != ".github/workflows/mutation-testing.yml"
        or run.get("repository", {}).get("full_name") != repository
        or run.get("head_repository", {}).get("full_name") != repository
        or run.get("head_branch") != "main"
        or run.get("status") != "completed"
    ):
        raise ValueError("Upstream run is not a completed repository/main mutation run")
    source_commit = run.get("head_sha")
    if (
        not isinstance(source_commit, str)
        or len(source_commit) != 40
        or any(character not in "0123456789abcdef" for character in source_commit)
    ):
        raise ValueError("Upstream run has an invalid source commit")

    inventory = gh_json(
        "api", f"repos/{repository}/actions/runs/{run_id}/artifacts?per_page=100"
    )
    if (
        not isinstance(inventory.get("artifacts"), list)
        or not isinstance(inventory.get("total_count"), int)
        or inventory["total_count"] != len(inventory["artifacts"])
    ):
        raise ValueError("Incomplete upstream artifact inventory (limit: 100)")
    artifacts = [
        artifact for artifact in inventory["artifacts"]
        if artifact["name"] == "mutation-testing-report"
    ]
    if len(artifacts) > 1:
        raise ValueError("Multiple mutation-testing-report artifacts were found")
    if output_dir.exists():
        raise ValueError("Mutation input directory must be fresh")
    output_dir.mkdir(parents=True)
    prepared = {
        "repository": repository,
        "runId": run_id,
        "runAttempt": run["run_attempt"],
        "sourceCommit": source_commit,
        "conclusion": run["conclusion"],
        "artifactId": artifacts[0]["id"] if artifacts else None,
        "artifactStatus": "unavailable",
        "reportPath": None,
        "error": None,
    }
    if not includes_legacy_module(run):
        prepared["artifactStatus"] = "not-scheduled"
    elif not artifacts or artifacts[0]["expired"]:
        prepared["error"] = "Mutation report artifact is missing or expired"
    else:
        artifact_dir = output_dir / "stryker-report"
        try:
            # Runs on the trusted runner before gh-aw starts its text-only CLI proxy.
            subprocess.run(
                [
                    "gh", "run", "download", str(run_id), "--repo", repository,
                    "--name", "mutation-testing-report", "--dir", str(artifact_dir),
                ],
                check=True,
                capture_output=True,
                timeout=180,
            )
            module_result_path = artifact_dir / "module-result.json"
            if module_result_path.is_file():
                module_result = json.loads(module_result_path.read_text(encoding="utf-8"))
                if (
                    not isinstance(module_result, dict)
                    or module_result.get("schemaVersion") != SCHEMA_VERSION
                    or module_result.get("status") != "success"
                    or module_result.get("sourceCommit") != source_commit
                    or not isinstance(module_result.get("module"), dict)
                    or module_result["module"].get("id") != "server-mode-client"
                ):
                    raise ValueError("ServerMode module failed or source identity mismatched")
            elif run["conclusion"] != "success":
                raise ValueError("Failed upstream run has no successful module metadata")
            report_path = find_report(artifact_dir)
            if report_path is None:
                raise ValueError("Mutation report JSON is missing")
            parse_report(report_path)
            prepared["artifactStatus"] = "available"
            prepared["reportPath"] = report_path.relative_to(output_dir).as_posix()
        except subprocess.CalledProcessError as error:
            prepared["error"] = f"Mutation artifact download failed (exit {error.returncode})"
        except subprocess.TimeoutExpired:
            prepared["error"] = "Mutation artifact download timed out"
        except (OSError, json.JSONDecodeError, TypeError, ValueError) as error:
            prepared["error"] = f"Invalid mutation artifact: {error}"
        if prepared["error"]:
            print(f"warning: {prepared['error']}", file=sys.stderr)
    (output_dir / "input.json").write_text(
        json.dumps(prepared, indent=2) + "\n", encoding="utf-8"
    )
    return prepared


MONTHLY_TITLE_PREFIX = "[mutation-testing] Monthly Report"
MONTHLY_STATE_PREFIX = "<!-- mutation-testing-monthly-state: "
MONTHLY_STATE_SUFFIX = " -->"
MONTHLY_LABELS = ("type/automation", "type/test-gap")
MONTHLY_ISSUE_TYPE = "Task"
MONTHLY_ISSUE_AUTHOR = "app/github-actions"
HOTSPOTS_PER_MODULE = 10
MAX_MONTHLY_ISSUE_BODY_LENGTH = 65536


def monthly_title(month: str) -> str:
    return f"{MONTHLY_TITLE_PREFIX} {month}"


def run_month(created_at: str) -> str:
    timestamp = datetime.datetime.fromisoformat(created_at.replace("Z", "+00:00"))
    if timestamp.tzinfo is None:
        raise ValueError("Run creation time must include a timezone")
    return timestamp.astimezone(datetime.timezone.utc).strftime("%Y-%m")


def run_attempt_url(run_url: str, attempt: int | None) -> str:
    return f"{run_url}/attempts/{attempt}" if attempt is not None else run_url


def report_hotspots(report_path: Path, limit: int = HOTSPOTS_PER_MODULE) -> list[dict[str, Any]]:
    report = json.loads(report_path.read_text(encoding="utf-8-sig"))
    files = report.get("files") if isinstance(report, dict) else None
    if not isinstance(files, dict):
        raise ValueError(f"{report_path} has no files object")
    # Stryker's projectRoot is the mutated project folder, but mutated files can come from
    # shared sources elsewhere in the repository; relativize against the repository root.
    project_root = str(report.get("projectRoot") or "").replace("\\", "/").rstrip("/")
    root = project_root
    for marker in ("/src/", "/test/"):
        if marker in root + "/":
            root = (root + "/").split(marker, 1)[0]
            break
    hotspots = []
    for file_path, file_report in files.items():
        mutants = file_report.get("mutants", []) if isinstance(file_report, dict) else []
        survived = sum(1 for mutant in mutants if mutant.get("status") == "Survived")
        no_coverage = sum(1 for mutant in mutants if mutant.get("status") == "NoCoverage")
        if survived + no_coverage == 0:
            continue
        normalized = file_path.replace("\\", "/")
        if project_root and not normalized.startswith("/") and normalized[1:3] != ":/":
            normalized = f"{project_root}/{normalized}"
        if root and normalized.startswith(root + "/"):
            normalized = normalized[len(root) + 1 :]
        hotspots.append(
            {"file": normalized, "survived": survived, "noCoverage": no_coverage}
        )
    hotspots.sort(key=lambda item: (-(item["survived"] + item["noCoverage"]), item["file"]))
    return hotspots[:limit]


def parse_monthly_state(body: str | None, month: str) -> dict[str, Any]:
    empty = {"schemaVersion": SCHEMA_VERSION, "month": month, "modules": {}, "runs": []}
    if not body:
        return empty
    for line in body.splitlines():
        if line.startswith(MONTHLY_STATE_PREFIX) and line.endswith(MONTHLY_STATE_SUFFIX):
            payload = line[len(MONTHLY_STATE_PREFIX) : -len(MONTHLY_STATE_SUFFIX)]
            if payload.startswith("z:"):
                compressed = base64.b64decode(payload[2:], validate=True)
                state = json.loads(zlib.decompress(compressed).decode("utf-8"))
            else:
                state = json.loads(payload)
            if (
                not isinstance(state, dict)
                or state.get("month") != month
                or not isinstance(state.get("modules"), dict)
                or not isinstance(state.get("runs"), list)
            ):
                raise ValueError("Monthly report state is invalid or belongs to another month")
            return state
    raise ValueError("Existing monthly report has no state marker")


def compatible_monthly_shards(
    state: dict[str, Any], summary: dict[str, Any], run_order: list[str | int]
) -> set[str] | None:
    incoming = summary.get("shardLayouts")
    current = state.get("shardLayouts")
    if incoming is None:
        return None if current is None else set()
    if current is None or run_order >= state["shardLayoutOrder"]:
        if current is None:
            # Legacy entries do not tell us which shard layout produced their counts.
            state["modules"].clear()
        else:
            for module_id, shards in current.items():
                if incoming.get(module_id) != shards:
                    for shard_id in shards:
                        state["modules"].pop(shard_id, None)
        state["shardLayouts"] = current = incoming
        state["shardLayoutOrder"] = run_order
    return {
        shard_id
        for module_id, shards in incoming.items()
        if current.get(module_id) == shards
        for shard_id in shards
    }


def merge_monthly_state(
    state: dict[str, Any],
    summary: dict[str, Any],
    run: dict[str, Any],
    reports_dir: Path,
) -> dict[str, Any]:
    run_id = int(run["id"])
    attempt = run.get("attempt")
    created_at = str(run["createdAt"])
    for existing in state["runs"]:
        if existing["id"] == run_id and (existing["attempt"] or 0) > (attempt or 0):
            return state

    compatible_shards = compatible_monthly_shards(state, summary, [created_at, run_id])
    attempt_url = run_attempt_url(run["url"], attempt)
    state["runs"] = [existing for existing in state["runs"] if existing["id"] != run_id]
    state["runs"].append(
        {
            "id": run_id,
            "attempt": attempt,
            "url": run["url"],
            "createdAt": created_at,
            "day": summary.get("day"),
            "sourceCommit": summary.get("sourceCommit"),
            "complete": bool(summary.get("complete")),
            "expectedModules": summary.get("expectedModules", 0),
            "successfulModules": summary.get("successfulModules", 0),
            "enabledShards": summary.get(
                "enabledShards", summary.get("enabledProjects", 0)
            ),
            "mutationScore": summary.get("mutationScore"),
        }
    )
    state["runs"].sort(key=lambda item: (item["createdAt"], item["id"]))

    for module_result in summary.get("modules", []):
        module_id = module_result["id"]
        if compatible_shards is not None and module_id not in compatible_shards:
            continue
        previous = state["modules"].get(module_id)
        is_latest_status = previous is None or (
            previous["createdAt"], previous["runId"]
        ) <= (created_at, run_id)
        if previous is not None and not is_latest_status and module_result.get("status") != "success":
            continue

        entry = dict(previous or {})
        if is_latest_status:
            entry.update(
                {
                    "displayName": module_result.get("displayName", module_id),
                    "status": module_result.get("status"),
                    "runId": run_id,
                    "runUrl": attempt_url,
                    "createdAt": created_at,
                }
            )

        if module_result.get("status") == "success":
            previous_success_run_id = (
                previous.get("lastSuccessRunId")
                if previous is not None
                else None
            )
            if previous_success_run_id is None and previous is not None:
                previous_success_run_id = (
                    previous["runId"] if previous.get("status") == "success" else None
                )
            previous_success_run = next(
                (
                    item
                    for item in state["runs"]
                    if item["id"] == previous_success_run_id
                ),
                None,
            )
            previous_success_created_at = (
                previous.get("lastSuccessCreatedAt")
                if previous is not None
                else None
            )
            if previous_success_created_at is None and previous_success_run is not None:
                previous_success_created_at = previous_success_run["createdAt"]
            if (
                previous_success_created_at is None
                and previous is not None
                and previous.get("status") == "success"
            ):
                previous_success_created_at = previous["createdAt"]
            is_latest_success = (
                previous is None
                or not previous.get("counts")
                or previous_success_created_at is None
                or (previous_success_created_at, previous_success_run_id or -1)
                <= (created_at, run_id)
            )
            if not is_latest_success:
                if is_latest_status:
                    state["modules"][module_id] = entry
                continue

            entry["counts"] = module_result["counts"]
            entry["mutationScore"] = module_result.get("mutationScore")
            entry["sourceCommit"] = summary.get("sourceCommit")
            entry["lastSuccessRunId"] = run_id
            entry["lastSuccessCreatedAt"] = created_at
            entry["lastSuccessRunUrl"] = attempt_url
            report_link = module_result.get("reportLink")
            report_json = (
                reports_dir / Path(report_link).with_suffix(".json")
                if report_link
                else None
            )
            entry["hotspots"] = (
                report_hotspots(report_json)
                if report_json is not None and report_json.is_file()
                else []
            )
        state["modules"][module_id] = entry

    return state


def render_monthly_report(state: dict[str, Any], enabled_shards: int) -> str:
    modules = state["modules"]
    if "shardLayouts" in state:
        enabled_shards = sum(map(len, state["shardLayouts"].values()))
    measured = {
        module_id: entry for module_id, entry in modules.items() if entry.get("counts")
    }
    totals = empty_counts()
    for entry in measured.values():
        for status, count in entry["counts"].items():
            totals[status] = totals.get(status, 0) + count
    failing = sorted(
        (module_id for module_id, entry in modules.items() if entry["status"] != "success"),
    )
    weakest = sorted(
        (
            (entry["mutationScore"], module_id)
            for module_id, entry in measured.items()
            if entry.get("mutationScore") is not None
        )
    )[:3]

    def module_link(module_id: str) -> str:
        entry = modules[module_id]
        return f"[`{module_id}`]({entry['runUrl']})"

    def measurement_url(module_id: str) -> str | None:
        entry = modules[module_id]
        if "lastSuccessRunUrl" in entry:
            return entry["lastSuccessRunUrl"]
        run_id = entry.get("lastSuccessRunId")
        if entry["status"] == "success":
            return entry["runUrl"]
        if run_id == entry["runId"]:
            return None
        return next(
            (run["url"] for run in state["runs"] if run["id"] == run_id),
            None,
        )

    def measurement_link(module_id: str) -> str:
        url = measurement_url(module_id)
        return f"[`{module_id}`]({url})" if url else f"`{module_id}`"

    workflow_url = (
        state["runs"][-1]["url"].split("/actions/runs/", 1)[0]
        + "/actions/workflows/mutation-testing.yml"
        if state["runs"]
        else "mutation-testing.yml"
    )
    lines = [
        f"Deterministic monthly roll-up of the rotating "
        f"[Mutation testing]({workflow_url}) runs for {state['month']}. "
        "Each module keeps its most recent result this month; earlier daily runs are listed in "
        "the run history. Download the `mutation-testing-full-report` artifact of a run for the "
        "HTML reports.",
        "",
        "### Summary",
        "",
        f"- Shards measured this month: **{len(measured)} / {enabled_shards}**",
        f"- Combined mutation score: **{format_score(mutation_score(totals))}** "
        f"(Killed {totals['Killed']}, Timeout {totals['Timeout']}, "
        f"Survived {totals['Survived']}, NoCoverage {totals['NoCoverage']})",
        f"- Runs recorded: **{len(state['runs'])}**",
        "",
        "### Suggested Actions",
        "",
    ]
    actions = [
        f"- [ ] Investigate {module_link(module_id)}: latest run ended with "
        f"`{modules[module_id]['status']}`."
        for module_id in failing
    ]
    actions.extend(
        f"- [ ] Strengthen tests for {measurement_link(module_id)} "
        f"(score {format_score(score)})."
        for score, module_id in weakest
    )
    lines.extend(actions or ["- No action needed."])
    lines.extend(
        [
            "",
            "### Module Scores",
            "",
            "| Module | Status | Score | Killed | Timeout | Survived | NoCoverage | Latest Run / Measurement |",
            "| --- | --- | ---: | ---: | ---: | ---: | ---: | --- |",
        ]
    )
    for module_id in sorted(modules):
        entry = modules[module_id]
        counts = entry.get("counts") or {}
        latest_run = (
            f"[run {entry['runId']}, {entry['createdAt'][:10]}]({entry['runUrl']})"
        )
        if entry.get("status") != "success":
            latest_run = f"latest {entry['status']} {latest_run}"
        measurement = ""
        if counts and entry.get("status") != "success":
            measurement_date = entry.get("lastSuccessCreatedAt")
            url = measurement_url(module_id)
            if measurement_date and url is not None:
                measurement = (
                    f"; retained measurement "
                    f"[run {entry['lastSuccessRunId']}, {measurement_date[:10]}]"
                    f"({url})"
                )
        lines.append(
            f"| `{module_id}` | {entry['status']} | "
            f"{format_score(entry.get('mutationScore')) if counts else 'n/a'} | "
            f"{counts.get('Killed', '-')} | {counts.get('Timeout', '-')} | "
            f"{counts.get('Survived', '-')} | {counts.get('NoCoverage', '-')} | "
            f"{latest_run}{measurement} |"
        )

    lines.extend(
        [
            "",
            "### Top Survived-Mutant Hotspots",
            "",
        ]
    )
    hotspots = sorted(
        (
            (-(spot["survived"] + spot["noCoverage"]), module_id, spot["file"], spot)
            for module_id, entry in measured.items()
            for spot in entry.get("hotspots") or []
        )
    )[:10]
    if hotspots:
        lines.extend(
            [
                "| Module | File | Survived | NoCoverage |",
                "| --- | --- | ---: | ---: |",
            ]
        )
        lines.extend(
            f"| `{module_id}` | `{file}` | {spot['survived']} | {spot['noCoverage']} |"
            for _, module_id, file, spot in hotspots
        )
    else:
        lines.append("No survived or uncovered mutants recorded.")

    lines.extend(
        [
            "",
            "### Run History",
            "",
            "| Date (UTC) | Group | Run | Modules | Score | Commit |",
            "| --- | --- | --- | --- | ---: | --- |",
        ]
    )
    for run in state["runs"]:
        commit = run.get("sourceCommit") or ""
        attempt = run["attempt"]
        run_label = f"{run['id']}#{attempt}" if attempt is not None else str(run["id"])
        lines.append(
            f"| {run['createdAt'][:10]} | {run.get('day') or 'n/a'} | "
            f"[{run_label}]({run_attempt_url(run['url'], attempt)}) | "
            f"{run['successfulModules']} / {run['expectedModules']}"
            f"{'' if run['complete'] else ' (partial)'} | "
            f"{format_score(run.get('mutationScore'))} | `{commit[:7]}` |"
        )

    state_json = json.dumps(state, sort_keys=True, separators=(",", ":")).encode("utf-8")
    state_payload = "z:" + base64.b64encode(zlib.compress(state_json, level=9)).decode("ascii")
    lines.extend(
        [
            "",
            MONTHLY_STATE_PREFIX + state_payload + MONTHLY_STATE_SUFFIX,
        ]
    )
    body = "\n".join(lines) + "\n"
    if len(body) > MAX_MONTHLY_ISSUE_BODY_LENGTH:
        raise ValueError(
            f"Monthly report body is {len(body)} characters; GitHub issue bodies are limited "
            f"to {MAX_MONTHLY_ISSUE_BODY_LENGTH}"
        )
    return body


def gh_run(*arguments: str) -> str:
    result = subprocess.run(
        ["gh", *arguments],
        check=True,
        capture_output=True,
        text=True,
        encoding="utf-8",
        timeout=60,
    )
    return result.stdout


def set_issue_type(repository: str, issue_number: int, type_name: str) -> None:
    owner, name = repository.split("/", 1)
    data = gh_json(
        "api", "graphql",
        "-f", "query=query($owner:String!,$name:String!,$number:Int!){repository(owner:$owner,name:$name){issue(number:$number){id} issueTypes(first:50){nodes{id name}}}}",
        "-F", f"owner={owner}", "-F", f"name={name}", "-F", f"number={issue_number}",
    )
    repository_data = data["data"]["repository"]
    type_id = next(
        (node["id"] for node in repository_data["issueTypes"]["nodes"] if node["name"] == type_name),
        None,
    )
    if type_id is None:
        raise ValueError(f"Issue type {type_name!r} is not configured")
    gh_run(
        "api", "graphql",
        "-f", "query=mutation($issue:ID!,$type:ID!){updateIssueIssueType(input:{issueId:$issue,issueTypeId:$type}){issue{number}}}",
        "-F", f"issue={repository_data['issue']['id']}", "-F", f"type={type_id}",
    )


def list_monthly_issues(
    repository: str, state: str, title: str, limit: int
) -> list[dict[str, Any]]:
    issues = gh_json(
        "issue", "list", "--repo", repository, "--state", state,
        "--author", MONTHLY_ISSUE_AUTHOR, "--search", f'"{title}" in:title',
        "--json", "number,title,body,author", "--limit", str(limit),
    )
    return [
        issue for issue in issues
        if (author := issue.get("author"))
        and author.get("is_bot") is True
        and author.get("login") == MONTHLY_ISSUE_AUTHOR
    ]


def publish_monthly_report(
    repository: str,
    summary: dict[str, Any],
    run: dict[str, Any],
    reports_dir: Path,
    body_path: Path,
) -> int:
    month = run_month(str(run["createdAt"]))
    title = monthly_title(month)
    reports = [
        issue for issue in list_monthly_issues(repository, "open", MONTHLY_TITLE_PREFIX, 50)
        if issue["title"].startswith(MONTHLY_TITLE_PREFIX + " ")
    ]
    current = next((issue for issue in reports if issue["title"] == title), None)
    reopen_current = False
    if current is None:
        closed = list_monthly_issues(repository, "closed", title, 10)
        current = next((issue for issue in closed if issue["title"] == title), None)
        has_newer_open_report = any(issue["title"] > title for issue in reports)
        reopen_current = current is not None and not has_newer_open_report

    state = parse_monthly_state(current["body"] if current else None, month)
    state = merge_monthly_state(state, summary, run, reports_dir)
    body = render_monthly_report(
        state,
        int(summary.get("enabledShards", summary.get("enabledProjects", 0))),
    )
    body_path.parent.mkdir(parents=True, exist_ok=True)
    body_path.write_text(body, encoding="utf-8")

    if reopen_current:
        gh_run("issue", "reopen", str(current["number"]), "--repo", repository)

    if current is None:
        label_arguments = [argument for label in MONTHLY_LABELS for argument in ("--label", label)]
        url = gh_run(
            "issue", "create", "--repo", repository, "--title", title,
            "--body-file", str(body_path), *label_arguments,
        ).strip()
        number = int(url.rstrip("/").rsplit("/", 1)[1])
    else:
        number = int(current["number"])
        gh_run("issue", "edit", str(number), "--repo", repository, "--body-file", str(body_path))

    set_issue_type(repository, number, MONTHLY_ISSUE_TYPE)

    for issue in reports:
        if issue["title"] < title:
            gh_run(
                "issue", "close", str(issue["number"]), "--repo", repository,
                "--comment", f"Superseded by #{number}.",
            )
    return number


def main() -> int:
    parser = argparse.ArgumentParser()
    subparsers = parser.add_subparsers(dest="command", required=True)

    matrix_parser = subparsers.add_parser("matrix")
    matrix_parser.add_argument("--manifest", type=Path, required=True)
    matrix_parser.add_argument("--repository-root", type=Path, default=Path.cwd())
    matrix_parser.add_argument("--day", choices=("all", *WEEKDAYS), default="all")

    scheduled_day_parser = subparsers.add_parser("scheduled-day")
    scheduled_day_parser.add_argument("--created-at", required=True)

    config_parser = subparsers.add_parser("create-config")
    config_parser.add_argument("--manifest", type=Path, required=True)
    config_parser.add_argument("--module", required=True)
    config_parser.add_argument("--base-config", type=Path, required=True)
    config_parser.add_argument("--output-dir", type=Path, required=True)
    config_parser.add_argument("--repository-root", type=Path, default=Path.cwd())
    config_parser.add_argument("--compile-items", type=Path)

    solution_parser = subparsers.add_parser("create-solution")
    solution_parser.add_argument("--manifest", type=Path, required=True)
    solution_parser.add_argument("--module", required=True)
    solution_parser.add_argument("--output", type=Path, required=True)

    record_parser = subparsers.add_parser("record-module")
    record_parser.add_argument("--manifest", type=Path, required=True)
    record_parser.add_argument("--module", required=True)
    record_parser.add_argument("--artifact-dir", type=Path, required=True)
    record_parser.add_argument("--source-commit", required=True)
    record_parser.add_argument("--exit-code", type=int, required=True)
    record_parser.add_argument("--duration-seconds", type=int, required=True)
    record_parser.add_argument("--failure-reason")

    check_parser = subparsers.add_parser("check-module")
    check_parser.add_argument("--result", type=Path, required=True)

    aggregate_parser = subparsers.add_parser("aggregate")
    aggregate_parser.add_argument("--manifest", type=Path, required=True)
    aggregate_parser.add_argument("--artifacts-dir", type=Path, required=True)
    aggregate_parser.add_argument("--output-dir", type=Path, required=True)
    aggregate_parser.add_argument("--source-commit", required=True)
    aggregate_parser.add_argument("--day", choices=("all", *WEEKDAYS), default="all")
    aggregate_parser.add_argument("--run-attempt", type=int)

    prepare_parser = subparsers.add_parser("prepare-improver")
    prepare_parser.add_argument("--repository", required=True)
    prepare_parser.add_argument("--event-name", required=True)
    prepare_parser.add_argument("--event-path", type=Path, required=True)
    prepare_parser.add_argument("--output-dir", type=Path, required=True)

    monthly_parser = subparsers.add_parser("monthly-report")
    monthly_parser.add_argument("--repository", required=True)
    monthly_parser.add_argument("--reports-dir", type=Path, required=True)
    monthly_parser.add_argument("--run-id", type=int, required=True)
    monthly_parser.add_argument("--run-url", required=True)
    monthly_parser.add_argument("--created-at", required=True)
    monthly_parser.add_argument("--body-file", type=Path, required=True)

    args = parser.parse_args()
    try:
        if args.command == "matrix":
            manifest = load_manifest(args.manifest)
            print(
                json.dumps(
                    build_matrix(manifest, args.repository_root, args.day),
                    separators=(",", ":"),
                )
            )
            return 0

        if args.command == "scheduled-day":
            print(scheduled_run_day({"created_at": args.created_at}))
            return 0

        if args.command == "create-config":
            write_config(
                find_module(load_manifest(args.manifest), args.module),
                args.base_config, args.output_dir, args.repository_root, args.compile_items,
            )
            return 0

        if args.command == "create-solution":
            manifest = load_manifest(args.manifest)
            write_solution(find_module(manifest, args.module), args.output)
            return 0

        if args.command == "record-module":
            manifest = load_manifest(args.manifest)
            record_module(
                manifest,
                args.module,
                args.artifact_dir,
                args.source_commit,
                args.exit_code,
                args.duration_seconds,
                args.failure_reason,
            )
            return 0

        if args.command == "check-module":
            result = json.loads(args.result.read_text(encoding="utf-8"))
            return 0 if result.get("status") == "success" else 1

        if args.command == "aggregate":
            manifest = load_manifest(args.manifest)
            report = aggregate_results(
                manifest,
                args.artifacts_dir,
                args.output_dir,
                args.source_commit,
                args.day,
                run_attempt=args.run_attempt,
            )
            return 0 if report["complete"] else 1
        if args.command == "prepare-improver":
            event = json.loads(args.event_path.read_text(encoding="utf-8"))
            prepare_improver_input(
                args.repository, args.event_name, event, args.output_dir
            )
            return 0
        if args.command == "monthly-report":
            summary = json.loads(
                (args.reports_dir / "mutation-testing-summary.json").read_text(encoding="utf-8")
            )
            number = publish_monthly_report(
                args.repository,
                summary,
                {
                    "id": args.run_id,
                    "attempt": summary.get("runAttempt"),
                    "url": args.run_url,
                    "createdAt": args.created_at,
                },
                args.reports_dir,
                args.body_file,
            )
            print(f"Updated monthly report #{number}")
            return 0
    except subprocess.CalledProcessError as error:
        print(f"error: GitHub lookup failed (exit {error.returncode})", file=sys.stderr)
        return 1
    except subprocess.TimeoutExpired:
        print("error: GitHub lookup timed out", file=sys.stderr)
        return 1
    except (OSError, json.JSONDecodeError, TypeError, ValueError) as error:
        print(f"error: {error}", file=sys.stderr)
        return 1

    raise AssertionError(f"Unhandled command: {args.command}")


if __name__ == "__main__":
    raise SystemExit(main())
