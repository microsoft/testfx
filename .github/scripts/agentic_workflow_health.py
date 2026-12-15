#!/usr/bin/env python3
"""Deterministic data collectors for agentic-workflow health and adoption reports.

The agentic workflows `agent-job-health.md` and `agentic-workflow-adoption.md` run
these collectors in trusted pre-agent steps. The agent only interprets the JSON
written here; it never queries GitHub itself.

Subcommands:
  job-health  Run outcomes, failing jobs/steps, schedule heartbeats, and
              week-over-week trends for every compiled agentic workflow.
  adoption    Lifecycle observations for outputs attributed to agentic
              workflows. This is not a measure of operational value.

Runtime contract: required GitHub data that cannot be fetched fails the step
(authentication failures always do). Optional enrichment that cannot be fetched
is reported as unknown in `data_notes`, never as zero.
"""

from __future__ import annotations

import argparse
import io
import json
import re
import statistics
import subprocess
import sys
import zipfile
import zlib
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from datetime import datetime, timedelta, timezone
from pathlib import Path
from typing import Any, Callable, Iterable
from urllib.parse import urlsplit

FAILED_CONCLUSIONS = frozenset({"failure", "timed_out", "startup_failure"})
COUNTED_CONCLUSIONS = FAILED_CONCLUSIONS | {"success"}
KNOWN_PHASES = ("pre_activation", "activation", "agent", "detection", "safe_outputs", "conclusion")
SMALL_SAMPLE_RUNS = 20
MIN_DECIDED_OUTPUTS = 5
MIN_MATURE_OUTPUTS = 5
HEARTBEAT_GRACE = timedelta(hours=6)
MAX_HEARTBEAT_LOOKBACK = timedelta(days=8 * 366)
BOT_LOGINS = frozenset({"github-actions", "github-actions[bot]"})
AUTOMATION_LOGINS = BOT_LOGINS | {"nohwnd-bot"}
EXPIRY_TOLERANCE = timedelta(minutes=5)
STALE_OPEN_DAYS = 21
MAX_RUN_PAGES = 5
MAX_DISCUSSION_PAGES = 10
MAX_ANNOTATED_JOBS = 30
MAX_INSPECTED_RUNS_PER_WORKFLOW = 5
MAX_INSPECTED_RUNS = 60
MAX_COMPLETION_ARTIFACTS = 24
MAX_COMPLETION_ARTIFACT_BYTES = 128 * 1024
HANDLE_AGENT_FAILURE = "Handle agent failure"


class GitHubError(RuntimeError):
    """A GitHub request failed."""


class GitHubAuthError(GitHubError):
    """A GitHub request failed because the token is missing or unauthorized."""


# ---------------------------------------------------------------------------
# GitHub access
# ---------------------------------------------------------------------------


def run_gh_bytes(args: list[str]) -> bytes:
    try:
        completed = subprocess.run(["gh", *args], capture_output=True, timeout=30)
    except subprocess.TimeoutExpired as error:
        raise GitHubError(f"gh {' '.join(args[:2])} timed out") from error
    stderr = completed.stderr.decode("utf-8", errors="replace").strip()
    # Exit 4 means authentication is required, not an empty result.
    if completed.returncode == 4 or re.search(r"HTTP 401|Bad credentials|SAML", stderr, re.IGNORECASE):
        raise GitHubAuthError(f"gh {' '.join(args[:2])} failed with an authentication error: {stderr}")
    if completed.returncode != 0:
        raise GitHubError(f"gh {' '.join(args[:2])} exited {completed.returncode}: {stderr}")
    return completed.stdout


def run_gh(args: list[str]) -> Any:
    stdout = run_gh_bytes(args)
    try:
        return json.loads(stdout) if stdout.strip() else None
    except (UnicodeDecodeError, json.JSONDecodeError) as error:
        raise GitHubError(f"gh {' '.join(args[:2])} returned invalid JSON: {error}") from error


GhRunner = Callable[[list[str]], Any]


def require(condition: bool, message: str) -> None:
    if not condition:
        raise GitHubError(f"Unexpected GitHub response shape: {message}")


def fetch_workflow_states(gh: GhRunner, repository: str) -> dict[str, dict[str, Any]]:
    pages = gh(["api", f"repos/{repository}/actions/workflows?per_page=100", "--paginate", "--slurp"])
    require(isinstance(pages, list), "workflow pages must be a list")
    states: dict[str, dict[str, Any]] = {}
    for page in pages:
        require(isinstance(page, dict) and isinstance(page.get("workflows"), list), "workflow page lacks workflows")
        for workflow in page["workflows"]:
            states[Path(workflow["path"]).name] = {
                "id": workflow["id"],
                "state": workflow["state"],
                "created_at": workflow.get("created_at"),
            }
    return states


def fetch_runs(gh: GhRunner, repository: str, file_name: str, since: datetime) -> tuple[list[dict[str, Any]], bool]:
    """Returns runs created since `since`, newest first, and whether paging was truncated."""
    runs: list[dict[str, Any]] = []
    created = f">={since.strftime('%Y-%m-%dT%H:%M:%SZ')}"
    for page in range(1, MAX_RUN_PAGES + 1):
        response = gh([
            "api", "--method", "GET", f"repos/{repository}/actions/workflows/{file_name}/runs",
            "-f", f"created={created}", "-f", "per_page=100", "-f", f"page={page}",
        ])
        require(isinstance(response, dict) and isinstance(response.get("workflow_runs"), list), f"runs for {file_name}")
        batch = response["workflow_runs"]
        runs.extend(batch)
        if len(batch) < 100:
            return runs, False
    return runs, True


def fetch_failed_jobs(gh: GhRunner, repository: str, run_id: int) -> list[dict[str, Any]]:
    response = gh(["api", f"repos/{repository}/actions/runs/{run_id}/jobs?per_page=100"])
    require(isinstance(response, dict) and isinstance(response.get("jobs"), list), f"jobs for run {run_id}")
    failed = []
    for job in response["jobs"]:
        if job.get("conclusion") not in FAILED_CONCLUSIONS:
            continue
        failed.append({
            "id": job["id"],
            "name": job["name"],
            "check_run_url": job.get("check_run_url"),
            "phase": classify_phase(job["name"]),
            "conclusion": job["conclusion"],
            "failed_steps": [
                step["name"] for step in job.get("steps") or [] if step.get("conclusion") in FAILED_CONCLUSIONS
            ],
            "annotations": None,
        })
    return failed


def fetch_annotations(gh: GhRunner, repository: str, check_run_url: str) -> list[str]:
    path = urlsplit(check_run_url).path
    prefix = f"/repos/{repository}/check-runs/"
    check_run_prefix_index = path.rfind(prefix)
    require(check_run_prefix_index >= 0, "job check_run_url does not identify this repository")
    check_run_id = path[check_run_prefix_index + len(prefix):]
    require(check_run_id.isdigit(), "job check_run_url lacks a check-run ID")
    response = gh(["api", f"repos/{repository}/check-runs/{check_run_id}/annotations?per_page=50"])
    require(isinstance(response, list), f"annotations for check run {check_run_id}")
    messages = []
    for annotation in response:
        if annotation.get("annotation_level") == "failure":
            messages.append(" ".join(str(annotation.get("message", "")).split())[:300])
    return messages[:3]


def is_conclusion_wrapper(job: dict[str, Any]) -> bool:
    return job["phase"] == "conclusion" and job["failed_steps"] == [HANDLE_AGENT_FAILURE]


def fetch_incomplete_reason(gh: GhRunner, repository: str, run: dict[str, Any]) -> str:
    # GitHub's artifact metadata identifies the run, but not its attempt.
    if run["run_attempt"] != 1 or not run["head_sha"]:
        raise GitHubError("the artifact cannot be bound to this run attempt and head")
    response = gh([
        "api", f"repos/{repository}/actions/runs/{run['run_id']}/artifacts?name=agent-output-fallback",
    ])
    require(isinstance(response, dict) and isinstance(response.get("artifacts"), list), "completion artifact list")
    matches = [
        item for item in response["artifacts"]
        if isinstance(item, dict) and item.get("name") == "agent-output-fallback"
    ]
    if len(matches) != 1:
        raise GitHubError("no unique agent-output-fallback artifact")
    artifact = matches[0]
    workflow_run = artifact.get("workflow_run")
    require(
        isinstance(workflow_run, dict) and workflow_run.get("id") == run["run_id"]
        and workflow_run.get("head_sha") == run["head_sha"],
        "completion artifact does not match the failed run and head",
    )
    size = artifact.get("size_in_bytes")
    if (artifact.get("expired") is not False or type(size) is not int
            or not 0 < size <= MAX_COMPLETION_ARTIFACT_BYTES):
        raise GitHubError("completion artifact is expired or outside the size limit")
    artifact_id = artifact.get("id")
    require(type(artifact_id) is int and artifact_id > 0, "completion artifact ID")
    try:
        data = run_gh_bytes(["api", f"repos/{repository}/actions/artifacts/{artifact_id}/zip"])
    except GitHubAuthError as error:
        raise GitHubAuthError("GitHub authentication failed during the completion artifact download") from error
    except GitHubError as error:
        # A failed redirect can put the signed storage URL in gh's diagnostics.
        raise GitHubError(f"completion artifact {artifact_id} download failed") from error
    if len(data) > MAX_COMPLETION_ARTIFACT_BYTES:
        raise GitHubError("completion artifact exceeded the download size limit")
    try:
        # Read one bounded entry as data. Never extract or execute archive content.
        with zipfile.ZipFile(io.BytesIO(data)) as archive:
            entries = [entry for entry in archive.infolist() if entry.filename == "agent_output.json"]
            require(len(entries) == 1 and entries[0].file_size <= MAX_COMPLETION_ARTIFACT_BYTES
                    and entries[0].compress_type in (zipfile.ZIP_STORED, zipfile.ZIP_DEFLATED),
                    "completion artifact must have one bounded agent_output.json")
            with archive.open(entries[0]) as source:
                body = source.read(MAX_COMPLETION_ARTIFACT_BYTES + 1)
            require(len(body) <= MAX_COMPLETION_ARTIFACT_BYTES, "agent_output.json exceeded the size limit")
        payload = json.loads(body)
    except GitHubError:
        raise
    except (RuntimeError, OSError, ValueError, zipfile.BadZipFile, zlib.error) as error:
        raise GitHubError(f"completion artifact could not be read ({type(error).__name__})") from error
    require(
        isinstance(payload, dict) and isinstance(payload.get("items"), list)
        and all(isinstance(item, dict) for item in payload["items"]),
        "agent output items",
    )
    reasons = [
        item.get("reason") for item in payload["items"]
        if item.get("type") == "report_incomplete"
    ]
    if len(reasons) != 1 or not isinstance(reasons[0], str) or not reasons[0].strip():
        raise GitHubError("no unambiguous report_incomplete reason")
    reason = reasons[0]
    try:
        # Validate the full reason so truncation cannot hide malformed text.
        reason.encode("utf-8")
    except UnicodeEncodeError as error:
        raise GitHubError("report_incomplete reason is not valid UTF-8") from error
    return " ".join(reason.split())[:300]


def search_issues(gh: GhRunner, query: str) -> tuple[list[dict[str, Any]], int]:
    pages = gh(["api", "--method", "GET", "search/issues", "-f", f"q={query}", "-f", "per_page=100", "--paginate", "--slurp"])
    require(isinstance(pages, list), "search pages must be a list")
    items: list[dict[str, Any]] = []
    total = 0
    for page in pages:
        require(isinstance(page, dict) and isinstance(page.get("items"), list), "search page lacks items")
        items.extend(page["items"])
        total = page.get("total_count", total)
    return items, total


def require_graphql_data(response: Any, description: str) -> dict[str, Any]:
    require(isinstance(response, dict), f"{description} response must be an object")
    require(not response.get("errors"), f"{description} returned GraphQL errors")
    require(isinstance(response.get("data"), dict), f"{description} response lacks data")
    return response["data"]


# ---------------------------------------------------------------------------
# Lock-file and cron parsing
# ---------------------------------------------------------------------------


@dataclass
class LockWorkflow:
    workflow_id: str
    file_name: str
    name: str
    crons: list[str] = field(default_factory=list)


_NAME_RE = re.compile(r'^name:\s*"?(?P<name>[^"\n]+?)"?\s*$', re.MULTILINE)
_CRON_RE = re.compile(r'^\s*-\s*cron:\s*["\'](?P<cron>[^"\']+)["\']', re.MULTILINE)


def parse_lock_file(path: Path) -> LockWorkflow:
    text = path.read_text(encoding="utf-8")
    name_match = _NAME_RE.search(text)
    file_name = path.name
    workflow_id = file_name.removesuffix(".lock.yml")
    return LockWorkflow(
        workflow_id=workflow_id,
        file_name=file_name,
        name=name_match.group("name").strip() if name_match else workflow_id,
        crons=[match.group("cron").strip() for match in _CRON_RE.finditer(text)],
    )


def discover_lock_workflows(workflows_dir: Path) -> list[LockWorkflow]:
    return [parse_lock_file(path) for path in sorted(workflows_dir.glob("*.lock.yml"))]


def _parse_cron_field(value: str, minimum: int, maximum: int) -> tuple[set[int], bool]:
    """Returns the allowed values and whether the field was unrestricted (`*`)."""
    allowed: set[int] = set()
    for part in value.split(","):
        step = 1
        if "/" in part:
            part, step_text = part.split("/", 1)
            step = int(step_text)
            if step <= 0:
                raise ValueError(f"invalid cron step in {value!r}")
        if part == "*":
            start, end = minimum, maximum
        elif "-" in part:
            start_text, end_text = part.split("-", 1)
            start, end = int(start_text), int(end_text)
        else:
            start = int(part)
            end = maximum if step != 1 else start
        if start < minimum or end > maximum or start > end:
            raise ValueError(f"cron value {value!r} is outside {minimum}-{maximum}")
        allowed.update(range(start, end + 1, step))
    return allowed, value == "*"


@dataclass(frozen=True)
class Cron:
    minutes: frozenset[int]
    hours: frozenset[int]
    days: frozenset[int]
    months: frozenset[int]
    weekdays: frozenset[int]
    days_unrestricted: bool
    weekdays_unrestricted: bool

    @classmethod
    def parse(cls, expression: str) -> "Cron":
        fields = expression.split()
        if len(fields) != 5:
            raise ValueError(f"cron {expression!r} must have five fields")
        minutes, _ = _parse_cron_field(fields[0], 0, 59)
        hours, _ = _parse_cron_field(fields[1], 0, 23)
        days, days_any = _parse_cron_field(fields[2], 1, 31)
        months, _ = _parse_cron_field(fields[3], 1, 12)
        weekdays, weekdays_any = _parse_cron_field(fields[4], 0, 7)
        weekdays = {0 if day == 7 else day for day in weekdays}
        return cls(frozenset(minutes), frozenset(hours), frozenset(days), frozenset(months),
                   frozenset(weekdays), days_any, weekdays_any)

    def matches(self, moment: datetime) -> bool:
        if moment.minute not in self.minutes or moment.hour not in self.hours or moment.month not in self.months:
            return False
        day_ok = moment.day in self.days
        weekday_ok = (moment.isoweekday() % 7) in self.weekdays
        if self.days_unrestricted or self.weekdays_unrestricted:
            return day_ok and weekday_ok
        # POSIX cron: when both day fields are restricted, either may match.
        return day_ok or weekday_ok

    def fires_between(self, start: datetime, end: datetime) -> list[datetime]:
        moment = start.replace(second=0, microsecond=0)
        if moment < start:
            moment += timedelta(minutes=1)
        fires = []
        while moment < end:
            if moment.hour in self.hours and self.matches(moment):
                fires.append(moment)
            moment += timedelta(minutes=1)
        return fires


# ---------------------------------------------------------------------------
# Job-health analysis
# ---------------------------------------------------------------------------


def parse_time(value: str) -> datetime:
    return datetime.fromisoformat(value.replace("Z", "+00:00"))


def expected_fires(crons: list[str], start: datetime, end: datetime) -> tuple[set[datetime], list[str]]:
    expected: set[datetime] = set()
    invalid = []
    for expression in crons:
        try:
            expected.update(Cron.parse(expression).fires_between(start, end))
        except ValueError as error:
            invalid.append(str(error))
    return expected, invalid


def heartbeat_history_start(crons: list[str], registered_at: datetime | None, now: datetime) -> datetime:
    if registered_at is None:
        return now - timedelta(days=7)

    end = now - HEARTBEAT_GRACE
    max_start = max(now - MAX_HEARTBEAT_LOOKBACK, registered_at)
    lookback_days = 7
    while True:
        start = max(now - timedelta(days=lookback_days), registered_at)
        expected, _ = expected_fires(crons, start, end)
        if len(expected) >= 2 or start <= max_start:
            return start
        lookback_days = min(lookback_days * 2, MAX_HEARTBEAT_LOOKBACK.days)


def classify_phase(job_name: str) -> str:
    normalized = job_name.strip().lower().replace(" ", "_").replace("-", "_")
    return normalized if normalized in KNOWN_PHASES else "other"


def summarize_window(runs: Iterable[dict[str, Any]]) -> dict[str, Any]:
    conclusions = Counter(run.get("conclusion") or run.get("status") or "unknown" for run in runs)
    failed = sum(conclusions[c] for c in FAILED_CONCLUSIONS)
    counted = sum(conclusions[c] for c in COUNTED_CONCLUSIONS)
    return {
        "counted_runs": counted,
        "failed_runs": failed,
        "failure_rate": round(failed / counted, 3) if counted else None,
        "conclusions": dict(sorted(conclusions.items())),
    }


def evaluate_heartbeat(
    crons: list[str],
    runs: list[dict[str, Any]],
    state: str | None,
    now: datetime,
    registered_at: datetime | None = None,
) -> dict[str, Any] | None:
    if not crons:
        return None
    window_end = now - HEARTBEAT_GRACE
    seven_day_start = now - timedelta(days=7)
    history_start = heartbeat_history_start(crons, registered_at, now)
    expected, invalid = expected_fires(crons, history_start, window_end)
    expected_7d, invalid_7d = expected_fires(
        crons,
        max(seven_day_start, registered_at) if registered_at else seven_day_start,
        window_end,
    )
    invalid = sorted(set(invalid + invalid_7d))
    scheduled = [
        run for run in runs
        if run.get("event") == "schedule"
        and history_start <= parse_time(run["created_at"]) < window_end
    ]
    scheduled_7d = [
        run for run in scheduled
        if parse_time(run["created_at"]) >= seven_day_start
    ]
    expected_count = len(expected)
    missing = max(expected_count - len(scheduled), 0)
    silent = expected_count >= 2 and not scheduled
    degraded = expected_count >= 2 and missing >= 2 and len(scheduled) < expected_count / 2
    status = "ok"
    if state and state != "active":
        status = "disabled"
    elif registered_at is None or expected_count < 2:
        status = "insufficient_history"
    elif silent or degraded:
        status = "missed"
    last_scheduled = max((run["created_at"] for run in scheduled), default=None)
    return {
        "crons": crons,
        "history_start": history_start.isoformat(),
        "history_end": window_end.isoformat(),
        "expected_fires": expected_count,
        "scheduled_runs": len(scheduled),
        "missing_fires": missing,
        "expected_fires_7d": len(expected_7d),
        "scheduled_runs_7d": len(scheduled_7d),
        "missing_fires_7d": max(len(expected_7d) - len(scheduled_7d), 0),
        "last_scheduled_run": last_scheduled,
        "status": status,
        "invalid_crons": invalid,
    }


def collect_job_health(gh: GhRunner, repository: str, workflows_dir: Path, now: datetime) -> dict[str, Any]:
    lock_workflows = discover_lock_workflows(workflows_dir)
    require(bool(lock_workflows), f"no *.lock.yml files under {workflows_dir}")
    states = fetch_workflow_states(gh, repository)
    current_start = now - timedelta(days=7)
    previous_start = now - timedelta(days=14)
    notes: list[str] = []

    open_tracking, tracking_total = search_issues(gh, f'repo:{repository} is:issue is:open in:title "[aw]"')
    open_reports, reports_total = search_issues(gh, f'repo:{repository} is:issue is:open in:title "[agent-job-health]"')
    if tracking_total > len(open_tracking):
        notes.append(f"Open [aw] tracking-issue search returned {len(open_tracking)} of {tracking_total} results.")
    if reports_total > len(open_reports):
        notes.append(f"Open job-health issue search returned {len(open_reports)} of {reports_total} results.")

    workflows = []
    failed_runs: list[dict[str, Any]] = []
    for lock in lock_workflows:
        state = states.get(lock.file_name)
        if state is None:
            notes.append(f"{lock.file_name} has no registered Actions workflow (not yet on the default branch?).")
            continue
        registered_at = parse_time(state["created_at"]) if state.get("created_at") else None
        if lock.crons and registered_at is None:
            notes.append(f"{lock.file_name}: registration time is unavailable; heartbeat history is insufficient.")
        history_start = heartbeat_history_start(lock.crons, registered_at, now)
        runs, truncated = fetch_runs(gh, repository, lock.file_name, min(previous_start, history_start))
        if truncated:
            notes.append(
                f"{lock.file_name}: run listing capped at {MAX_RUN_PAGES * 100} runs; "
                "older runs in the requested history window are not counted."
            )
        current = [
            run for run in runs
            if current_start <= parse_time(run["created_at"]) <= now
        ]
        previous = [
            run for run in runs
            if previous_start <= parse_time(run["created_at"]) < current_start
        ]
        tracked_by = [
            {
                "number": issue["number"],
                "title": issue["title"],
                "url": issue["html_url"],
                "body_excerpt": (issue.get("body") or "")[:4000],
            }
            for issue in open_tracking
            if lock.name.lower() in issue["title"].lower() or lock.workflow_id in issue["title"].lower()
        ]
        workflow = {
            "workflow_id": lock.workflow_id,
            "name": lock.name,
            "file": lock.file_name,
            "state": state["state"],
            "current_7d": summarize_window(current),
            "previous_7d": summarize_window(previous),
            "small_sample": sum(1 for run in current if run.get("conclusion") in COUNTED_CONCLUSIONS) < SMALL_SAMPLE_RUNS,
            "heartbeat": evaluate_heartbeat(lock.crons, runs, state["state"], now, registered_at),
            "open_tracking_issues": tracked_by,
            "latest_success": next((run["created_at"] for run in runs if run.get("conclusion") == "success"), None),
        }
        workflows.append(workflow)
        for run in current:
            if run.get("conclusion") in FAILED_CONCLUSIONS:
                failed_runs.append({
                    "workflow_id": lock.workflow_id,
                    "run_id": run["id"],
                    "url": run["html_url"],
                    "event": run.get("event"),
                    "created_at": run["created_at"],
                    "conclusion": run["conclusion"],
                    "head_branch": run.get("head_branch"),
                    "head_sha": run.get("head_sha"),
                    "run_attempt": run.get("run_attempt"),
                })

    annotated = 0
    completion_lookups = 0
    completion_lookups_skipped = 0
    inspected_per_workflow: Counter[str] = Counter()
    skipped_inspection = 0
    for failed_run in failed_runs:
        workflow_id = failed_run["workflow_id"]
        if inspected_per_workflow[workflow_id] >= MAX_INSPECTED_RUNS_PER_WORKFLOW or sum(inspected_per_workflow.values()) >= MAX_INSPECTED_RUNS:
            failed_run["failed_jobs"] = None
            skipped_inspection += 1
            continue
        inspected_per_workflow[workflow_id] += 1
        try:
            failed_run["failed_jobs"] = fetch_failed_jobs(gh, repository, failed_run["run_id"])
        except GitHubAuthError:
            raise
        except GitHubError as error:
            failed_run["failed_jobs"] = None
            notes.append(f"Jobs for run {failed_run['run_id']} are unknown: {error}")
            continue
        primary_jobs = primary_failed_jobs(failed_run["failed_jobs"])
        if failed_run["failed_jobs"] and not primary_jobs:
            failed_run["reported_incomplete_reason"] = None
            if completion_lookups < MAX_COMPLETION_ARTIFACTS:
                completion_lookups += 1
                try:
                    failed_run["reported_incomplete_reason"] = fetch_incomplete_reason(gh, repository, failed_run)
                except GitHubAuthError:
                    raise
                except GitHubError as error:
                    notes.append(f"Incomplete reason for run {failed_run['run_id']} is unknown: {error}")
            else:
                completion_lookups_skipped += 1
        for job in primary_jobs:
            if annotated >= MAX_ANNOTATED_JOBS:
                continue
            check_run_url = job.get("check_run_url")
            if not check_run_url:
                notes.append(f"Annotations for job {job['id']} are unknown: job response lacks check_run_url.")
                continue
            try:
                job["annotations"] = fetch_annotations(gh, repository, check_run_url)
                annotated += 1
            except GitHubAuthError:
                raise
            except GitHubError as error:
                notes.append(f"Annotations for job {job['id']} are unknown: {error}")
    if skipped_inspection:
        notes.append(
            f"Job details were fetched for the {MAX_INSPECTED_RUNS_PER_WORKFLOW} most recent failed runs per workflow "
            f"(at most {MAX_INSPECTED_RUNS} overall); {skipped_inspection} older failed runs have failed_jobs = null."
        )
    if annotated >= MAX_ANNOTATED_JOBS:
        notes.append(f"Failure annotations were fetched for the first {MAX_ANNOTATED_JOBS} failed jobs only.")
    if completion_lookups_skipped:
        notes.append(f"Incomplete reason lookups were capped at {MAX_COMPLETION_ARTIFACTS}; "
                     f"{completion_lookups_skipped} run(s) were not enriched.")
    unclassified = sum(not run.get("failed_jobs") for run in failed_runs)
    if unclassified:
        notes.append(
            f"{unclassified} failed run(s) have no failed-job details and are excluded from failure clusters. "
            "Inspect Actions run pages for workflow-level annotations such as expired approvals."
        )

    clusters = cluster_failures(failed_runs)
    totals_current = summarize_window(
        {"conclusion": c} for w in workflows for c, n in w["current_7d"]["conclusions"].items() for _ in range(n)
    )
    totals_previous = summarize_window(
        {"conclusion": c} for w in workflows for c, n in w["previous_7d"]["conclusions"].items() for _ in range(n)
    )
    rates = [w["current_7d"]["failure_rate"] for w in workflows if w["current_7d"]["failure_rate"] is not None]
    heartbeat_problems = [
        w["workflow_id"] for w in workflows
        if w["heartbeat"] and w["heartbeat"]["status"] == "missed"
    ]
    disabled_workflows = [
        w["workflow_id"] for w in workflows
        if w["heartbeat"] and w["heartbeat"]["status"] == "disabled"
    ]
    health_status = (
        "degraded" if failed_runs or heartbeat_problems
        else "unknown" if notes
        else "healthy"
    )

    return {
        "generated_at": now.isoformat(),
        "repository": repository,
        "windows": {"current_start": current_start.isoformat(), "previous_start": previous_start.isoformat()},
        "overall": {
            "workflows": len(workflows),
            "current_7d": totals_current,
            "previous_7d": totals_previous,
            "workflow_weighted_failure_rate": round(statistics.fmean(rates), 3) if rates else None,
            "heartbeat_problems": heartbeat_problems,
            "disabled_workflows": disabled_workflows,
            "workflows_with_failures": sorted({run["workflow_id"] for run in failed_runs}),
            "health_status": health_status,
        },
        "workflows": workflows,
        "failure_clusters": clusters,
        "failed_runs": failed_runs,
        "open_job_health_issues": [
            {
                "number": i["number"],
                "title": i["title"],
                "url": i["html_url"],
                "body_excerpt": (i.get("body") or "")[:4000],
            }
            for i in open_reports
        ],
        "data_notes": notes,
    }


def primary_failed_jobs(jobs: list[dict[str, Any]]) -> list[dict[str, Any]]:
    return [job for job in jobs if not is_conclusion_wrapper(job)]


def cluster_failures(failed_runs: list[dict[str, Any]]) -> list[dict[str, Any]]:
    """Groups failed runs by workflow, failing phase, and first failing step."""
    clusters: dict[tuple[str, str, str], dict[str, Any]] = {}
    for run in failed_runs:
        messages_by_key: dict[tuple[str, str, str], list[str]] = defaultdict(list)
        for job in primary_failed_jobs(run.get("failed_jobs") or []):
            key = (run["workflow_id"], job["phase"], (job["failed_steps"] or [job["name"]])[0])
            messages_by_key[key].extend(job.get("annotations") or [])
        for key, messages in messages_by_key.items():
            cluster = clusters.setdefault(key, {
                "workflow_id": key[0], "phase": key[1], "signature": key[2],
                "count": 0, "first_seen": run["created_at"], "last_seen": run["created_at"],
                "events": Counter(), "sample_runs": [], "sample_messages": [],
            })
            cluster["count"] += 1
            cluster["first_seen"] = min(cluster["first_seen"], run["created_at"])
            cluster["last_seen"] = max(cluster["last_seen"], run["created_at"])
            cluster["events"][run.get("event") or "unknown"] += 1
            if len(cluster["sample_runs"]) < 3:
                cluster["sample_runs"].append(run["url"])
            for message in messages:
                if message not in cluster["sample_messages"] and len(cluster["sample_messages"]) < 3:
                    cluster["sample_messages"].append(message)
    result = sorted(clusters.values(), key=lambda c: (-c["count"], c["workflow_id"], c["phase"]))
    for cluster in result:
        cluster["events"] = dict(cluster["events"])
    return result


# ---------------------------------------------------------------------------
# Value analysis
# ---------------------------------------------------------------------------

_WORKFLOW_MARKER_RE = re.compile(r"<!--\s*gh-aw-workflow-id:\s*(?P<id>[A-Za-z0-9_.-]+)\s*-->")
_EXPIRES_MARKER_RE = re.compile(r"<!--\s*gh-aw-expires:\s*(?P<at>[0-9T:.\-]+Z)\s*-->")


def attribute_workflow(body: str | None) -> str | None:
    match = _WORKFLOW_MARKER_RE.search(body or "")
    return match.group("id") if match else None


def classify_outcome(item: dict[str, Any]) -> str:
    """Returns open, merged, completed, expired, superseded, rejected, or closed."""
    if item["state"] == "open":
        return "open"
    if item["kind"] == "pull_request":
        if item.get("merged"):
            return "merged"
        return "expired" if _closed_by_expiry(item) else "closed_unmerged"
    if item["kind"] == "discussion":
        reason = (item.get("state_reason") or "").lower()
        return "superseded" if reason in {"duplicate", "outdated"} else (
            "resolved_discussion" if reason == "resolved" else "closed"
        )
    reason = (item.get("state_reason") or "").lower()
    if reason == "completed":
        return "completed" if _is_human_closer(item) else "closed_unverified"
    if reason == "duplicate":
        return "superseded"
    if _closed_by_expiry(item):
        return "expired"
    if reason == "not_planned":
        if not _is_human_closer(item):
            return "not_planned_unverified"
        return "rejected"
    return "closed_unverified" if not item.get("closed_by") else "closed"


def _is_human_closer(item: dict[str, Any]) -> bool:
    closer = (item.get("closed_by") or "").lower()
    return (
        item.get("closed_by_type") == "User"
        and bool(closer)
        and closer not in AUTOMATION_LOGINS
        and not closer.endswith("[bot]")
    )


def _closed_by_expiry(item: dict[str, Any]) -> bool:
    expires = item.get("expires_at")
    closed_at = item.get("closed_at")
    if not expires or not closed_at or (item.get("closed_by") or "").lower() not in BOT_LOGINS:
        return False
    return parse_time(closed_at) + EXPIRY_TOLERANCE >= parse_time(expires)


def enrich_output_closures(
    gh: GhRunner,
    repository: str,
    items: list[dict[str, Any]],
) -> dict[int, dict[str, Any]]:
    """Returns closure actors and reasons, plus linked PRs for issues, in GraphQL batches."""
    owner, name = repository.split("/", 1)
    result: dict[int, dict[str, Any]] = {}
    targets = [
        item for item in items
        if item["kind"] == "issue" or (item["kind"] == "pull_request" and item["state"] == "closed")
    ]
    for offset in range(0, len(targets), 40):
        batch = targets[offset:offset + 40]
        fields = []
        aliases: dict[str, dict[str, Any]] = {}
        for item in batch:
            is_issue = item["kind"] == "issue"
            alias = f"{'i' if is_issue else 'p'}{item['number']}"
            aliases[alias] = item
            closure = (
                "stateReason " if is_issue else ""
            ) + (
                "timelineItems(itemTypes: CLOSED_EVENT, last: 1) { "
                "nodes { ... on ClosedEvent { actor { __typename login } } } }"
            )
            if is_issue:
                closure += (
                    " closedByPullRequestsReferences(first: 5, includeClosedPrs: true) "
                    "{ nodes { number merged url } }"
                )
            fields.append(f"{alias}: {'issue' if is_issue else 'pullRequest'}(number: {item['number']}) {{ {closure} }}")
        query_fields = "\n".join(fields)
        query = f'query {{ repository(owner: "{owner}", name: "{name}") {{ {query_fields} }} }}'
        response = gh(["api", "graphql", "-f", f"query={query}"])
        repository_data = require_graphql_data(response, "graphql issue batch").get("repository") or {}
        for alias, item in aliases.items():
            node = repository_data.get(alias)
            if not node:
                continue
            closers = (node.get("timelineItems") or {}).get("nodes") or []
            actor = (closers[-1].get("actor") or {}) if closers else {}
            result[item["number"]] = {
                "state_reason": node.get("stateReason"),
                "closed_by": actor.get("login"),
                "closed_by_type": actor.get("__typename"),
                "closing_prs": (
                    (node.get("closedByPullRequestsReferences") or {}).get("nodes") or []
                ),
            }
    return result


def fetch_discussions(gh: GhRunner, repository: str, since: datetime, author: str) -> tuple[list[dict[str, Any]], bool]:
    query = (
        "query($q: String!, $cursor: String) { search(query: $q, type: DISCUSSION, first: 50, after: $cursor) { "
        "pageInfo { hasNextPage endCursor } nodes { ... on Discussion { number title body url createdAt closed closedAt "
        "stateReason comments { totalCount } upvoteCount reactions { totalCount } "
        "author { login } } } } }"
    )
    search = f"repo:{repository} author:{author} created:>={since.date().isoformat()}"
    discussions: list[dict[str, Any]] = []
    cursor: str | None = None
    truncated = False
    for page_number in range(MAX_DISCUSSION_PAGES):
        args = ["api", "graphql", "-f", f"query={query}", "-f", f"q={search}"]
        if cursor:
            args += ["-f", f"cursor={cursor}"]
        response = gh(args)
        page = require_graphql_data(response, "graphql discussion search").get("search")
        require(isinstance(page, dict), "graphql discussion search lacks search results")
        page_info = page.get("pageInfo")
        require(isinstance(page_info, dict) and isinstance(page.get("nodes"), list), "discussion page shape")
        discussions.extend(node for node in page["nodes"] if node)
        if not page_info.get("hasNextPage"):
            break
        if page_number == MAX_DISCUSSION_PAGES - 1:
            truncated = True
            break
        cursor = page_info.get("endCursor")
        require(isinstance(cursor, str) and cursor, "discussion page lacks end cursor")
    return discussions, truncated


def normalize_issue(issue: dict[str, Any], now: datetime) -> dict[str, Any]:
    body = issue.get("body") or ""
    expires = _EXPIRES_MARKER_RE.search(body)
    is_pr = "pull_request" in issue
    updated = parse_time(issue["updated_at"])
    return {
        "kind": "pull_request" if is_pr else "issue",
        "number": issue["number"],
        "title": issue["title"],
        "url": issue["html_url"],
        "workflow_id": attribute_workflow(body),
        "state": issue["state"],
        "state_reason": issue.get("state_reason"),
        "created_at": issue["created_at"],
        "closed_at": issue.get("closed_at"),
        "expires_at": expires.group("at") if expires else None,
        "comments": issue.get("comments", 0),
        "reactions": (issue.get("reactions") or {}).get("total_count", 0),
        "merged": bool((issue.get("pull_request") or {}).get("merged_at")),
        "days_since_update": round((now - updated).total_seconds() / 86400, 1),
    }


def normalize_discussion(discussion: dict[str, Any], now: datetime) -> dict[str, Any]:
    return {
        "kind": "discussion",
        "number": discussion["number"],
        "title": discussion["title"],
        "url": discussion["url"],
        "workflow_id": attribute_workflow(discussion.get("body")),
        "state": "closed" if discussion.get("closed") else "open",
        "state_reason": discussion.get("stateReason"),
        "created_at": discussion["createdAt"],
        "closed_at": discussion.get("closedAt"),
        "expires_at": None,
        "comments": discussion["comments"]["totalCount"],
        "reactions": discussion["reactions"]["totalCount"] + discussion.get("upvoteCount", 0),
        "merged": False,
        "days_since_update": None,
    }


def _is_in_output_window(item: dict[str, Any], since: datetime, now: datetime) -> bool:
    created_at = parse_time(item["created_at"])
    return since <= created_at <= now


def summarize_outputs(items: list[dict[str, Any]], runs: dict[str, dict[str, Any]], now: datetime) -> list[dict[str, Any]]:
    by_workflow: dict[str, list[dict[str, Any]]] = defaultdict(list)
    for item in items:
        if item["workflow_id"]:
            by_workflow[item["workflow_id"]].append(item)
    workflow_ids = sorted(set(by_workflow) | set(runs))
    summaries = []
    for workflow_id in workflow_ids:
        outputs = by_workflow.get(workflow_id, [])
        outcomes = Counter(item["outcome"] for item in outputs)
        decided = outcomes["completed"] + outcomes["merged"] + outcomes["rejected"]
        known_closed = sum(
            outcomes[outcome]
            for outcome in (
                "completed", "merged", "rejected", "expired", "superseded",
                "closed", "closed_unmerged", "resolved_discussion",
            )
        )
        close_days = [
            (parse_time(item["closed_at"]) - parse_time(item["created_at"])).total_seconds() / 86400
            for item in outputs if item["outcome"] in {"completed", "merged"} and item["closed_at"]
        ]
        stale = [
            item for item in outputs
            if item["outcome"] == "open" and item["kind"] != "discussion"
            and (now - parse_time(item["created_at"])).days >= STALE_OPEN_DAYS
        ]
        run_info = runs.get(workflow_id, {})
        successful_runs = run_info.get("successful_runs")
        linked_merged = sorted({pr["url"] for item in outputs for pr in item.get("closing_prs", []) if pr.get("merged")})
        signals = []
        if outputs and decided < MIN_DECIDED_OUTPUTS:
            signals.append("insufficient_decisions")
        if known_closed >= MIN_MATURE_OUTPUTS and outcomes["expired"] / known_closed >= 0.5:
            signals.append("mostly_expired")
        if len(stale) >= 3:
            signals.append("stale_backlog")
        adoption_rate = (outcomes["completed"] + outcomes["merged"]) / decided if decided else None
        if decided >= MIN_DECIDED_OUTPUTS and adoption_rate is not None:
            if adoption_rate >= 0.75:
                signals.append("high_adoption")
            elif adoption_rate <= 0.5:
                signals.append("low_adoption")
        summaries.append({
            "workflow_id": workflow_id,
            "name": run_info.get("name", workflow_id),
            "description": run_info.get("description"),
            "runs": run_info.get("runs"),
            "successful_runs": successful_runs,
            "outputs": len(outputs),
            "outputs_by_kind": dict(Counter(item["kind"] for item in outputs)),
            "outcomes": dict(sorted(outcomes.items())),
            "matured_outputs": known_closed,
            "unverified_outcomes": outcomes["closed_unverified"] + outcomes["not_planned_unverified"],
            "decision_adoption_rate": round(adoption_rate, 3) if adoption_rate is not None else None,
            "decided_outputs": decided,
            "median_days_to_resolution": round(statistics.median(close_days), 1) if close_days else None,
            "linked_merged_prs": linked_merged,
            "engagement": {
                "comments": sum(item["comments"] for item in outputs),
                "reactions": sum(item["reactions"] for item in outputs),
            },
            "stale_open": [{"number": item["number"], "title": item["title"]} for item in stale],
            "signals": signals,
            "sample_outputs": [
                {
                    "number": item["number"], "kind": item["kind"], "title": item["title"],
                    "url": item["url"], "outcome": item["outcome"],
                }
                for item in sorted(outputs, key=lambda i: i["created_at"], reverse=True)[:5]
            ],
        })
    return summaries


_DESCRIPTION_RE = re.compile(r"^description:\s*(?P<inline>[^|>\n].*)?$", re.MULTILINE)


def read_description(source: Path) -> str | None:
    if not source.exists():
        return None
    text = source.read_text(encoding="utf-8")
    match = _DESCRIPTION_RE.search(text)
    if not match:
        return None
    if match.group("inline"):
        return match.group("inline").strip().strip('"')
    lines = []
    for line in text[match.end():].splitlines()[1:]:
        if line and not line.startswith(" "):
            break
        lines.append(line.strip())
    return " ".join(part for part in lines if part)[:400] or None


def collect_adoption(gh: GhRunner, repository: str, workflows_dir: Path, now: datetime, days: int) -> dict[str, Any]:
    since = now - timedelta(days=days)
    notes: list[str] = []
    lock_workflows = discover_lock_workflows(workflows_dir)
    require(bool(lock_workflows), f"no *.lock.yml files under {workflows_dir}")
    states = fetch_workflow_states(gh, repository)

    runs: dict[str, dict[str, Any]] = {}
    for lock in lock_workflows:
        source = workflows_dir / f"{lock.workflow_id}.md"
        entry: dict[str, Any] = {"name": lock.name, "description": read_description(source)}
        if lock.file_name in states:
            workflow_runs, truncated = fetch_runs(gh, repository, lock.file_name, since)
            if truncated:
                notes.append(f"{lock.file_name}: run counts are a lower bound (listing capped at {MAX_RUN_PAGES * 100}).")
            entry["runs"] = len(workflow_runs)
            entry["successful_runs"] = sum(1 for run in workflow_runs if run.get("conclusion") == "success")
        else:
            entry["runs"] = entry["successful_runs"] = None
            notes.append(f"{lock.file_name} has no registered Actions workflow; run counts are unknown.")
        runs[lock.workflow_id] = entry

    authors = ("app/github-actions", "nohwnd-bot")
    raw_items_by_number: dict[int, dict[str, Any]] = {}
    for author in authors:
        query = f"repo:{repository} author:{author} created:>={since.date().isoformat()}"
        raw_items, total = search_issues(gh, query)
        if total > len(raw_items):
            notes.append(f"Issue/PR search for {author} returned {len(raw_items)} of {total} results (GitHub search cap).")
        raw_items_by_number.update((item["number"], item) for item in raw_items)
    items = [
        item for issue in raw_items_by_number.values()
        if _is_in_output_window(item := normalize_issue(issue, now), since, now)
    ]

    try:
        closures = enrich_output_closures(gh, repository, items)
    except GitHubAuthError:
        raise
    except GitHubError as error:
        closures = {}
        notes.append(f"Output closure actors, reasons, and linked PRs are unknown: {error}")
    for item in items:
        closure = closures.get(item["number"])
        if closure:
            if closure["state_reason"] is not None:
                item["state_reason"] = closure["state_reason"]
            item["closed_by"] = closure["closed_by"]
            item["closed_by_type"] = closure["closed_by_type"]
            item["closing_prs"] = closure["closing_prs"]
        elif item["state"] == "closed":
            item["closed_by"] = None
            item["closed_by_type"] = None
            if item["kind"] == "issue":
                item["closing_prs"] = []

    discussions_by_number: dict[int, dict[str, Any]] = {}
    for author in authors:
        try:
            discussions, truncated = fetch_discussions(gh, repository, since, author)
            discussions_by_number.update((discussion["number"], discussion) for discussion in discussions)
            if truncated:
                notes.append(
                    f"Discussion search for {author} is a lower bound (capped at {MAX_DISCUSSION_PAGES * 50} results)."
                )
        except GitHubAuthError:
            raise
        except GitHubError as error:
            notes.append(f"Discussion outputs for {author} are unknown: {error}")
    items.extend(
        item for discussion in discussions_by_number.values()
        if _is_in_output_window(item := normalize_discussion(discussion, now), since, now)
    )

    for item in items:
        item["outcome"] = classify_outcome(item)
    unattributed = [
        {"kind": item["kind"], "number": item["number"], "title": item["title"]}
        for item in items if not item["workflow_id"]
    ]
    summaries = summarize_outputs(items, runs, now)
    overall = Counter(item["outcome"] for item in items if item["workflow_id"])
    return {
        "generated_at": now.isoformat(),
        "repository": repository,
        "window_days": days,
        "window_start": since.isoformat(),
        "overall": {
            "outputs": sum(overall.values()),
            "outcomes": dict(sorted(overall.items())),
            "workflows_with_outputs": sum(1 for s in summaries if s["outputs"]),
        },
        "workflows": summaries,
        "unattributed_outputs": unattributed[:50],
        "outcome_definitions": {
            "completed": "Issue closed as completed by a known non-bot actor; this does not prove the underlying outcome.",
            "merged": "Agent pull request merged; an observable adoption event, not proof of causal impact.",
            "rejected": "Issue closed as not planned by a known non-bot actor.",
            "expired": "Issue or pull request closed by GitHub Actions at or after its gh-aw expiry deadline.",
            "not_planned_unverified": "Issue closed as not planned, but the closer is unknown or automated.",
            "superseded": "Duplicate issue, or discussion closed as outdated.",
            "closed_unmerged": "Pull request closed without merging; not assumed to be a human rejection.",
            "closed_unverified": "Issue closure is observed, but its actor or reason is not sufficient to classify adoption.",
            "resolved_discussion": "Discussion closed as resolved; the resolving actor is not verified.",
            "closed": "Issue or discussion closed for another observed reason.",
            "open": "Still open; excluded from matured-outcome rates.",
        },
        "data_notes": notes + [
            "This is a lifecycle/adoption proxy, not operational-value, causal-impact, or maintainer-time evidence.",
            "Only workflow-attributed published issues, pull requests, and discussions are counted; no-op runs are not in the denominator.",
            "Comments posted by agents on existing issues or PRs (for example reviews) are not attributed here.",
        ],
    }


# ---------------------------------------------------------------------------
# Entry point
# ---------------------------------------------------------------------------


def main(argv: list[str] | None = None) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    subparsers = parser.add_subparsers(dest="command", required=True)
    for command in ("job-health", "adoption"):
        sub = subparsers.add_parser(command)
        sub.add_argument("--repository", required=True)
        sub.add_argument("--output-dir", required=True, type=Path)
        sub.add_argument("--workflows-dir", default=Path(".github/workflows"), type=Path)
        if command == "adoption":
            sub.add_argument("--days", type=int, default=56)
    args = parser.parse_args(argv)
    if not re.fullmatch(r"[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+", args.repository):
        parser.error(f"invalid repository {args.repository!r}")

    now = datetime.now(timezone.utc).replace(microsecond=0)
    try:
        if args.command == "job-health":
            data = collect_job_health(run_gh, args.repository, args.workflows_dir, now)
            output_name = "job-health.json"
        else:
            if not 1 <= args.days <= 365:
                parser.error("--days must be between 1 and 365")
            data = collect_adoption(run_gh, args.repository, args.workflows_dir, now, args.days)
            output_name = "workflow-adoption.json"
    except GitHubError as error:
        print(f"error: {error}", file=sys.stderr)
        return 1

    args.output_dir.mkdir(parents=True, exist_ok=True)
    output = args.output_dir / output_name
    output.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"Wrote {output}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
