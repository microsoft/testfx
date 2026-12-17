#!/usr/bin/env python3

import pathlib
import tempfile
import unittest

import yaml

from check_script_test_workflows import ROOT, unwired_tests


class ScriptTestWorkflowTests(unittest.TestCase):
    def test_requires_run_steps_for_each_test_basename(self):
        with tempfile.TemporaryDirectory() as directory:
            root = pathlib.Path(directory)
            scripts = root / ".github/scripts"
            workflows = root / ".github/workflows"
            scripts.mkdir(parents=True)
            workflows.mkdir()
            for name in ("test_one.py", "test_two.ps1", "test-three.ps1"):
                (scripts / name).touch()
            (workflows / "checks.yml").write_text(
                """
on:
  pull_request:
    paths: ['.github/scripts/test_two.ps1']
jobs:
  check:
    steps:
      - run: python .github/scripts/test_one.py
      - run: pwsh .github/scripts/test-three.ps1.extra
""",
                encoding="utf-8",
            )
            self.assertEqual(["test-three.ps1", "test_two.ps1"], unwired_tests(root))
            (workflows / "checks.yml").write_text(
                """
jobs:
  check:
    steps:
      - run: |
          python .github/scripts/test_one.py
          pwsh .github/scripts/test_two.ps1
          pwsh .github/scripts/test-three.ps1
""",
                encoding="utf-8",
            )
            self.assertEqual([], unwired_tests(root))

    def test_action_pins_workflow_runs_new_suites_on_their_runners(self):
        workflow = yaml.safe_load(
            (ROOT / ".github/workflows/check-action-pins.yml").read_text(encoding="utf-8")
        )
        # PyYAML's YAML 1.1 parser treats the unquoted "on" key as True.
        for event in ("pull_request", "push"):
            paths = workflow[True][event]["paths"]
            self.assertIn(".github/scripts/test*.py", paths)
            self.assertIn(".github/scripts/test*.ps1", paths)
            self.assertIn(".github/scripts/report_test_traces.py", paths)
            self.assertIn("eng/buildxl/**", paths)
            for path in (
                "eng/pipelines/jobs/buildxl-linux.yml",
                "eng/pipelines/steps/build-linux-buildxl-pilot.yml",
                "eng/pipelines/steps/build-test-windows.yml",
            ):
                with self.subTest(event=event, path=path):
                    self.assertIn(path, paths)
        jobs = workflow["jobs"]
        self.assertEqual("ubuntu-latest", jobs["audit"]["runs-on"])
        commands = "\n".join(step.get("run", "") for step in jobs["audit"]["steps"])
        for name in (
            "test_check_script_test_workflows.py",
            "check_script_test_workflows.py",
            "test_gh_aw_history_footer.py",
            "test_report_test_traces.py",
        ):
            self.assertIn(f"python .github/scripts/{name}", commands)
        self.assertEqual("windows-latest", jobs["buildxl-contracts"]["runs-on"])
        commands = "\n".join(step.get("run", "") for step in jobs["buildxl-contracts"]["steps"])
        self.assertIn("check-action-pins-requirements.txt", commands)
        self.assertIn("python .github/scripts/test_buildxl_pipeline.py", commands)


if __name__ == "__main__":
    unittest.main()
