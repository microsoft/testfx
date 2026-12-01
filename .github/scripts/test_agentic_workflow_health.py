#!/usr/bin/env python3

import importlib.util
import pathlib
import re
import sys
import unittest
from datetime import datetime, timedelta, timezone
from unittest.mock import patch


SCRIPT_PATH = pathlib.Path(__file__).with_name("agentic_workflow_health.py")
SPEC = importlib.util.spec_from_file_location("agentic_workflow_health", SCRIPT_PATH)
assert SPEC is not None
assert SPEC.loader is not None
HEALTH = importlib.util.module_from_spec(SPEC)
sys.modules[SPEC.name] = HEALTH
SPEC.loader.exec_module(HEALTH)


class AgenticWorkflowHealthTests(unittest.TestCase):
    def _output(
        self,
        number: int,
        *,
        kind: str = "issue",
        state: str = "closed",
        state_reason: str | None = None,
        closed_at: str | None = "2026-11-21T00:00:00Z",
        expires_at: str | None = None,
        merged_at: str | None = None,
    ) -> dict:
        body = "<!-- gh-aw-workflow-id: sample -->"
        if expires_at:
            body += f"\n<!-- gh-aw-expires: {expires_at} -->"
        item = {
            "number": number,
            "title": f"Output {number}",
            "body": body,
            "html_url": f"https://github.test/owner/repo/issues/{number}",
            "state": state,
            "state_reason": state_reason,
            "created_at": "2026-11-20T00:00:00Z",
            "updated_at": "2026-11-21T00:00:00Z",
            "closed_at": closed_at,
            "comments": 0,
            "reactions": {"total_count": 0},
        }
        if kind == "pull_request":
            item["pull_request"] = {"merged_at": merged_at}
        return item

    def _collect(
        self,
        issues: list[dict],
        closures: dict[int, dict],
        discussions: list[dict] | None = None,
        job_health: bool = False,
        job_check_run_url: str | None = "https://api.github.test/repos/owner/repo/check-runs/98765",
    ) -> tuple[dict, list[list[str]]]:
        calls: list[list[str]] = []
        workflows_dir = SCRIPT_PATH.parent.parent / "workflows"

        def gh(args: list[str]):
            calls.append(args)
            if any("actions/workflows?per_page=100" in argument for argument in args):
                workflows = [{
                    "id": 1,
                    "path": ".github/workflows/sample.lock.yml",
                    "state": "active",
                }] if job_health else []
                return [{"workflows": workflows}]
            if "search/issues" in args:
                return [{"items": issues, "total_count": len(issues)}]
            if "graphql" in args:
                query = next(argument.removeprefix("query=") for argument in args if argument.startswith("query="))
                if "search(query:" in query:
                    return {
                        "data": {
                            "search": {
                                "nodes": discussions or [],
                                "pageInfo": {"hasNextPage": False, "endCursor": None},
                            }
                        }
                    }
                repository_nodes = {}
                for alias, item_kind, number in re.findall(
                    r"([ip]\d+): (issue|pullRequest)\(number: (\d+)\)", query
                ):
                    closure = closures.get(int(number), {})
                    node = {
                        "timelineItems": {
                            "nodes": [{"actor": closure["actor"]}] if closure.get("actor") else [],
                        }
                    }
                    if item_kind == "issue":
                        node["stateReason"] = closure.get("stateReason")
                        node["closedByPullRequestsReferences"] = {"nodes": closure.get("closing_prs", [])}
                    repository_nodes[alias] = node
                return {"data": {"repository": repository_nodes}}
            if any("/actions/workflows/sample.lock.yml/runs" in argument for argument in args):
                return {
                    "workflow_runs": [{
                        "id": 123,
                        "created_at": "2026-12-01T11:00:00Z",
                        "conclusion": "failure",
                        "html_url": "https://github.test/owner/repo/actions/runs/123",
                    }]
                }
            if any("/actions/runs/123/jobs" in argument for argument in args):
                return {
                    "jobs": [{
                        "id": 7,
                        "name": "agent",
                        "conclusion": "failure",
                        "check_run_url": job_check_run_url,
                        "steps": [{"name": "Run agent", "conclusion": "failure"}],
                    }]
                }
            if any("/check-runs/" in argument and "/annotations" in argument for argument in args):
                return [{
                    "annotation_level": "failure",
                    "message": "Agent invocation failed",
                }]
            raise AssertionError(f"Unexpected GitHub request: {args}")

        lock = HEALTH.LockWorkflow("sample", "sample.lock.yml", "Sample workflow")
        with patch.object(HEALTH, "discover_lock_workflows", return_value=[lock]):
            if job_health:
                now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)
                result = HEALTH.collect_job_health(gh, "owner/repo", workflows_dir, now)
            else:
                now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)
                result = HEALTH.collect_adoption(gh, "owner/repo", workflows_dir, now, 56)
        return result, calls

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
            "closed_by": "maintainer", "closed_by_type": "User",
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
        item["closed_by_type"] = "User"
        self.assertEqual("rejected", HEALTH.classify_outcome(item))

    def test_unmerged_pull_request_is_not_classified_as_rejected(self) -> None:
        item = {"state": "closed", "kind": "pull_request", "merged": False}

        self.assertEqual("closed_unmerged", HEALTH.classify_outcome(item))

    def test_job_annotations_use_check_run_id_not_actions_job_id(self) -> None:
        result, calls = self._collect([], {}, job_health=True)

        failed_job = result["failed_runs"][0]["failed_jobs"][0]
        annotation_request = next(
            argument
            for call in calls
            for argument in call
            if "/check-runs/" in argument and "/annotations" in argument
        )

        self.assertEqual(7, failed_job["id"])
        self.assertIn("/check-runs/98765/annotations", annotation_request)
        self.assertEqual(
            "https://api.github.test/repos/owner/repo/check-runs/98765",
            failed_job["check_run_url"],
        )
        self.assertEqual(["Agent invocation failed"], failed_job["annotations"])

    def test_missing_check_run_url_keeps_annotations_unknown(self) -> None:
        result, calls = self._collect([], {}, job_health=True, job_check_run_url=None)
        failed_job = result["failed_runs"][0]["failed_jobs"][0]

        self.assertIsNone(failed_job["annotations"])
        self.assertTrue(any("lacks check_run_url" in note for note in result["data_notes"]))
        self.assertFalse(any("/check-runs/" in argument for call in calls for argument in call))

    def test_expired_pull_requests_count_as_expired_but_merged_prs_remain_merged(self) -> None:
        expired = self._output(
            20,
            kind="pull_request",
            closed_at="2026-11-30T12:06:00Z",
            expires_at="2026-11-30T12:00:00Z",
        )
        merged = self._output(
            21,
            kind="pull_request",
            expires_at="2026-11-30T12:00:00Z",
            merged_at="2026-11-25T00:00:00Z",
        )
        closures = {
            20: {"actor": {"__typename": "Bot", "login": "github-actions[bot]"}},
            21: {"actor": {"__typename": "Bot", "login": "github-actions[bot]"}},
        }

        result, _ = self._collect([expired, merged], closures)
        outcomes = result["workflows"][0]["outcomes"]

        self.assertEqual(1, outcomes.get("expired", 0))
        self.assertEqual(1, outcomes.get("merged", 0))
        self.assertEqual(0, outcomes.get("closed_unmerged", 0))

    def test_automated_or_unknown_closers_are_unverified_for_both_issue_decisions(self) -> None:
        completed = self._output(30, state_reason="completed")
        not_planned = self._output(31, state_reason="not_planned")
        unknown_actor = self._output(32, state_reason="completed")
        closures = {
            30: {"stateReason": "COMPLETED", "actor": {"__typename": "Bot", "login": "review-app"}},
            31: {"stateReason": "NOT_PLANNED", "actor": {"__typename": "User", "login": "nohwnd-bot"}},
            32: {"stateReason": "COMPLETED", "actor": {"login": "unknown-type"}},
        }

        result, _ = self._collect([completed, not_planned, unknown_actor], closures)
        outcomes = result["workflows"][0]["outcomes"]

        self.assertEqual(2, outcomes.get("closed_unverified", 0))
        self.assertEqual(1, outcomes.get("not_planned_unverified", 0))
        self.assertEqual(0, result["workflows"][0]["decided_outputs"])

    def test_machine_user_published_outputs_are_discovered_and_attributed_by_marker(self) -> None:
        issue = self._output(40, state="open", closed_at=None)
        discussion = {
            "number": 41,
            "title": "Machine-published discussion",
            "body": "<!-- gh-aw-workflow-id: sample -->",
            "url": "https://github.test/owner/repo/discussions/41",
            "createdAt": "2026-11-20T00:00:00Z",
            "closed": False,
            "closedAt": None,
            "stateReason": None,
            "comments": {"totalCount": 0},
            "upvoteCount": 0,
            "reactions": {"totalCount": 0},
        }

        result, calls = self._collect([issue], {}, [discussion])
        issue_query = next(
            call[index + 1][2:]
            for call in calls
            for index, argument in enumerate(call[:-1])
            if argument == "-f" and call[index + 1].startswith("q=repo:")
        )
        discussion_query = next(
            call[index + 1][2:]
            for call in calls
            for index, argument in enumerate(call[:-1])
            if argument == "-f" and call[index + 1].startswith("q=repo:")
            and "graphql" in call
        )
        workflow = result["workflows"][0]

        self.assertIn("author:app/github-actions OR author:nohwnd-bot", issue_query)
        self.assertIn("author:app/github-actions OR author:nohwnd-bot", discussion_query)
        self.assertEqual(2, workflow["outputs"])
        self.assertEqual({"discussion": 1, "issue": 1}, workflow["outputs_by_kind"])
        self.assertEqual(2, workflow["outcomes"]["open"])

    def test_graphql_closure_reason_supplies_missing_search_reason(self) -> None:
        issue = self._output(50, state_reason=None)
        closure = {
            50: {
                "stateReason": "COMPLETED",
                "actor": {"__typename": "User", "login": "maintainer"},
            }
        }

        result, _ = self._collect([issue], closure)
        workflow = result["workflows"][0]

        self.assertEqual(1, workflow["outcomes"].get("completed", 0))
        self.assertEqual(1, workflow["decided_outputs"])
        self.assertEqual(1.0, workflow["decision_adoption_rate"])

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
