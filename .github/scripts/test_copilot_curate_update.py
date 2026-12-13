#!/usr/bin/env python3
"""Regression tests for the curation workflow's pull request labeling."""

import os
from pathlib import Path
import subprocess
import tempfile
import unittest

import yaml


ROOT = Path(__file__).resolve().parents[2]
WORKFLOW = Path(
    os.environ.get(
        "COPILOT_CURATE_WORKFLOW",
        ROOT / ".github" / "workflows" / "copilot-curate-update.yml",
    )
)
BASH = "bash"
if os.name == "nt":
    BASH = str(Path(os.environ["ProgramFiles"]) / "Git" / "bin" / "bash.exe")


class CurationPullRequestTests(unittest.TestCase):
    def setUp(self) -> None:
        self.workflow = yaml.safe_load(WORKFLOW.read_text(encoding="utf-8"))
        self.steps = self.workflow["jobs"]["update"]["steps"]

    def step(self, name: str) -> dict:
        matches = [step for step in self.steps if step.get("name") == name]
        self.assertEqual(1, len(matches), f"Expected one '{name}' step")
        return matches[0]

    def run_label_step(
        self, operation: str, failures: int = 0, error: str = ""
    ) -> tuple[subprocess.CompletedProcess, list[list[str]], list[str]]:
        script = self.step("Apply automation label")["run"]
        with tempfile.TemporaryDirectory(prefix="curate-label-tests-") as directory:
            root = Path(directory)
            trace = root / "calls"
            sleeps = root / "sleeps"
            gh = root / "gh"
            gh.write_text(
                """#!/usr/bin/env bash
set -eu
printf '%s\\t' "$GH_TOKEN" "$@" >> "$TRACE"
printf '\\n' >> "$TRACE"
attempt=$(wc -l < "$TRACE")
if (( attempt <= GH_FAILURES )); then
  printf '%s\\n' "$GH_ERROR" >&2
  exit 1
fi
""",
                encoding="utf-8",
            )
            gh.chmod(0o755)
            env = {
                key: value
                for key, value in os.environ.items()
                if not key.startswith(("GH_", "GITHUB_"))
                and key not in ("BASH_ENV", "ENV")
            }
            env.update(
                PATH=str(root) + os.pathsep + os.environ["PATH"],
                GH_TOKEN="repository-token",
                GITHUB_REPOSITORY="fixture/testfx",
                PR_NUMBER="91",
                PR_OPERATION=operation,
                GH_FAILURES=str(failures),
                GH_ERROR=error,
                TRACE=trace.as_posix(),
                SLEEPS=sleeps.as_posix(),
            )
            result = subprocess.run(
                [BASH, "-e", "-c", "sleep() { printf '%s\\n' \"$1\" >> \"$SLEEPS\"; }\n" + script],
                env=env,
                capture_output=True,
                text=True,
                timeout=30,
            )
            calls = [line.rstrip("\t").split("\t") for line in trace.read_text().splitlines()] if trace.exists() else []
            delays = sleeps.read_text().splitlines() if sleeps.exists() else []
            return result, calls, delays

    def test_fork_token_creates_pr_without_attempting_to_label_it(self) -> None:
        create = self.step("Create Pull Request")
        self.assertEqual("${{ secrets.BACKPORT_MACHINE_USER_PAT }}", create["with"]["token"])
        self.assertEqual("nohwnd-bot/testfx", create["with"]["push-to-fork"])
        self.assertNotIn("labels", create["with"], "The fork token cannot label the base repository PR")

    def test_pr_is_labeled_using_the_repository_token(self) -> None:
        create = self.step("Create Pull Request")
        label = self.step("Apply automation label")
        self.assertEqual("create-pr", create["id"])
        self.assertEqual("write", self.workflow["permissions"]["issues"])
        self.assertEqual("${{ steps.create-pr.outputs.pull-request-number != '' }}", label["if"])
        self.assertEqual("${{ github.token }}", label["env"]["GH_TOKEN"])
        self.assertEqual("${{ steps.create-pr.outputs.pull-request-number }}", label["env"]["PR_NUMBER"])
        self.assertEqual("${{ steps.create-pr.outputs.pull-request-operation }}", label["env"]["PR_OPERATION"])

        for operation in ("created", "updated", "none"):
            with self.subTest(operation=operation):
                result, calls, delays = self.run_label_step(operation)
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertEqual(
                    [[
                        "repository-token", "api", "--method", "POST",
                        "repos/fixture/testfx/issues/91/labels", "-f", "labels[]=type/automation",
                    ]],
                    calls,
                )
                self.assertEqual([], delays)

    def test_new_pr_eventual_consistency_is_retried(self) -> None:
        result, calls, delays = self.run_label_step(
            "created", 2, "gh: Could not resolve to a node (HTTP 422)"
        )
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(3, len(calls))
        self.assertEqual(["1", "2"], delays)

    def test_other_errors_and_exhausted_retries_fail_the_job(self) -> None:
        cases = (
            ("created", "gh: Must have admin rights to Repository. (HTTP 403)", 1, []),
            ("created", "gh: Validation failed (HTTP 422)", 1, []),
            ("updated", "gh: Could not resolve to a node (HTTP 422)", 1, []),
            ("created", "gh: Could not resolve to a node (HTTP 422)", 3, ["1", "2"]),
        )
        for operation, error, attempts, expected_delays in cases:
            with self.subTest(operation=operation, error=error, attempts=attempts):
                result, calls, delays = self.run_label_step(operation, 5, error)
                self.assertNotEqual(0, result.returncode)
                self.assertIn(error, result.stderr)
                self.assertEqual(attempts, len(calls))
                self.assertEqual(expected_delays, delays)


if __name__ == "__main__":
    unittest.main()
