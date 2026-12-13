#!/usr/bin/env python3
"""Verify new agentic workflows assign native GitHub Issue Types safely."""

import pathlib
import re
import unittest

import yaml


WORKFLOW_ROOT = pathlib.Path(__file__).resolve().parents[1] / "workflows"
WORKFLOW_IDS = (
    "agent-job-health",
    "agentic-workflow-adoption",
    "instructions-janitor",
)


def load_workflow(workflow_id: str) -> tuple[dict, str]:
    text = (WORKFLOW_ROOT / f"{workflow_id}.md").read_text(encoding="utf-8")
    parts = re.split(r"(?m)^---[ \t]*\n", text, maxsplit=2)
    if len(parts) != 3 or parts[0]:
        raise AssertionError(f"Missing authored frontmatter: {workflow_id}")
    return yaml.safe_load(parts[1]), parts[2]


class AgenticWorkflowIssueTypeTests(unittest.TestCase):
    def test_agent_job_health_requires_an_id_to_type_each_created_issue(self) -> None:
        frontmatter, _ = load_workflow("agent-job-health")
        create_issue = frontmatter["safe-outputs"]["create-issue"]

        self.assertIs(
            create_issue.get("require-temporary-id"),
            True,
            "create_issue must reject requests that cannot be referenced by set_issue_type",
        )

    def test_created_issues_receive_the_native_task_type(self) -> None:
        for workflow_id in WORKFLOW_IDS:
            with self.subTest(workflow_id=workflow_id):
                frontmatter, prompt = load_workflow(workflow_id)
                outputs = frontmatter["safe-outputs"]
                create_issue = outputs["create-issue"]
                set_issue_type = outputs["set-issue-type"]

                self.assertEqual(["Task"], set_issue_type["allowed"])
                self.assertEqual(
                    create_issue["title-prefix"],
                    set_issue_type["required-title-prefix"],
                )
                self.assertTrue(
                    set(set_issue_type["required-labels"]).issubset(create_issue["labels"])
                )
                self.assertEqual(create_issue["max"] * 2, set_issue_type["max"])
                self.assertNotIn("Type", create_issue.get("allowed-fields", []))
                self.assertIn("temporary_id", prompt)
                self.assertIn("set_issue_type", prompt)
                self.assertIn('issue_type: "Task"', prompt)


if __name__ == "__main__":
    unittest.main()
