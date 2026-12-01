#!/usr/bin/env python3

import importlib.util
import pathlib
import sys
import unittest
from datetime import datetime, timedelta, timezone


SCRIPT_PATH = pathlib.Path(__file__).with_name("agentic_workflow_health.py")
SPEC = importlib.util.spec_from_file_location("agentic_workflow_health", SCRIPT_PATH)
assert SPEC is not None
assert SPEC.loader is not None
HEALTH = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = HEALTH
SPEC.loader.exec_module(HEALTH)


class AgenticWorkflowHealthTests(unittest.TestCase):
    def test_summarize_window_excludes_in_progress_runs_from_failure_rate(self) -> None:
        summary = HEALTH.summarize_window([
            {"conclusion": "success"},
            {"conclusion": "failure"},
            {"status": "in_progress"},
        ])

        self.assertEqual(2, summary["counted_runs"])
        self.assertEqual(1, summary["failed_runs"])
        self.assertEqual(0.5, summary["failure_rate"])
        self.assertEqual({"failure": 1, "in_progress": 1, "success": 1}, summary["conclusions"])

    def test_disabled_schedule_is_not_misreported_as_a_missed_heartbeat(self) -> None:
        now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)
        heartbeat = HEALTH.evaluate_heartbeat(
            ["0 9 * * *"],
            [],
            "disabled_manually",
            now,
        )

        self.assertEqual("disabled", heartbeat["status"])
        self.assertEqual(0, heartbeat["scheduled_runs_7d"])
        self.assertGreater(heartbeat["expected_fires_7d"], 0)

    def test_completed_issue_requires_a_known_human_closer(self) -> None:
        human_closed = {
            "state": "closed", "kind": "issue", "state_reason": "completed",
            "closed_by": "maintainer",
        }
        bot_closed = {**human_closed, "closed_by": "github-actions[bot]"}
        missing_closer = {**human_closed, "closed_by": None}

        self.assertEqual("completed", HEALTH.classify_outcome(human_closed))
        self.assertEqual("closed_unverified", HEALTH.classify_outcome(bot_closed))
        self.assertEqual("closed_unverified", HEALTH.classify_outcome(missing_closer))

    def test_expiry_requires_both_the_marker_and_a_bot_closure_after_deadline(self) -> None:
        item = {
            "state": "closed", "kind": "issue", "state_reason": "not_planned",
            "closed_by": "github-actions[bot]",
            "expires_at": "2026-11-30T12:00:00Z",
            "closed_at": "2026-11-30T12:04:00Z",
        }

        self.assertEqual("expired", HEALTH.classify_outcome(item))
        item["closed_at"] = "2026-11-30T11:00:00Z"
        self.assertEqual("not_planned_unverified", HEALTH.classify_outcome(item))
        item["closed_by"] = "maintainer"
        self.assertEqual("rejected", HEALTH.classify_outcome(item))

    def test_unmerged_pull_request_is_not_classified_as_rejected(self) -> None:
        item = {"state": "closed", "kind": "pull_request", "merged": False}

        self.assertEqual("closed_unmerged", HEALTH.classify_outcome(item))

    def test_discussion_close_reasons_are_not_misclassified_as_adoption(self) -> None:
        expected_outcomes = {
            "DUPLICATE": "superseded",
            "OUTDATED": "superseded",
            "RESOLVED": "resolved_discussion",
        }

        for reason, expected in expected_outcomes.items():
            with self.subTest(reason=reason):
                self.assertEqual(
                    expected,
                    HEALTH.classify_outcome({
                        "state": "closed",
                        "kind": "discussion",
                        "state_reason": reason,
                    }),
                )

    def test_adoption_signals_require_a_minimum_decision_sample(self) -> None:
        now = datetime(2026, 12, 1, tzinfo=timezone.utc)
        five_outputs = [
            {
                "workflow_id": "sample",
                "outcome": "completed" if index < 2 else "rejected",
                "kind": "issue",
                "created_at": "2026-11-20T00:00:00Z",
                "closed_at": "2026-11-21T00:00:00Z",
                "number": index + 1,
                "title": f"Output {index + 1}",
                "url": f"https://example.test/issues/{index + 1}",
                "comments": 0,
                "reactions": 0,
                "closing_prs": [],
                "days_since_update": 0,
            }
            for index in range(5)
        ]
        small_sample = five_outputs[:4]

        five = HEALTH.summarize_outputs(five_outputs, {}, now)[0]
        four = HEALTH.summarize_outputs(small_sample, {}, now)[0]
        no_outputs = HEALTH.summarize_outputs([], {"sample": {"successful_runs": 10}}, now)[0]

        self.assertEqual(0.4, five["decision_adoption_rate"])
        self.assertEqual(["low_adoption"], five["signals"])
        self.assertEqual(0.5, four["decision_adoption_rate"])
        self.assertEqual(["insufficient_decisions"], four["signals"])
        self.assertEqual([], no_outputs["signals"])

    def test_graphql_partial_errors_are_not_treated_as_complete_data(self) -> None:
        with self.assertRaises(HEALTH.GitHubError):
            HEALTH.require_graphql_data(
                {"data": {"repository": {}}, "errors": [{"message": "partial failure"}]},
                "test query",
            )

    def test_discussion_pagination_reports_truncation_at_the_limit(self) -> None:
        calls = []

        def gh(args):
            calls.append(args)
            return {
                "data": {
                    "search": {
                        "nodes": [],
                        "pageInfo": {"hasNextPage": True, "endCursor": f"cursor-{len(calls)}"},
                    }
                }
            }

        discussions, truncated = HEALTH.fetch_discussions(
            gh,
            "owner/repo",
            datetime.now(timezone.utc) - timedelta(days=1),
        )

        self.assertEqual([], discussions)
        self.assertTrue(truncated)
        self.assertEqual(HEALTH.MAX_DISCUSSION_PAGES, len(calls))


if __name__ == "__main__":
    unittest.main()
