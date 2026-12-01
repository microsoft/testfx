#!/usr/bin/env python3
"""Prepare a bounded, rotating set of active instruction files for audit."""

from __future__ import annotations

import argparse
import fnmatch
import hashlib
import json
import sys
from pathlib import Path
from typing import Any

ROOT_FILES = ("AGENTS.md", "CONTRIBUTING.md", ".github/copilot-instructions.md")
SOURCE_GLOBS = (
    ".github/instructions/**/*.instructions.md",
    ".github/agents/**/*.agent.md",
    ".github/skills/**/SKILL.md",
    ".github/workflows/**/*.md",
)
EXCLUDED_FILES = (
    ".github/agents/build-perf.agent.md",
    ".github/agents/code-testing-builder.agent.md",
    ".github/agents/code-testing-fixer.agent.md",
    ".github/agents/code-testing-implementer.agent.md",
    ".github/agents/code-testing-linter.agent.md",
    ".github/agents/code-testing-planner.agent.md",
    ".github/agents/code-testing-researcher.agent.md",
    ".github/agents/code-testing-tester.agent.md",
    ".github/agents/test-quality-auditor.agent.md",
    ".github/agents/testability-migration.agent.md",
    ".github/instructions/copilot-curate.instructions.md",
)
EXCLUDED_SOURCE_GLOBS = (".github/agents/msbuild*.agent.md",)
MANAGED_BEGIN = "<!-- BEGIN gh-copilot-curate managed -->"
MANAGED_END = "<!-- END gh-copilot-curate managed -->"
DEFAULT_BATCH_SIZE = 5
DEFAULT_MAX_BATCH_BYTES = 75_000
DEFAULT_MAX_DOCUMENT_BYTES = 75_000


def _relative_path(root: Path, path: Path) -> str:
    return path.relative_to(root).as_posix()


def discover_sources(root: Path) -> list[Path]:
    candidates = {root / name for name in ROOT_FILES if (root / name).is_file()}
    for pattern in SOURCE_GLOBS:
        candidates.update(path for path in root.glob(pattern) if path.is_file())
    return sorted(
        (
            path
            for path in candidates
            if _relative_path(root, path) not in EXCLUDED_FILES
            and not any(
                fnmatch.fnmatchcase(_relative_path(root, path), pattern)
                for pattern in EXCLUDED_SOURCE_GLOBS
            )
        ),
        key=lambda path: _relative_path(root, path),
    )


def remove_managed_section(content: str, path: str) -> str:
    begin_count = content.count(MANAGED_BEGIN)
    end_count = content.count(MANAGED_END)
    if begin_count != end_count or begin_count > 1:
        raise ValueError(f"{path}: malformed or repeated gh-copilot-curate managed markers")
    if begin_count == 0:
        return content
    start = content.index(MANAGED_BEGIN)
    end = content.index(MANAGED_END, start) + len(MANAGED_END)
    return content[:start] + "<!-- gh-copilot-curate managed section omitted -->" + content[end:]


def collect_audit(
    root: Path,
    run_number: int,
    batch_size: int = DEFAULT_BATCH_SIZE,
    max_batch_bytes: int = DEFAULT_MAX_BATCH_BYTES,
    max_document_bytes: int = DEFAULT_MAX_DOCUMENT_BYTES,
) -> dict[str, Any]:
    if run_number < 1:
        raise ValueError("run_number must be at least 1")
    if batch_size < 1 or max_batch_bytes < 1 or max_document_bytes < 1:
        raise ValueError("batch and byte limits must be positive")
    if max_document_bytes > max_batch_bytes:
        raise ValueError("max_document_bytes cannot exceed max_batch_bytes")

    sources = discover_sources(root)
    if not sources:
        raise ValueError(f"no instruction sources found under {root}")

    inventory = []
    documents = {}
    notes = []
    for path in sources:
        relative = _relative_path(root, path)
        raw = path.read_bytes()
        try:
            content = raw.decode("utf-8")
        except UnicodeDecodeError as error:
            raise ValueError(f"{relative}: instruction file is not valid UTF-8") from error
        inventory.append({
            "path": relative,
            "bytes": len(raw),
            "sha256": hashlib.sha256(raw).hexdigest(),
        })
        if len(raw) > max_document_bytes:
            notes.append(f"{relative} omitted: {len(raw)} bytes exceeds the per-document limit.")
            continue
        documents[path] = (raw, content)

    batches: list[list[Path]] = []
    current_batch: list[Path] = []
    current_batch_bytes = 0
    for path in sources:
        document = documents.get(path)
        if document is None:
            continue
        raw, _ = document
        if current_batch and (
            len(current_batch) >= batch_size
            or current_batch_bytes + len(raw) > max_batch_bytes
        ):
            batches.append(current_batch)
            current_batch = []
            current_batch_bytes = 0
        current_batch.append(path)
        current_batch_bytes += len(raw)
    if current_batch:
        batches.append(current_batch)

    selected_batch = batches[(run_number - 1) % len(batches)] if batches else []
    selected_paths = set(selected_batch)
    for path in sources:
        if path in documents and path not in selected_paths:
            relative = _relative_path(root, path)
            notes.append(f"{relative} deferred: assigned to another rotation batch.")

    selected = []
    total_bytes = 0
    for path in selected_batch:
        raw, content = documents[path]
        relative = _relative_path(root, path)
        selected.append({
            "path": relative,
            "bytes": len(raw),
            "sha256": hashlib.sha256(raw).hexdigest(),
            "content": remove_managed_section(content, relative),
        })
        total_bytes += len(raw)

    if not selected:
        raise ValueError("no instruction sources fit the configured audit limits")

    return {
        "run_number": run_number,
        "batch_size_limit": batch_size,
        "batch_bytes_limit": max_batch_bytes,
        "selected_bytes": total_bytes,
        "selected": selected,
        "inventory": inventory,
        "data_notes": notes,
        "scope": {
            "includes": list(ROOT_FILES) + list(SOURCE_GLOBS),
            "excludes": [
                ".agents/skills/** (curated/repository-owned content has its own curation process)",
                ".github/instructions/copilot-curate.instructions.md (curation-managed)",
                *[
                    f"{path} (curated agent)"
                    for path in EXCLUDED_FILES
                    if path.startswith(".github/agents/")
                ],
                *[
                    f"{pattern} (curated agent)"
                    for pattern in EXCLUDED_SOURCE_GLOBS
                ],
                "generated *.lock.yml files",
            ],
        },
    }


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--repository-root", type=Path, default=Path("."))
    parser.add_argument("--run-number", type=int, required=True)
    parser.add_argument("--output-dir", type=Path, required=True)
    parser.add_argument("--batch-size", type=int, default=DEFAULT_BATCH_SIZE)
    parser.add_argument("--max-batch-bytes", type=int, default=DEFAULT_MAX_BATCH_BYTES)
    parser.add_argument("--max-document-bytes", type=int, default=DEFAULT_MAX_DOCUMENT_BYTES)
    args = parser.parse_args(argv)
    try:
        data = collect_audit(
            args.repository_root,
            args.run_number,
            args.batch_size,
            args.max_batch_bytes,
            args.max_document_bytes,
        )
    except (OSError, ValueError) as error:
        print(f"error: {error}", file=sys.stderr)
        return 1

    args.output_dir.mkdir(parents=True, exist_ok=True)
    output = args.output_dir / "instructions-janitor.json"
    output.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"Wrote {output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
