#!/usr/bin/env python3
"""Check that each script test is invoked by a GitHub Actions workflow."""

import pathlib
import re
import sys

import yaml


ROOT = pathlib.Path(__file__).resolve().parents[2]


def unwired_tests(root: pathlib.Path) -> list[str]:
    scripts = root / ".github" / "scripts"
    workflows = root / ".github" / "workflows"
    tests = sorted(
        path.name
        for pattern in ("test_*.py", "test_*.ps1", "test-*.ps1")
        for path in scripts.glob(pattern)
    )
    commands = []
    for path in workflows.glob("*.yml"):
        workflow = yaml.safe_load(path.read_text(encoding="utf-8"))
        for job in (workflow.get("jobs") or {}).values():
            for step in job.get("steps", []):
                if isinstance(step.get("run"), str):
                    commands.append(step["run"])
    return [
        name for name in tests
        if not any(re.search(rf"(?<![\w.-]){re.escape(name)}(?![\w.-])", command) for command in commands)
    ]


if __name__ == "__main__":
    missing = unwired_tests(ROOT)
    if missing:
        print("Script tests without a workflow run step:", *missing, sep="\n  ", file=sys.stderr)
        sys.exit(1)
    print("All script tests are referenced in workflow run steps.")
