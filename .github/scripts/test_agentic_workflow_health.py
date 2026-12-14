#!/usr/bin/env python3

import importlib.util
import io
import json
import pathlib
import re
import sys
import unittest
import zipfile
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
            "user": {"login": "github-actions[bot]"},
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
        workflow_crons: list[str] | None = None,
        workflow_created_at: str = "2026-11-01T00:00:00Z",
        days: int = 56,
        job_runs: list[dict] | None = None,
        job_rows: list[dict] | None = None,
        completion_artifacts: list[dict] | None = None,
        completion_archive: bytes | Exception | None = None,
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
                    "created_at": workflow_created_at,
                }] if job_health else []
                return [{"workflows": workflows}]
            if "search/issues" in args:
                query = next(argument for argument in args if argument.startswith("q="))
                login = "nohwnd-bot" if "author:nohwnd-bot" in query else "github-actions[bot]"
                matching = [issue for issue in issues if issue["user"]["login"] == login]
                return [{"items": matching, "total_count": len(matching)}]
            if "graphql" in args:
                query = next(argument.removeprefix("query=") for argument in args if argument.startswith("query="))
                if "search(query:" in query:
                    search = next(argument for argument in args if argument.startswith("q="))
                    login = "nohwnd-bot" if "author:nohwnd-bot" in search else "github-actions[bot]"
                    return {
                        "data": {
                            "search": {
                                "nodes": [
                                    discussion for discussion in discussions or []
                                    if (discussion.get("author") or {}).get("login", "github-actions[bot]") == login
                                ],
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
                    "workflow_runs": job_runs if job_runs is not None else [
                        {
                            "id": 123,
                            "created_at": "2026-12-01T11:00:00Z",
                            "conclusion": "failure",
                            "html_url": "https://github.test/owner/repo/actions/runs/123",
                        }
                    ]
                }
            if any("/actions/runs/123/jobs" in argument for argument in args):
                return {
                    "jobs": job_rows if job_rows is not None else [{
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
            if any("/actions/runs/123/artifacts" in argument for argument in args):
                return {"artifacts": completion_artifacts or []}
            raise AssertionError(f"Unexpected GitHub request: {args}")

        def download(args: list[str]) -> bytes:
            calls.append(args)
            self.assertEqual(["api", "repos/owner/repo/actions/artifacts/567/zip"], args)
            if isinstance(completion_archive, Exception):
                raise completion_archive
            assert completion_archive is not None
            return completion_archive

        lock = HEALTH.LockWorkflow("sample", "sample.lock.yml", "Sample workflow", workflow_crons or [])
        with (
            patch.object(HEALTH, "discover_lock_workflows", return_value=[lock]),
            patch.object(HEALTH, "run_gh_bytes", side_effect=download, create=True),
        ):
            if job_health:
                now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)
                result = HEALTH.collect_job_health(gh, "owner/repo", workflows_dir, now)
            else:
                now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)
                result = HEALTH.collect_adoption(gh, "owner/repo", workflows_dir, now, days)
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

    def test_weekly_heartbeat_uses_two_expected_fires_outside_the_seven_day_window(self) -> None:
        now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)
        heartbeat = HEALTH.evaluate_heartbeat(
            ["0 9 * * 3"],
            [],
            "active",
            now,
            datetime(2026, 1, 1, tzinfo=timezone.utc),
        )

        self.assertEqual("missed", heartbeat["status"])
        self.assertEqual(1, heartbeat["expected_fires_7d"])
        self.assertEqual(2, heartbeat["expected_fires"])
        self.assertEqual(2, heartbeat["missing_fires"])
        self.assertEqual("2026-11-17T12:00:00+00:00", heartbeat["history_start"])

    def test_new_workflow_heartbeat_starts_at_registration_and_waits_for_two_fires(self) -> None:
        now = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)
        heartbeat = HEALTH.evaluate_heartbeat(
            ["0 1 * * *"],
            [{"event": "schedule", "created_at": "2026-12-01T01:00:00Z"}],
            "active",
            now,
            datetime(2026, 11, 30, 12, tzinfo=timezone.utc),
        )

        self.assertEqual("insufficient_history", heartbeat["status"])
        self.assertEqual(1, heartbeat["expected_fires"])
        self.assertEqual(1, heartbeat["scheduled_runs"])
        self.assertEqual(0, heartbeat["missing_fires"])

    def test_grace_period_run_does_not_cover_older_missed_fires(self) -> None:
        now = datetime(2026, 12, 1, 5, 6, tzinfo=timezone.utc)
        heartbeat = HEALTH.evaluate_heartbeat(
            ["7 4 * * *"],
            [
                {"event": "schedule", "created_at": "2026-11-29T04:07:00Z"},
                {"event": "schedule", "created_at": "2026-11-30T04:07:00Z"},
                {"event": "schedule", "created_at": "2026-12-01T04:07:00Z"},
                {"event": "schedule", "created_at": "2026-11-30T23:06:00Z"},
            ],
            "active",
            now,
            datetime(2026, 1, 1, tzinfo=timezone.utc),
        )

        self.assertEqual("missed", heartbeat["status"])
        self.assertEqual(6, heartbeat["expected_fires_7d"])
        self.assertEqual(2, heartbeat["scheduled_runs_7d"])
        self.assertEqual(4, heartbeat["missing_fires"])
        self.assertEqual("2026-11-30T23:06:00+00:00", heartbeat["history_end"])

    def test_job_health_fetches_runs_for_the_cadence_aware_history_window(self) -> None:
        _, calls = self._collect(
            [],
            {},
            job_health=True,
            workflow_crons=["0 9 1 * *"],
            workflow_created_at="2026-01-01T00:00:00Z",
        )
        runs_request = next(
            call for call in calls
            if any("/actions/workflows/sample.lock.yml/runs" in argument for argument in call)
        )

        self.assertIn("created=>=2026-08-11T12:00:00Z", runs_request)

    def test_long_heartbeat_history_does_not_expand_seven_day_run_comparisons(self) -> None:
        runs = [
            {"id": 1, "created_at": "2026-08-12T09:00:00Z", "conclusion": "failure"},
            {"id": 2, "created_at": "2026-11-10T09:00:00Z", "conclusion": "failure"},
            {"id": 3, "created_at": "2026-11-20T09:00:00Z", "conclusion": "success"},
            {"id": 4, "created_at": "2026-11-25T09:00:00Z", "conclusion": "success"},
        ]

        result, _ = self._collect(
            [],
            {},
            job_health=True,
            workflow_crons=["0 9 1 * *"],
            workflow_created_at="2026-01-01T00:00:00Z",
            job_runs=runs,
        )

        workflow = result["workflows"][0]
        self.assertEqual(1, workflow["current_7d"]["counted_runs"])
        self.assertEqual(1, workflow["previous_7d"]["counted_runs"])
        self.assertEqual(1, workflow["previous_7d"]["conclusions"]["success"])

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

    def test_job_health_retains_unclassified_failures_and_explains_the_unknown_cause(self) -> None:
        job_runs = [
            {
                "id": run_id,
                "created_at": f"2026-12-01T11:{minute:02d}:00Z",
                "conclusion": "failure",
                "html_url": f"https://github.test/owner/repo/actions/runs/{run_id}",
            }
            for run_id, minute in ((123, 0), (124, 1), (125, 2))
        ]
        classified_job = {
            "id": 8,
            "phase": "agent",
            "name": "agent",
            "failed_steps": ["Run agent"],
            "check_run_url": None,
        }
        with patch.object(
            HEALTH,
            "fetch_failed_jobs",
            side_effect=[[], HEALTH.GitHubError("job listing unavailable"), [classified_job]],
        ):
            result, _ = self._collect([], {}, job_health=True, job_runs=job_runs)

        self.assertEqual("degraded", result["overall"]["health_status"])
        failed_runs = {run["run_id"]: run for run in result["failed_runs"]}
        self.assertEqual({123, 124, 125}, set(failed_runs))
        self.assertEqual([], failed_runs[123]["failed_jobs"])
        self.assertIsNone(failed_runs[124]["failed_jobs"])
        self.assertEqual("agent", failed_runs[125]["failed_jobs"][0]["phase"])
        self.assertEqual(3, result["workflows"][0]["current_7d"]["failed_runs"])
        self.assertEqual(
            [("agent", "Run agent", 1)],
            [(cluster["phase"], cluster["signature"], cluster["count"]) for cluster in result["failure_clusters"]],
        )
        self.assertIn(
            "2 failed run(s) have no failed-job details and are excluded from failure clusters. "
            "Inspect Actions run pages for workflow-level annotations such as expired approvals.",
            result["data_notes"],
        )

    def test_completion_wrapper_does_not_duplicate_a_primary_job_failure(self) -> None:
        rows = [
            {"id": 7, "name": "agent", "conclusion": "failure",
             "steps": [{"name": "Start MCP Gateway", "conclusion": "failure"}]},
            {"id": 8, "name": "conclusion", "conclusion": "failure",
             "steps": [{"name": "Handle agent failure", "conclusion": "failure"}]},
        ]
        result, calls = self._collect([], {}, job_health=True, job_rows=rows)

        self.assertEqual(2, len(result["failed_runs"][0]["failed_jobs"]))
        self.assertEqual(
            [("agent", "Start MCP Gateway")],
            [(cluster["phase"], cluster["signature"]) for cluster in result["failure_clusters"]],
        )
        self.assertFalse(any("/artifacts" in argument for call in calls for argument in call))

    def test_completion_reason_is_bound_to_the_failed_run_and_optional(self) -> None:
        def make_archive(reason: str) -> bytes:
            payload = io.BytesIO()
            with zipfile.ZipFile(payload, mode="w") as archive:
                archive.writestr("agent_output.json", json.dumps({
                    "items": [{"type": "report_incomplete", "reason": reason,
                               "details": "Do not forward these details."}],
                }))
            return payload.getvalue()

        valid_reason = "Required input was unavailable. Caf\u00e9 \U0001f680."
        body = make_archive(f"  {valid_reason}\n")
        sha = "a" * 40
        run = {
            "id": 123, "created_at": "2026-12-01T11:00:00Z", "conclusion": "failure",
            "html_url": "https://github.test/owner/repo/actions/runs/123",
            "head_sha": sha, "run_attempt": 1,
        }
        rows = [
            {"id": 8, "name": "conclusion", "conclusion": "failure",
             "steps": [{"name": "Handle agent failure", "conclusion": "failure"}]},
        ]
        artifact = {
            "id": 567, "name": "agent-output-fallback", "expired": False, "size_in_bytes": len(body),
            "workflow_run": {"id": 123, "head_sha": sha},
        }
        for label, attempt, candidate, content, expected in (
            ("valid Unicode", 1, artifact, body, valid_reason),
            ("missing", 1, None, None, None),
            ("wrong run", 1, {**artifact, "workflow_run": {"id": 124, "head_sha": sha}}, None, None),
            ("wrong SHA", 1, {**artifact, "workflow_run": {"id": 123, "head_sha": "b" * 40}}, None, None),
            ("rerun", 2, artifact, None, None),
            ("expired", 1, {**artifact, "expired": True}, None, None),
            ("invalid ZIP", 1, artifact, b"not a ZIP", None),
            ("download error", 1, artifact, HEALTH.GitHubError("Do not forward the signed URL."), None),
            ("unpaired high surrogate", 1, artifact, make_archive("Invalid \ud800."), None),
            ("unpaired low surrogate after limit", 1, artifact, make_archive("x" * 300 + "\udc00"), None),
        ):
            with self.subTest(label=label):
                result, calls = self._collect(
                    [], {}, job_health=True, job_runs=[{**run, "run_attempt": attempt}], job_rows=rows,
                    completion_artifacts=[candidate] if candidate else [], completion_archive=content,
                )
                self.assertEqual(expected, result["failed_runs"][0].get("reported_incomplete_reason"))
                self.assertEqual([], result["failure_clusters"])
                self.assertEqual("degraded", result["overall"]["health_status"])
                report = json.dumps(result, ensure_ascii=False).encode("utf-8")
                self.assertNotIn(b"Do not forward these details.", report)
                self.assertNotIn(b"Do not forward the signed URL.", report)
                self.assertEqual(content is not None, any(argument.endswith("/zip") for call in calls for argument in call))
                self.assertEqual(attempt == 1, any("/runs/123/artifacts?" in argument for call in calls for argument in call))
                self.assertEqual(
                    expected is None,
                    any(note.startswith("Incomplete reason for run 123 is unknown:") for note in result["data_notes"]),
                )

    def test_failure_annotations_are_scoped_to_job_cluster_and_runs_count_once_per_key(self) -> None:
        run = {
            "workflow_id": "sample",
            "run_id": 123,
            "url": "https://github.test/owner/repo/actions/runs/123",
            "event": "push",
            "created_at": "2026-12-01T11:00:00Z",
            "conclusion": "failure",
            "failed_jobs": [
                {
                    "phase": "agent",
                    "name": "agent",
                    "failed_steps": ["Run agent"],
                    "annotations": ["Agent diagnostic one", "Agent diagnostic two"],
                },
                {
                    "phase": "activation",
                    "name": "activation",
                    "failed_steps": ["Set up agent"],
                    "annotations": ["Activation diagnostic"],
                },
                {
                    "phase": "agent",
                    "name": "agent retry",
                    "failed_steps": ["Run agent"],
                    "annotations": ["Agent diagnostic three", "Agent diagnostic four"],
                },
            ],
        }

        clusters = HEALTH.cluster_failures([run])
        clusters_by_phase = {cluster["phase"]: cluster for cluster in clusters}

        self.assertEqual({"agent", "activation"}, set(clusters_by_phase))
        self.assertEqual(1, clusters_by_phase["agent"]["count"])
        self.assertEqual(1, clusters_by_phase["activation"]["count"])
        self.assertEqual(
            ["Agent diagnostic one", "Agent diagnostic two", "Agent diagnostic three"],
            clusters_by_phase["agent"]["sample_messages"],
        )
        self.assertEqual(
            ["Activation diagnostic"],
            clusters_by_phase["activation"]["sample_messages"],
        )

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
        machine_issue = self._output(42, state="open", closed_at=None)
        machine_issue["user"]["login"] = "nohwnd-bot"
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
            "author": {"login": "nohwnd-bot"},
        }

        result, calls = self._collect([issue, machine_issue], {}, [discussion])
        issue_queries = [
            call[index + 1][2:]
            for call in calls
            for index, argument in enumerate(call[:-1])
            if argument == "-f" and call[index + 1].startswith("q=repo:")
            and "search/issues" in call
        ]
        discussion_queries = [
            call[index + 1][2:]
            for call in calls
            for index, argument in enumerate(call[:-1])
            if argument == "-f" and call[index + 1].startswith("q=repo:")
            and "graphql" in call
        ]
        workflow = result["workflows"][0]

        expected = {
            "repo:owner/repo author:app/github-actions created:>=2026-10-06",
            "repo:owner/repo author:nohwnd-bot created:>=2026-10-06",
        }
        self.assertEqual(expected, set(issue_queries))
        self.assertEqual(expected, set(discussion_queries))
        self.assertEqual(3, workflow["outputs"])
        self.assertEqual({"discussion": 1, "issue": 2}, workflow["outputs_by_kind"])
        self.assertEqual(3, workflow["outcomes"]["open"])

    def test_adoption_filters_issues_prs_and_discussions_to_exact_time_window(self) -> None:
        older_issue = self._output(60, state_reason="completed")
        older_issue["created_at"] = "2026-11-20T11:59:59Z"
        start_issue = self._output(61, state_reason="completed")
        start_issue["created_at"] = "2026-11-20T12:00:00Z"
        merged_pr = self._output(62, kind="pull_request", merged_at="2026-11-30T00:00:00Z")
        merged_pr["created_at"] = "2026-11-21T00:00:00Z"
        now_issue = self._output(63, state_reason="not_planned")
        now_issue["created_at"] = "2026-12-01T12:00:00Z"
        in_window_issue = self._output(68, state_reason="not_planned")
        in_window_issue["created_at"] = "2026-11-25T00:00:00Z"
        future_pr = self._output(64, kind="pull_request", merged_at="2026-12-01T12:00:01Z")
        future_pr["created_at"] = "2026-12-01T12:00:01Z"

        def discussion(number: int, created_at: str, *, closed: bool = False) -> dict:
            return {
                "number": number,
                "title": f"Discussion {number}",
                "body": "<!-- gh-aw-workflow-id: sample -->",
                "url": f"https://github.test/owner/repo/discussions/{number}",
                "createdAt": created_at,
                "closed": closed,
                "closedAt": created_at if closed else None,
                "stateReason": "RESOLVED" if closed else None,
                "comments": {"totalCount": 0},
                "upvoteCount": 0,
                "reactions": {"totalCount": 0},
            }

        older_discussion = discussion(65, "2026-11-20T11:59:59Z")
        start_discussion = discussion(66, "2026-11-20T12:00:00Z")
        now_discussion = discussion(67, "2026-12-01T12:00:00Z", closed=True)
        future_discussion = discussion(69, "2026-12-01T12:00:01Z")
        closures = {
            60: {"stateReason": "COMPLETED", "actor": {"__typename": "User", "login": "maintainer"}},
            61: {"stateReason": "COMPLETED", "actor": {"__typename": "User", "login": "maintainer"}},
            63: {"stateReason": "NOT_PLANNED", "actor": {"__typename": "User", "login": "maintainer"}},
            68: {"stateReason": "NOT_PLANNED", "actor": {"__typename": "User", "login": "maintainer"}},
        }

        result, _ = self._collect(
            [older_issue, start_issue, merged_pr, now_issue, in_window_issue, future_pr],
            closures,
            [older_discussion, start_discussion, now_discussion, future_discussion],
            days=11,
        )
        workflow = result["workflows"][0]

        self.assertEqual(6, workflow["outputs"])
        self.assertEqual({"discussion": 2, "issue": 3, "pull_request": 1}, workflow["outputs_by_kind"])
        self.assertEqual(
            {
                "completed": 1,
                "merged": 1,
                "open": 1,
                "rejected": 2,
                "resolved_discussion": 1,
            },
            workflow["outcomes"],
        )
        self.assertEqual(4, workflow["decided_outputs"])
        self.assertEqual(0.5, workflow["decision_adoption_rate"])
        self.assertEqual(["insufficient_decisions"], workflow["signals"])
        sampled_numbers = {sample["number"] for sample in workflow["sample_outputs"]}
        self.assertIn(61, sampled_numbers)
        self.assertTrue(sampled_numbers.issubset({61, 62, 63, 66, 67, 68}))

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
            "app/github-actions",
        )

        self.assertEqual([], discussions)
        self.assertTrue(truncated)
        self.assertEqual(HEALTH.MAX_DISCUSSION_PAGES, len(calls))


if __name__ == "__main__":
    unittest.main()
