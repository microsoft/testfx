#!/usr/bin/env python3

import pathlib
import tempfile
import unittest

from check_script_test_workflows import unwired_tests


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


if __name__ == "__main__":
    unittest.main()
