#!/usr/bin/env python3
"""Offline regression tests for agentic workflow runtime contracts.

Run without arguments in CI, or use --workflow-root for retained-test baseline
comparisons. WORKFLOW_WARNING_TMP optionally places owned fixtures in task
artifact storage. No test calls a live GitHub API or writes to this checkout.
"""

import argparse
import hashlib
import json
import os
import pathlib
import re
import shlex
import shutil
import subprocess
import sys
import tempfile
import unittest
from datetime import UTC, datetime, timedelta

import yaml


ROOT = pathlib.Path(__file__).resolve().parents[2]
WORKFLOW_ROOT = pathlib.Path(
    os.environ.get("WORKFLOW_WARNING_ROOT", ROOT / ".github/workflows")
)
BASH = shutil.which("bash")
if os.name == "nt":
    # Do not accidentally select the WSL launcher, which loses fixture env.
    BASH = str(pathlib.Path(os.environ["ProgramFiles"]) / "Git/bin/bash.exe")
REAL_GIT = shutil.which("git")
REAL_GH = shutil.which("gh")
TIMEOUT = 45
FIXTURE_TOKEN = "workflow-warning-fixture-not-a-secret"
REPOSITORY = "fixture/workflows"
BRANCH = "automation/unskip-closed-tests-420-2"
PR_URL = "https://github.invalid/fixture/workflows/pull/91"


def authored(name: str) -> tuple[dict, str]:
    _, frontmatter, body = (WORKFLOW_ROOT / name).read_text(encoding="utf-8").split("---", 2)
    return yaml.safe_load(frontmatter), body


def compiled(name: str) -> dict:
    return yaml.safe_load((WORKFLOW_ROOT / name).read_text(encoding="utf-8"))


def manifest(name: str) -> dict:
    lines = (WORKFLOW_ROOT / name).read_text(encoding="utf-8").splitlines()
    return json.loads(next(line.removeprefix("# gh-aw-manifest: ") for line in lines
                           if line.startswith("# gh-aw-manifest: ")))


def step_with_id(steps: list[dict], step_id: str) -> dict:
    return next(step for step in steps if step.get("id") == step_id)


def publisher(frontmatter: dict) -> dict:
    return frontmatter["safe-outputs"]["jobs"]["apply-verified-unskips"]


def checkout_steps(job: dict) -> list[dict]:
    return [step for step in job["steps"]
            if step.get("uses", "").startswith("actions/checkout@")]


def publisher_step(job: dict) -> dict:
    return next(step for step in job["steps"]
                if step.get("name") == "Publish one verified draft pull request")


# This stub handles only the authored scripts' exact GitHub operations. Unknown
# commands fail closed. Credential protocol requests alone go to the real gh.
OFFLINE_GH = r'''
import json
import os
import pathlib
import sys

sys.stdout.reconfigure(newline="\n")
root = pathlib.Path(os.environ["FIXTURE_ROOT"])
mode, *args = sys.argv[1:]
state_path = root / "state.json"
state = json.loads(state_path.read_text(encoding="utf-8"))
event = {"kind": mode, "args": args}
if mode == "manifest_move":
    event["manifest"] = json.loads(pathlib.Path(args[0]).read_text(encoding="utf-8"))
if mode == "gh" and args[:2] == ["pr", "create"]:
    body_file = args[args.index("--body-file") + 1]
    event.update(body_file=body_file, body=pathlib.Path(body_file).read_text(encoding="utf-8"))
    state["created_body"] = event["body"]
with (root / "events.jsonl").open("a", encoding="utf-8") as log:
    log.write(json.dumps(event) + "\n")
if mode != "gh":
    sys.exit(0)
if args[:2] == ["pr", "view"] and "baseRefOid,headRefOid" in args:
    if state.get("api_exit"):
        sys.exit(state["api_exit"])
    if not args[2].isdigit() or int(args[2]) <= 0:
        sys.exit(1)
    print(json.dumps(state["pr_response"]))
elif args[:1] == ["api"] and args[1] == "repos/" + os.environ["EXPECTED_REPOSITORY"]:
    print("main")
elif args[:1] == ["api"] and "/commits/main" in args[1]:
    index = state.get("head_reads", 0)
    print(state["heads"][min(index, len(state["heads"]) - 1)])
    state["head_reads"] = index + 1
elif args[:2] == ["pr", "list"]:
    index = state.get("list_reads", 0)
    print(state["duplicates"][min(index, len(state["duplicates"]) - 1)])
    state["list_reads"] = index + 1
elif args[:2] == ["pr", "create"]:
    print(os.environ["FIXTURE_PR_URL"])
elif args[:2] == ["pr", "close"]:
    state["closed"] = True
elif args[:2] == ["pr", "view"] and "state" in args and "--jq" in args:
    print("CLOSED" if state.get("closed") else "OPEN")
elif args[:2] == ["pr", "view"] and "baseRefName,baseRefOid,body,isDraft,headRefName,number,state,url" in args:
    print(json.dumps({
        "baseRefName": "main", "baseRefOid": state["live_base"],
        "body": state["created_body"], "isDraft": True,
        "headRefName": os.environ["FIXTURE_BRANCH"], "number": 91,
        "state": "OPEN", "url": os.environ["FIXTURE_PR_URL"],
    }))
else:
    sys.exit("Unexpected offline gh command: " + repr(args))
state_path.write_text(json.dumps(state), encoding="utf-8")
'''


class Fixture:
    """Owns all mutable resources; real Git operates only inside this directory."""

    def __init__(self, case: unittest.TestCase) -> None:
        temporary = tempfile.TemporaryDirectory(
            prefix="gh-aw-warning-", dir=os.environ.get("WORKFLOW_WARNING_TMP")
        )
        case.addCleanup(temporary.cleanup)
        self.root = pathlib.Path(temporary.name)
        self.repo = self.root / "repo"
        self.bin = self.root / "bin"
        self.runner = self.root / "runner"
        for directory in (self.bin, self.runner, self.root / "home", self.root / "gh-config"):
            directory.mkdir()
        self.global_config = self.root / "gitconfig"
        self.global_config.write_text("", encoding="utf-8")
        self.env = {
            key: value for key, value in os.environ.items()
            if not key.startswith(("GIT_", "GH_", "GITHUB_"))
            and key not in ("BASH_ENV", "ENV")
        }
        self.env.update({
            "PATH": str(self.bin) + os.pathsep + os.environ["PATH"],
            "HOME": (self.root / "home").as_posix(),
            "GH_CONFIG_DIR": (self.root / "gh-config").as_posix(),
            "GIT_CONFIG_GLOBAL": self.global_config.as_posix(),
            "GIT_CONFIG_NOSYSTEM": "1",
            "GIT_TERMINAL_PROMPT": "0",
            "GH_PROMPT_DISABLED": "1",
            "GH_TOKEN": FIXTURE_TOKEN,
            "GITHUB_REPOSITORY": REPOSITORY,
            "EXPECTED_REPOSITORY": REPOSITORY,
            "RUNNER_TEMP": self.runner.as_posix(),
            "GITHUB_RUN_ID": "420",
            "GITHUB_RUN_ATTEMPT": "2",
            "FIXTURE_ROOT": self.root.as_posix(),
            "FIXTURE_BIN": self.bin.as_posix(),
            "FIXTURE_REAL_GIT": pathlib.Path(REAL_GIT).as_posix(),
            "FIXTURE_REAL_GH": pathlib.Path(REAL_GH).as_posix(),
            "FIXTURE_PYTHON": pathlib.Path(sys.executable).as_posix(),
            "FIXTURE_STUB": (self.root / "offline.py").as_posix(),
            "FIXTURE_BRANCH": BRANCH,
            "FIXTURE_PR_URL": PR_URL,
            "PYTHONDONTWRITEBYTECODE": "1",
        })
        (self.root / "offline.py").write_text(OFFLINE_GH, encoding="utf-8")
        self.wrapper("gh", '''
if [[ "$1" == auth && "$2" == git-credential ]]; then
  exec "$FIXTURE_REAL_GH" "$@"
fi
exec "$FIXTURE_PYTHON" "$FIXTURE_STUB" gh "$@"
''')
        self.wrapper("git", '''
for argument in "$@"; do
  if [[ "$argument" == push ]]; then
    "$FIXTURE_PYTHON" "$FIXTURE_STUB" push "$@" || exit
    break
  fi
done
exec "$FIXTURE_REAL_GIT" "$@"
''')
        self.wrapper("mv", '''
"$FIXTURE_PYTHON" "$FIXTURE_STUB" manifest_move "$@" || exit
exec /usr/bin/mv "$@"
''')
        if os.name == "nt":
            # Native jq otherwise writes CRLF, unlike the Linux workflow host;
            # that changes bytewise cmp/hash inputs. --binary is jq's documented
            # MSYS mode, not a transformation of the authored script or data.
            self.env["FIXTURE_REAL_JQ"] = pathlib.Path(shutil.which("jq")).as_posix()
            self.wrapper("jq", 'exec "$FIXTURE_REAL_JQ" --binary "$@"\n')
        self.state = {}
        self.save_state()
        self.git("init", "--quiet", "--initial-branch=main", str(self.repo), cwd=self.root)
        self.git("config", "user.name", "github-actions[bot]")
        self.git("config", "user.email", "41898282+github-actions[bot]@users.noreply.github.com")
        self.git("config", "core.autocrlf", "false")
        self.git("config", "commit.gpgsign", "false")

    def wrapper(self, name: str, script: str) -> None:
        path = self.bin / name
        path.write_text("#!/bin/bash\nset -euo pipefail\n" + script, encoding="utf-8")
        path.chmod(0o755)

    def save_state(self) -> None:
        (self.root / "state.json").write_text(json.dumps(self.state), encoding="utf-8")

    def events(self, kind: str) -> list[dict]:
        path = self.root / "events.jsonl"
        if not path.exists():
            return []
        return [event for line in path.read_text(encoding="utf-8").splitlines()
                if (event := json.loads(line))["kind"] == kind]

    def run(self, *args: str, cwd: pathlib.Path | None = None,
            input_text: str | None = None) -> subprocess.CompletedProcess:
        return subprocess.run(
            list(args), cwd=self.repo if cwd is None else cwd, env=self.env,
            input=input_text, text=True, capture_output=True, timeout=TIMEOUT,
        )

    def git(self, *args: str, cwd: pathlib.Path | None = None) -> str:
        result = self.run(str(REAL_GIT), *args, cwd=cwd)
        if result.returncode:
            raise AssertionError(f"Fixture git {args!r}: {result.stdout}{result.stderr}")
        return result.stdout.strip()

    def bash(self, script: str) -> subprocess.CompletedProcess:
        # Git for Windows truncates sufficiently long -c arguments. stdin also
        # preserves authored quoting exactly and works with the Linux CI runner.
        # MSYS prepends its own tools at startup; put fixture observers first
        # using a shell-native path (not a Windows drive's colon in $PATH).
        prelude = 'export PATH="$(cd "$FIXTURE_BIN" && pwd):$PATH"\n'
        return self.run(str(BASH), "--noprofile", "--norc", "-s", input_text=prelude + script)

    def write(self, name: str, content: str) -> None:
        path = self.repo / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content.encode("utf-8"))

    def commit(self, message: str) -> str:
        self.git("add", "--all")
        self.git("commit", "--quiet", "--allow-empty", "-m", message)
        return self.git("rev-parse", "HEAD")


class BuildAnalysisInputTests(unittest.TestCase):
    workflows = ("build-failure-analysis", "build-failure-analysis-command")

    def export(self, workflow: str, *, files: tuple[str, ...] = ("1_Linux.binlog",),
               shadow_source: str | None = None,
               fixture_parent: pathlib.Path | None = None,
               **overrides: str) -> tuple[subprocess.CompletedProcess, pathlib.Path, dict]:
        temporary = tempfile.TemporaryDirectory(
            prefix="gh-aw-build-inputs-", dir=fixture_parent or os.environ.get("WORKFLOW_WARNING_TMP")
        )
        self.addCleanup(temporary.cleanup)
        root = pathlib.Path(temporary.name)
        binlogs, shared, tools = root / "binlogs", root / "shared", root / "tools"
        for directory in (binlogs, shared, tools, root / "home"):
            directory.mkdir()
        for name in files:
            (binlogs / name).write_bytes(b"fixture inventory; not parsed as a binary log")
        wrapper = tools / "python3"
        wrapper.write_text('#!/bin/bash\nexec "$FIXTURE_PYTHON" "$@"\n', encoding="utf-8")
        wrapper.chmod(0o755)
        env = {key: value for key, value in os.environ.items()
               if key.upper() in ("PATH", "SYSTEMROOT", "WINDIR", "TEMP", "TMP")}
        values = {
            "GH_AW_BINLOG_FOUND_VALUE": "true", "GH_AW_PR_NUMBER_VALUE": "73",
            "GH_AW_PR_HEAD_SHA_VALUE": "a" * 40, "GH_AW_PR_MERGE_SHA_VALUE": "b" * 40,
            "GH_AW_ADO_BUILD_URL_VALUE": "https://dev.azure.com/fixture/public/_build/results?buildId=420",
            "GH_AW_MISSING_LEGS_VALUE": 'Windows "Release"\n(unknown timeline)',
            "GH_AW_GITHUB_WORKSPACE": str(root / "workspace"),
        }
        values.update(overrides)
        env.update(values)
        if shadow_source is not None:
            location = root if shadow_source == "checkout" else root / "pythonpath"
            location.mkdir(exist_ok=True)
            (location / "json.py").write_text(
                'open("shadow-imported", "w").write("untrusted module executed")\n'
                'raise RuntimeError("PR-controlled json module imported")\n',
                encoding="utf-8",
            )
            if shadow_source == "pythonpath":
                env["PYTHONPATH"] = str(location)
        env.update({
            "HOME": str(root / "home"), "USERPROFILE": str(root / "home"),
            "GITHUB_REPOSITORY": REPOSITORY, "GITHUB_ENV": str(root / "context.env"),
            "FIXTURE_PYTHON": str(sys.executable), "FIXTURE_BIN": tools.as_posix(),
            "PYTHONDONTWRITEBYTECODE": "1",
        })
        source, _ = authored(workflow + ".md")
        script = next(step["run"] for step in source["steps"]
                      if step.get("name") == "Export agent context")
        script = re.sub(
            r"/tmp/(binlogs|gh-aw)",
            lambda match: (binlogs if match[1] == "binlogs" else shared).as_posix(),
            script,
        )
        prelude = 'export PATH="$(cd "$FIXTURE_BIN" && pwd):$PATH"\n'
        result = subprocess.run(
            [str(BASH), "--noprofile", "--norc", "-s"], input=prelude + script,
            cwd=root, env=env, text=True, capture_output=True, timeout=TIMEOUT,
        )
        return result, shared / "build-failure-analysis/analysis-inputs.json", values

    def test_build_context_preserves_fixture_paths_containing_workflow_paths(self) -> None:
        temporary = tempfile.TemporaryDirectory(
            prefix="gh-aw-build-paths-", dir=os.environ.get("WORKFLOW_WARNING_TMP")
        )
        self.addCleanup(temporary.cleanup)
        root = pathlib.Path(temporary.name)
        for parent in ("gh-aw", "binlogs"):
            directory = root / "tmp" / parent
            directory.mkdir(parents=True)
            for workflow in self.workflows:
                with self.subTest(workflow=workflow, parent=parent):
                    result, path, _ = self.export(workflow, fixture_parent=directory)
                    self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                    inputs = json.loads(path.read_text(encoding="utf-8"))
                    self.assertEqual(["/data/binlogs/1_Linux.binlog"], inputs["GH_AW_BINLOG_LIST"])

    def test_build_context_is_readable_without_environment_probes(self) -> None:
        for workflow in self.workflows:
            with self.subTest(workflow=workflow):
                result, path, values = self.export(
                    workflow, files=("2_Windows Release.binlog", "1_Linux.binlog"))
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertTrue(path.is_file(), "The analyst needs a sandbox-visible input manifest")
                inputs = json.loads(path.read_text(encoding="utf-8"))
                self.assertEqual({
                    "schema_version": 1, "repository": REPOSITORY,
                    "GH_AW_BUILD_OUTCOME": "failure", "GH_AW_BINLOG_DIR": "/data/binlogs",
                    "GH_AW_BINLOG_LIST": ["/data/binlogs/1_Linux.binlog", "/data/binlogs/2_Windows Release.binlog"],
                    "GH_AW_BINLOG_PATH": "/data/binlogs/1_Linux.binlog",
                    "GH_AW_PR_NUMBER": 73, "GH_AW_PR_HEAD_SHA": "a" * 40,
                    "GH_AW_PR_MERGE_SHA": "b" * 40,
                    "GH_AW_BINLOG_HOST_PATH": values["GH_AW_ADO_BUILD_URL_VALUE"],
                    "GH_AW_WORKSPACE": values["GH_AW_GITHUB_WORKSPACE"],
                    "GH_AW_MISSING_LEGS": values["GH_AW_MISSING_LEGS_VALUE"],
                }, inputs)
                prompt = authored("shared/build-failure-analysis-shared.md")[1]
                command = re.search(r"```bash\n[ \t]*(cat [^\n]+)\n", prompt)
                self.assertIsNotNone(command, "Give the analyst a standalone allowed manifest read")
                args = shlex.split(command[1])
                self.assertIn(args[0], authored(workflow + ".md")[0]["tools"]["bash"])
                self.assertEqual("/tmp/gh-aw/build-failure-analysis/analysis-inputs.json", args[1])
                read = subprocess.run(
                    [str(BASH), "--noprofile", "--norc", "-c", 'cat "$1"', "fixture", path.as_posix()],
                    env={"PATH": os.environ["PATH"], "SYSTEMROOT": os.environ.get("SYSTEMROOT", "")},
                    text=True, capture_output=True, timeout=TIMEOUT,
                )
                self.assertEqual(0, read.returncode, read.stderr)
                self.assertEqual(inputs, json.loads(read.stdout))

    def test_build_context_rejects_missing_inventory_or_invalid_identity(self) -> None:
        cases = (
            ((), {}),
            (("1_Linux.binlog",), {"GH_AW_BINLOG_FOUND_VALUE": "false"}),
            (("1_Linux.binlog",), {"GH_AW_PR_NUMBER_VALUE": "false"}),
            (("1_Linux.binlog",), {"GH_AW_PR_NUMBER_VALUE": "0"}),
            (("1_Linux.binlog",), {"GH_AW_PR_HEAD_SHA_VALUE": "abc"}),
            (("1_Linux.binlog",), {"GH_AW_PR_MERGE_SHA_VALUE": "invalid"}),
        )
        for workflow in self.workflows:
            for files, values in cases:
                with self.subTest(workflow=workflow, files=files, values=values):
                    result, path, _ = self.export(workflow, files=files, **values)
                    self.assertNotEqual(0, result.returncode, "Invalid inputs must stop the agent")
                    self.assertIn("Missing or invalid required build-analysis inputs.", result.stderr)
                    self.assertFalse(path.exists())

    def test_build_context_ignores_checkout_and_python_path_modules(self) -> None:
        for workflow in self.workflows:
            for source in ("checkout", "pythonpath"):
                with self.subTest(workflow=workflow, source=source):
                    result, path, _ = self.export(workflow, shadow_source=source)
                    self.assertFalse((path.parents[2] / "shadow-imported").exists(),
                                     "PR-controlled or PYTHONPATH modules must not execute on the host")
                    self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                    self.assertTrue(path.is_file())
                    self.assertEqual(73, json.loads(path.read_text(encoding="utf-8"))["GH_AW_PR_NUMBER"])

    def test_build_context_preserves_optional_merge_and_compiled_delivery(self) -> None:
        for workflow in self.workflows:
            with self.subTest(workflow=workflow):
                result, path, _ = self.export(workflow, GH_AW_PR_MERGE_SHA_VALUE="")
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertTrue(path.is_file())
                self.assertEqual("", json.loads(path.read_text(encoding="utf-8"))["GH_AW_PR_MERGE_SHA"])
                source, _ = authored(workflow + ".md")
                script = next(step["run"] for step in source["steps"]
                              if step.get("name") == "Export agent context")
                delivered = next(step["run"] for step in compiled(workflow + ".lock.yml")["jobs"]["agent"]["steps"]
                                 if step.get("name") == "Export agent context")
                self.assertEqual(script, delivered)
                self.assertEqual(["/tmp/binlogs:/data/binlogs:ro"], source["mcp-servers"]["binlog-mcp"]["mounts"])


@unittest.skipUnless(sys.platform.startswith("linux"), "Ubuntu package setup fixtures use Linux paths")
class MarkdownLinterSetupTests(unittest.TestCase):
    def scripts(self) -> list[tuple[str, str]]:
        source, _ = authored("markdown-linter.md")
        return [
            ("agent", source["steps"][0]["run"]),
            ("detection", source["safe-outputs"]["threat-detection"]["steps"][0]["run"]),
        ]

    def fixture(self) -> Fixture:
        fixture = Fixture(self)
        fixture.env["TMPDIR"] = fixture.runner.as_posix()
        fixture.env["FIXTURE_APT_FAILURE"] = "none"
        fixture.wrapper("sudo", '''
printf '%s\\n' "$*" >> "$FIXTURE_ROOT/apt-calls"
sources=
for argument in "$@"; do
  if [[ "$argument" == Dir::Etc::sourcelist=* ]]; then
    sources="${argument#*=}"
  fi
done
# The runner's relative system sources select the unavailable Azure mirror.
if [[ "$sources" != /* ]]; then
  echo "Temporary failure resolving 'azure.archive.ubuntu.com'" >&2
  exit 100
fi
cp "$sources" "$FIXTURE_ROOT/ubuntu-sources"
if [[ " $* " == *" $FIXTURE_APT_FAILURE "* ]]; then
  exit 100
fi
''')
        return fixture

    def run_setup(self, fixture: Fixture, script: str, *, ripgrep_missing: bool) -> subprocess.CompletedProcess:
        os_release = fixture.root / "os-release"
        os_release.write_text("VERSION_CODENAME=fixture-codename\n", encoding="utf-8")
        # Redirect only the metadata read; the parity test compares the original scripts.
        script, replacements = re.subn(
            r"(?m)^\. /etc/os-release$", lambda _: f". {shlex.quote(os_release.as_posix())}", script)
        self.assertEqual(1, replacements, "Expected exactly one OS metadata read in the setup step")
        prelude = "set -e\n"
        if ripgrep_missing:
            prelude += "command() { return 1; }\n"
        return fixture.bash(prelude + script)

    def test_authored_setup_matches_both_compiled_jobs(self) -> None:
        jobs = compiled("markdown-linter.lock.yml")["jobs"]
        for job, script in self.scripts():
            with self.subTest(job=job):
                step = next(step for step in jobs[job]["steps"]
                            if step.get("name") == "Install ripgrep from Ubuntu repositories")
                self.assertEqual(script, step["run"])

    def test_missing_ripgrep_bypasses_azure_mirror(self) -> None:
        for job, script in self.scripts():
            with self.subTest(job=job):
                fixture = self.fixture()
                result = self.run_setup(fixture, script, ripgrep_missing=True)
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                sources = (fixture.root / "ubuntu-sources").read_text().splitlines()
                self.assertEqual([
                    "deb https://archive.ubuntu.com/ubuntu/ fixture-codename main universe",
                    "deb https://archive.ubuntu.com/ubuntu/ fixture-codename-updates main universe",
                    "deb https://security.ubuntu.com/ubuntu/ fixture-codename-security main universe",
                ], sources)
                calls = (fixture.root / "apt-calls").read_text().splitlines()
                self.assertEqual(2, len(calls))
                self.assertTrue(calls[0].endswith("APT::Update::Error-Mode=any update -qq"))
                self.assertTrue(calls[1].endswith("install -y -qq ripgrep"))
                for call in calls:
                    for option in ("Dir::Etc::sourceparts=-", "Acquire::Retries=3",
                                   "Acquire::http::Timeout=30", "Acquire::https::Timeout=30"):
                        self.assertIn(option, call)
                self.assertEqual([], list(fixture.runner.iterdir()), "Temporary sources must be removed")

    def test_existing_ripgrep_needs_no_repository_access(self) -> None:
        for job, script in self.scripts():
            with self.subTest(job=job):
                fixture = self.fixture()
                fixture.wrapper("rg", "exit 0\n")
                result = self.run_setup(fixture, script, ripgrep_missing=False)
                self.assertEqual(0, result.returncode, result.stdout + result.stderr)
                self.assertFalse((fixture.root / "apt-calls").exists())
                self.assertEqual([], list(fixture.runner.iterdir()))

    def test_package_failures_stop_setup_and_remove_temporary_sources(self) -> None:
        for job, script in self.scripts():
            for operation, count in (("update", 1), ("install", 2)):
                with self.subTest(job=job, operation=operation):
                    fixture = self.fixture()
                    fixture.env["FIXTURE_APT_FAILURE"] = operation
                    result = self.run_setup(fixture, script, ripgrep_missing=True)
                    self.assertEqual(100, result.returncode, result.stdout + result.stderr)
                    self.assertEqual(count, len((fixture.root / "apt-calls").read_text().splitlines()))
                    self.assertEqual([], list(fixture.runner.iterdir()), "Failure must also clean up sources")


class MaliciousScanInputTests(unittest.TestCase):
    def setUp(self) -> None:
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = pathlib.Path(temp.name)
        self.repo = self.root / "source"
        self.repo.mkdir()
        self.env = {
            **os.environ,
            "GIT_CONFIG_NOSYSTEM": "1",
            "GIT_CONFIG_GLOBAL": os.devnull,
            "GIT_AUTHOR_NAME": "Fixture",
            "GIT_AUTHOR_EMAIL": "fixture@example.invalid",
            "GIT_COMMITTER_NAME": "Fixture",
            "GIT_COMMITTER_EMAIL": "fixture@example.invalid",
        }
        self.git("init", "--initial-branch=main")

    def git(self, *args: str, days_ago: int = 0) -> bytes:
        date = (datetime.now(UTC) - timedelta(days=days_ago)).isoformat(timespec="seconds")
        return subprocess.check_output(
            [REAL_GIT, "-c", "core.autocrlf=false", *args], cwd=self.repo,
            env={**self.env, "GIT_AUTHOR_DATE": date, "GIT_COMMITTER_DATE": date},
            timeout=TIMEOUT,
        )

    def commit(self, message: str, days_ago: int = 0) -> str:
        self.git("add", "--all")
        self.git("commit", "--quiet", "-m", message, days_ago=days_ago)
        return self.git("rev-parse", "HEAD").decode("ascii").strip()

    def prepare(self, head: str, output: pathlib.Path,
                repo: pathlib.Path | None = None) -> subprocess.CompletedProcess:
        frontmatter, _ = authored("malicious-code-scan.md")
        steps = [step for step in frontmatter.get("steps", []) if step.get("id") == "prepare-scan"]
        self.assertEqual(1, len(steps), "The runner must prepare scan inputs before starting the agent")
        _, script = steps[0]["run"].split("\n", 1)
        return subprocess.run(
            [sys.executable, "-I", "-"], cwd=repo or self.repo,
            env={**self.env, "SCAN_HEAD_SHA": head, "SCAN_INPUTS_DIR": str(output)},
            input=script.removesuffix("PY\n"), capture_output=True, text=True, timeout=TIMEOUT,
        )

    def test_patch_batches_cover_all_in_window_diffs_without_retrieval_by_the_agent(self) -> None:
        (self.repo / "old.txt").write_bytes(b"Outside the analysis window.\n")
        self.commit("Old history", days_ago=4)
        transient = self.repo / "transient changes.txt"
        line = b"start-" + b"x" * 35_000 + b"-end\n"
        transient.write_bytes(line)
        added = self.commit("Add transient change", days_ago=2)
        transient.unlink()
        removed = self.commit("Remove transient change", days_ago=1)

        output = self.root / "inputs"
        result = self.prepare(removed, output)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        metadata = json.loads((output / "manifest.json").read_text(encoding="utf-8"))
        batches = sorted(output.glob("batch-*.patch"))
        self.assertGreater(len(batches), 1)
        self.assertEqual({
            "head": removed, "commits": 2, "file_diffs": 2, "batches": len(batches),
        }, {key: metadata[key] for key in ("head", "commits", "file_diffs", "batches")})
        self.assertEqual([f"batch-{i:04d}.patch" for i in range(1, len(batches) + 1)],
                         [path.name for path in batches])

        chunks = [path.read_bytes() for path in batches]
        self.assertLessEqual(max(map(len, chunks)), 16 * 1024)
        patch = b"".join(chunks)
        self.assertEqual([removed.encode("ascii"), added.encode("ascii")],
                         re.findall(rb"^commit ([a-f0-9]+)$", patch, re.M))
        self.assertEqual([b"-" + line, b"+" + line],
                         re.findall(rb"^[+-]start-.*-end\n", patch, re.M))
        self.assertNotIn(b"Outside the analysis window.", patch)

    def test_patches_include_branch_history_and_changes_introduced_by_the_merge(self) -> None:
        (self.repo / "base.txt").write_bytes(b"Old history.\n")
        self.commit("Old history", days_ago=4)
        self.git("switch", "-c", "topic")
        (self.repo / "topic.txt").write_bytes(b"Change on topic.\n")
        topic = self.commit("Topic changes", days_ago=2)
        self.git("switch", "main")
        self.git("merge", "--no-ff", "--no-commit", "topic")
        (self.repo / "merge.txt").write_bytes(b"Change made only in the merge.\n")
        merged = self.commit("Merge changes", days_ago=1)

        output = self.root / "inputs"
        result = self.prepare(merged, output)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        patch = b"".join(path.read_bytes() for path in sorted(output.glob("batch-*.patch")))
        merge_patch, topic_patch = patch.split(f"\ncommit {topic}\n".encode("ascii"))
        self.assertTrue(merge_patch.startswith(f"commit {merged}\n".encode("ascii")))
        self.assertEqual([b"Change made only in the merge.", b"Change on topic."],
                         re.findall(rb"^\+(Change .*)$", merge_patch, re.M))
        self.assertEqual([b"Change on topic."], re.findall(rb"^\+(Change .*)$", topic_patch, re.M))

    def test_empty_window_is_distinct_from_mismatched_or_shallow_history(self) -> None:
        (self.repo / "old.txt").write_bytes(b"Outside the analysis window.\n")
        head = self.commit("Old history", days_ago=4)
        empty = self.root / "empty"
        result = self.prepare(head, empty)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        metadata = json.loads((empty / "manifest.json").read_text(encoding="utf-8"))
        self.assertEqual((head, 0, 0, 0), tuple(metadata[key] for key in
                                              ("head", "commits", "file_diffs", "batches")))
        self.assertEqual(["manifest.json"], [path.name for path in empty.iterdir()])

        shallow = self.root / "shallow"
        self.git("clone", "--quiet", "--depth=1", self.repo.as_uri(), str(shallow))
        for checkout, expected_head, message in (
            (self.repo, "0" * 40, "Scan checkout does not match the triggering revision."),
            (shallow, head, "Full Git history is required for the malicious-code scan."),
        ):
            with self.subTest(message=message):
                rejected = self.root / "rejected"
                result = self.prepare(expected_head, rejected, checkout)
                self.assertEqual(1, result.returncode, result.stdout + result.stderr)
                self.assertEqual(message, result.stderr.strip())
                self.assertFalse(rejected.exists(), "A failed input lookup cannot look like an empty window")

    def test_compiled_input_step_uses_full_credential_free_trigger_history(self) -> None:
        steps = compiled("malicious-code-scan.lock.yml")["jobs"]["agent"]["steps"]
        checkout = next(step for step in steps if step.get("name") == "Checkout repository (gh-aw default)")
        self.assertEqual(0, checkout["with"]["fetch-depth"])
        self.assertFalse(checkout["with"]["persist-credentials"])

        preparation = [step for step in steps if step.get("id") == "prepare-scan"]
        self.assertEqual(1, len(preparation), "The compiled agent must receive prepared scan inputs")
        self.assertEqual({
            "SCAN_HEAD_SHA": "${{ github.sha }}",
            "SCAN_INPUTS_DIR": "/tmp/gh-aw/malicious-code-scan",
        }, preparation[0]["env"])
        self.assertFalse(preparation[0].get("continue-on-error"))
        self.assertLess(steps.index(checkout), steps.index(preparation[0]))
        self.assertLess(steps.index(preparation[0]), steps.index(step_with_id(steps, "agentic_execution")))


class CompiledWarningContractTests(unittest.TestCase):
    def assert_noop_detection_gate(self, name: str, source_name: str | None = None) -> None:
        source, _ = authored(source_name or name + ".md")
        jobs = compiled(name + ".lock.yml")["jobs"]
        gate = ("(needs.agent.outputs.output_types != '' && "
                "needs.agent.outputs.output_types != 'noop') || "
                "needs.agent.outputs.has_patch == 'true'")
        for label, expected, actual in (
            ("authored", "${{ " + gate + " }}",
             source["safe-outputs"]["threat-detection"]["enabled"]),
            ("compiled", "always() && needs.agent.result != 'skipped' && (" + gate + ")",
             " ".join(jobs["detection"]["if"].split())),
        ):
            with self.subTest(case=label):
                self.assertEqual(expected, actual,
                                 "Skip only empty/noop outputs without a patch; retain real-output and patch detection")

    def test_pipeline_triage_detection_skips_noop_only_runs(self) -> None:
        self.assert_noop_detection_gate("pipeline-test-triage")

    def test_resource_lock_detection_skips_noop_only_runs(self) -> None:
        self.assert_noop_detection_gate("resource-lock-refactoring")

    def test_expert_review_detection_skips_noop_only_runs(self) -> None:
        for name in ("review.agent", "review-on-open.agent", "review-after-autofix.agent"):
            with self.subTest(workflow=name):
                self.assert_noop_detection_gate(name, "shared/review-shared.md")

    def assert_detection_security_controls(self, name: str, source_name: str | None = None) -> None:
        source, _ = authored(source_name or name + ".md")
        jobs = compiled(name + ".lock.yml")["jobs"]
        detection = source["safe-outputs"]["threat-detection"]
        self.assertEqual("detection", detection["model"])
        self.assertEqual({"id": "copilot"}, detection["engine"])
        self.assertEqual({"contents": "read", "copilot-requests": "write"},
                         jobs["detection"]["permissions"])
        execution = step_with_id(jobs["detection"]["steps"], "detection_agentic_execution")
        self.assertEqual("detection", execution["env"]["COPILOT_MODEL"])
        self.assertIn("steps.detection_guard.outputs.run_detection == 'true'", execution["if"])
        self.assertIn("steps.detection_prepare.outcome == 'success'", execution["if"])
        self.assertIn("steps.detection_staging_reset.outcome == 'success'", execution["if"])
        self.assertIn("steps.detection_awf_install.outcome == 'success'", execution["if"])
        self.assertEqual(
            "always() && (!cancelled()) && needs.agent.result != 'skipped' && "
            "(needs.detection.result == 'success' || needs.detection.result == 'skipped')",
            " ".join(jobs["safe_outputs"]["if"].split()),
        )

    def test_pipeline_triage_noop_skip_preserves_detection_security_controls(self) -> None:
        self.assert_detection_security_controls("pipeline-test-triage")

    def test_resource_lock_noop_skip_preserves_detection_security_controls(self) -> None:
        self.assert_detection_security_controls("resource-lock-refactoring")

    def test_expert_review_noop_skip_preserves_detection_security_controls(self) -> None:
        for name in ("review.agent", "review-on-open.agent", "review-after-autofix.agent"):
            with self.subTest(workflow=name):
                self.assert_detection_security_controls(name, "shared/review-shared.md")
                source, _ = authored(name + ".md")
                self.assertIs(False, source["safe-outputs"]["noop"]["report-as-issue"],
                              "Skipping detection for noop-only output must not publish an issue")

    def test_quality_improver_uses_incomplete_for_blocked_runs_without_missing_data_tool(self) -> None:
        name = "repository-quality-improver.lock.yml"
        tools = next(server["tools"] for server in manifest(name)["mcp_servers"]
                     if server["name"] == "safeoutputs")
        jobs = compiled(name)["jobs"]
        self.assertNotIn("report_missing_data", tools,
                         "A completed report must not be able to queue a false missing-data alert")
        self.assertLessEqual({"create_issue", "add_comment", "noop", "report_incomplete"}, set(tools))
        agent_config = next(step["env"]["GH_AW_SAFE_OUTPUTS_CONFIG"] for step in jobs["agent"]["steps"]
                            if "GH_AW_SAFE_OUTPUTS_CONFIG" in step.get("env", {}))
        self.assertNotIn("report_missing_data", json.loads(agent_config))
        conclusion = jobs["conclusion"]
        self.assertEqual("${{ steps.report_incomplete.outputs.incomplete_count }}",
                         conclusion["outputs"]["incomplete_count"])
        self.assertIn("report_incomplete_handler.cjs",
                      step_with_id(conclusion["steps"], "report_incomplete")["with"]["script"])

    def test_build_publisher_checkouts_have_direct_identity_dependency(self) -> None:
        jobs = compiled("build-failure-analysis.lock.yml")["jobs"]
        output = jobs["safe_outputs"]
        self.assertEqual(
            {"activation", "agent", "detection", "fetch-binlog"}, set(output["needs"]),
            "Publisher identity refs must resolve through a direct fetch-binlog dependency",
        )
        self.assertEqual([
            "${{ needs.fetch-binlog.outputs.pr-head-sha }}",
            "${{ needs.fetch-binlog.outputs.base-ref || github.event.repository.default_branch }}",
        ], [step["with"]["ref"] for step in checkout_steps(output)])
        self.assertEqual(".gh-aw-base-config", checkout_steps(output)[1]["with"]["path"])

    def test_build_activation_and_output_guards_remain_bounded(self) -> None:
        source, _ = authored("build-failure-analysis.md")
        jobs = compiled("build-failure-analysis.lock.yml")["jobs"]
        gate = ("needs.fetch-binlog.outputs.binlog-found == 'true' && "
                "needs.fetch-binlog.outputs.push-blocked != 'true'")
        self.assertEqual(gate, source["if"])
        for job in ("activation", "agent"):
            self.assertIn(gate, jobs[job]["if"])
        self.assertEqual(
            {"contents": "read", "pull-requests": "read", "copilot-requests": "write"},
            jobs["agent"]["permissions"],
        )
        self.assertEqual(
            {"contents": "write", "issues": "write", "pull-requests": "write"},
            jobs["safe_outputs"]["permissions"],
        )
        self.assertIn("needs.agent.result != 'skipped'", jobs["safe_outputs"]["if"])
        self.assertIn("needs.detection.result == 'success'", jobs["safe_outputs"]["if"])
        outputs = source["safe-outputs"]
        self.assertEqual(
            "${{ needs.agent.outputs.output_types != '' || needs.agent.outputs.has_patch == 'true' }}",
            outputs["threat-detection"]["enabled"],
        )
        self.assertEqual(5, outputs["add-comment"]["max"])
        self.assertEqual(25, outputs["create-pull-request-review-comment"]["max"])
        self.assertEqual({
            "max": 1,
            "target": "${{ github.event.check_run.pull_requests[0].number || github.event.inputs['pr-number'] }}",
            "allowed-files": ["src/**", "test/**"],
            "commit-title-suffix": " [build-failure-analysis]",
            "patch-format": "am",
            "if-no-changes": "ignore",
            "ignore-missing-branch-failure": True,
            "fallback-as-pull-request": False,
            "check-branch-protection": False,
        }, outputs["push-to-pull-request-branch"])

    def test_dependabot_compiled_inventory_preserves_all_existing_reads(self) -> None:
        inventory = manifest("dependabot-pr-bundler.lock.yml")
        tools = next(server["tools"] for server in inventory["mcp_servers"]
                     if server["name"] == "github")
        expected = set("""
            actions_get actions_list get_code_scanning_alert get_commit
            get_dependabot_alert get_discussion get_discussion_comments
            get_file_contents get_job_logs get_label get_latest_release get_me
            get_notification_details get_pull_request get_pull_request_comments
            get_pull_request_diff get_pull_request_files
            get_pull_request_review_comments get_pull_request_reviews
            get_pull_request_status get_release_by_tag get_secret_scanning_alert
            get_tag issue_read list_branches list_code_scanning_alerts list_commits
            list_dependabot_alerts list_discussion_categories list_discussions
            list_issue_types list_issues list_label list_notifications
            list_pull_requests list_releases list_secret_scanning_alerts
            list_starred_repositories list_tags pull_request_read search_code
            search_issues search_orgs search_pull_requests search_repositories search_users
        """.split())
        self.assertEqual(expected, set(tools),
                         "Compiled GitHub inventory must retain all reads and both Dependabot tools")
        self.assertEqual(len(expected), len(tools))
        self.assertEqual([
            "GH_AW_CI_TRIGGER_TOKEN", "GH_AW_DEFAULT_OTLP_ENDPOINT",
            "GH_AW_DEFAULT_OTLP_HEADERS", "GH_AW_GITHUB_MCP_SERVER_TOKEN",
            "GH_AW_GITHUB_TOKEN", "GITHUB_TOKEN",
        ], inventory["secrets"])

    def test_dependabot_compiled_server_remains_read_only(self) -> None:
        job = compiled("dependabot-pr-bundler.lock.yml")["jobs"]["agent"]
        gateway = next(step for step in job["steps"] if step.get("id") == "start-mcp-gateway")
        script = gateway["run"]
        marker = '"github": '
        server, _ = json.JSONDecoder().raw_decode(script[script.index(marker) + len(marker):])
        self.assertEqual("ghcr.io/github/github-mcp-server:v2.3.0", server["container"])
        self.assertEqual("1", server["env"]["GITHUB_READ_ONLY"])
        self.assertEqual("all,dependabot", server["env"]["GITHUB_TOOLSETS"])
        self.assertEqual("${GITHUB_MCP_SERVER_TOKEN}", server["env"]["GITHUB_PERSONAL_ACCESS_TOKEN"])
        self.assertEqual(
            "${{ secrets.GH_AW_GITHUB_MCP_SERVER_TOKEN || secrets.GH_AW_GITHUB_TOKEN || secrets.GITHUB_TOKEN }}",
            gateway["env"]["GITHUB_MCP_SERVER_TOKEN"],
        )
        permissions = dict.fromkeys((
            "actions", "attestations", "checks", "contents", "deployments",
            "discussions", "issues", "models", "packages", "pages", "pull-requests",
            "repository-projects", "security-events", "statuses", "vulnerability-alerts",
        ), "read")
        self.assertEqual({**permissions, "copilot-requests": "write"}, job["permissions"])

    def test_unskip_checkout_uses_exact_sha_without_persisted_credentials(self) -> None:
        source, _ = authored("unskip-closed-tests-prepare.md")
        source_job = publisher(source)
        compiled_job = compiled("unskip-closed-tests.lock.yml")["jobs"]["apply_verified_unskips"]
        for label, job in (("authored", source_job), ("compiled", compiled_job)):
            with self.subTest(case=label):
                checkouts = checkout_steps(job)
                self.assertEqual(1, len(checkouts))
                self.assertEqual("${{ github.sha }}", checkouts[0]["with"]["ref"])
                self.assertEqual(0, checkouts[0]["with"]["fetch-depth"])
                self.assertIs(False, checkouts[0]["with"]["persist-credentials"],
                              "Publisher checkout must not persist credentials")
                self.assertEqual(
                    {"contents": "write", "issues": "read", "pull-requests": "write"},
                    job["permissions"],
                )
                self.assertNotIn("GH_TOKEN", job.get("env", {}))
                self.assertEqual("${{ github.token }}", publisher_step(job)["env"]["GH_TOKEN"])
                self.assertIn("needs.detection.outputs.detection_success == 'true'", job["if"])
                self.assertIn("needs.agent.result == 'success'", job["if"])
                self.assertIn("contains(needs.agent.outputs.output_types, 'apply_verified_unskips')", job["if"])
        self.assertEqual({"agent", "detection", "safe_outputs"}, set(compiled_job["needs"]))
        verification = compiled("unskip-closed-tests.lock.yml")["jobs"]["verify-selected-unskips"]
        self.assertEqual({"agent", "detection"}, set(verification["needs"]))
        self.assertEqual(
            {"contents": "read", "issues": "read", "pull-requests": "read"},
            verification["permissions"],
        )


class ParallelAuditContractTests(unittest.TestCase):
    def setUp(self) -> None:
        self.source, self.prompt = authored("shared/parallel-safety-audit-shared.md")
        self.resolve_step = step_with_id(self.source["steps"], "resolve")
        self.extract_step = step_with_id(self.source["steps"], "extract")

    def history(self, initial: dict[str, str], changes: dict[str, str | None]) -> Fixture:
        fixture = Fixture(self)
        fixture.write("marker.txt", "Shared ancestor\n")
        for name, content in initial.items():
            fixture.write(name, content)
        fixture.merge_base = fixture.commit("Common ancestor")
        fixture.git("switch", "--quiet", "--create", "pull")
        for name, content in changes.items():
            if content is None:
                (fixture.repo / name).unlink()
            else:
                fixture.write(name, content)
        fixture.head = fixture.commit("PR delta")
        fixture.git("switch", "--quiet", "main")
        fixture.write("test/BaseOnly.cs", "// Not part of this PR\n")
        fixture.write("src/BaseOnly.cs", "// Not part of this PR\n")
        fixture.base_tip = fixture.commit("Unrelated base advance")
        fixture.git("switch", "--quiet", "--detach", fixture.head)
        fixture.inputs = fixture.root / "inputs"
        fixture.state = {"pr_response": {
            "baseRefOid": fixture.base_tip, "headRefOid": fixture.head,
        }}
        fixture.save_state()
        return fixture

    def resolve(self, fixture: Fixture, event: str = "workflow_dispatch",
                context: dict | None = None, issue_number: str = "73") -> tuple[subprocess.CompletedProcess, dict]:
        # Actions evaluates the declared fromJSON(...).item_number expression.
        # The Bash is executed verbatim, not a reimplementation of PR resolution.
        context = {"item_number": 73} if context is None else context
        fixture.env.update({
            "EVENT_NAME": event,
            "EVENT_PR_BASE_SHA": fixture.base_tip if event == "pull_request" else "",
            "EVENT_PR_HEAD_SHA": fixture.head if event == "pull_request" else "",
            "EVENT_PR_NUMBER": "73" if event == "pull_request" else "",
            "EVENT_ISSUE_NUMBER": issue_number if event == "issue_comment" else "",
            "EVENT_DISPATCH_PR_NUMBER": str(context.get("item_number", "")),
            "GITHUB_OUTPUT": (fixture.root / "resolve.out").as_posix(),
        })
        result = fixture.bash(self.resolve_step["run"])
        output = fixture.root / "resolve.out"
        values = dict(line.split("=", 1) for line in output.read_text(encoding="utf-8").splitlines()) \
            if output.exists() else {}
        return result, values

    def extract(self, fixture: Fixture, resolved: dict) -> subprocess.CompletedProcess:
        fixture.env.update({
            "BASE_SHA": resolved["base_sha"], "HEAD_SHA": resolved["head_sha"],
            "PR_NUMBER": resolved["pr_number"], "INPUTS_DIR": fixture.inputs.as_posix(),
            "GITHUB_OUTPUT": (fixture.root / "extract.out").as_posix(),
        })
        return fixture.bash(self.extract_step["run"])

    def audit(self, fixture: Fixture, tests: list[str], sources: list[str],
              configs: list[str], regions: list[str]) -> dict:
        result, resolved = self.resolve(fixture)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        self.assertEqual({
            "base_sha": fixture.base_tip, "head_sha": fixture.head, "pr_number": "73",
        }, resolved)
        result = self.extract(fixture, resolved)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        path = fixture.inputs / "audit-inputs.json"
        self.assertTrue(path.is_file(),
                        "Actual extract succeeded but did not publish audit-inputs.json")
        data = json.loads(path.read_text(encoding="utf-8"))
        expected = {
            "schema_version": 1, "repository": REPOSITORY, "pr_number": 73,
            "base_sha": fixture.base_tip, "merge_base": fixture.merge_base,
            "head_sha": fixture.head, "test_count": len(tests), "src_count": len(sources),
            "config_count": len(configs), "has_changed_tests": bool(tests or configs),
            "test_files_path": (fixture.inputs / "changed-test-files.txt").as_posix(),
            "test_regions_path": (fixture.inputs / "changed-test-regions.tsv").as_posix(),
            "src_files_path": (fixture.inputs / "changed-src-files.txt").as_posix(),
            "config_files_path": (fixture.inputs / "changed-config-files.txt").as_posix(),
        }
        self.assertEqual(expected, data)
        for key in ("schema_version", "pr_number", "test_count", "src_count", "config_count"):
            self.assertIs(int, type(data[key]), key)
        self.assertIs(bool, type(data["has_changed_tests"]))
        for key, contents in (
            ("test_files_path", tests), ("src_files_path", sources),
            ("config_files_path", configs), ("test_regions_path", regions),
        ):
            file_path = pathlib.Path(data[key])
            self.assertEqual(fixture.inputs, file_path.parent)
            self.assertEqual(contents, file_path.read_text(encoding="utf-8").splitlines(), key)
        moves = fixture.events("manifest_move")
        self.assertEqual(1, len(moves))
        self.assertEqual([
            (fixture.inputs / "audit-inputs.json.tmp").as_posix(), path.as_posix(),
        ], moves[0]["args"])
        self.assertEqual(data, moves[0]["manifest"], "Rename must publish complete JSON")
        self.assertFalse((fixture.inputs / "audit-inputs.json.tmp").exists())
        self.assertEqual([], list(fixture.runner.iterdir()))
        outputs = dict(line.split("=", 1) for line in
                       (fixture.root / "extract.out").read_text(encoding="utf-8").splitlines())
        for key in ("test_count", "src_count", "config_count"):
            self.assertEqual(str(expected[key]), outputs[key])
        self.assertEqual(str(expected["has_changed_tests"]).lower(), outputs["has_changed_tests"])
        self.assertEqual(fixture.head, fixture.git("rev-parse", "HEAD"))
        return data

    def test_prompt_consumes_agent_visible_runtime_manifest(self) -> None:
        expressions = re.findall(r"\$\{\{[^}]*steps\.(?:resolve|extract)\.[^}]*\}\}", self.prompt)
        self.assertEqual([], expressions, "Prompt inputs must come from the runtime manifest")
        self.assertEqual("/tmp/gh-aw/parallel-audit", self.extract_step["env"].get("INPUTS_DIR"))
        self.assertEqual("${{ steps.resolve.outputs.pr_number }}", self.extract_step["env"].get("PR_NUMBER"))
        self.assertEqual(
            "${{ fromJSON(github.event.inputs.aw_context || github.event.client_payload.aw_context || '{}').item_number }}",
            self.resolve_step["env"]["EVENT_DISPATCH_PR_NUMBER"],
        )
        prompt = " ".join(self.prompt.split())
        for required in (
            "/tmp/gh-aw/parallel-audit/audit-inputs.json",
            "Require `schema_version` 1", "a positive `pr_number`",
            "and all four input files",
            "Verify `git rev-parse HEAD` matches `head_sha`",
            "the file counts match the manifest",
            "Missing or malformed required inputs are incomplete analysis, never an empty scope or an all-clear.",
            "`pr_number` from the runtime manifest",
        ):
            self.assertIn(required, prompt)
        for key in ("test_files_path", "test_regions_path", "src_files_path", "config_files_path"):
            self.assertIn(f"`{key}`", self.prompt)
        self.assertEqual({"contents": "read", "pull-requests": "read"}, self.source["permissions"])
        self.assertEqual({"allowed": ["defaults"]}, self.source["network"])
        review = self.source["safe-outputs"]["submit-pull-request-review"]
        self.assertEqual(1, review["max"])
        self.assertEqual(["COMMENT"], review["allowed-events"])
        self.assertEqual(
            "${{ (needs.agent.outputs.output_types != '' && needs.agent.outputs.output_types != 'noop') || needs.agent.outputs.has_patch == 'true' }}",
            self.source["safe-outputs"]["threat-detection"]["enabled"],
        )

    def test_dispatch_manifest_preserves_snapshot_lists_and_exact_head_regions(self) -> None:
        numbered = "".join(f"// {number}\n" for number in range(1, 11))
        changed = numbered.replace("// 2\n", "// changed 2\n").replace(
            "// 8\n", "// inserted a\n// inserted b\n// 8\n"
        )
        fixture = self.history({
            "test/Modified.cs": numbered,
            "test/RemovedLock.cs": "// before\n// anchor\n[ResourceLock]\n// after\n",
            "test/LeadingDeletion.cs": "[DoNotParallelize]\n// first remaining\n// last\n",
            "test/Deleted.cs": "// A pure test deletion stays outside AMR\n",
            "src/Worker.cs": "class Worker {}\n",
            "Directory.Build.props": "<Project />\n",
            "test/Unit.csproj": "<Project />\n",
        }, {
            "test/Modified.cs": changed,
            "test/RemovedLock.cs": "// before\n// anchor\n// after\n",
            "test/LeadingDeletion.cs": "// first remaining\n// last\n",
            "test/Added.cs": "// a\n// b\n// c\n",
            "test/Deleted.cs": None,
            "src/Worker.cs": "class ChangedWorker {}\n",
            "Directory.Build.props": "<Project><!-- parallel --></Project>\n",
            "test/Unit.csproj": "<Project><!-- test config --></Project>\n",
        })
        self.audit(
            fixture,
            ["test/Added.cs", "test/LeadingDeletion.cs", "test/Modified.cs", "test/RemovedLock.cs"],
            ["src/Worker.cs"], ["Directory.Build.props", "test/Unit.csproj"],
            ["test/Added.cs\t1-3", "test/LeadingDeletion.cs\t1-1",
             "test/Modified.cs\t2-2,8-9", "test/RemovedLock.cs\t2-2"],
        )
        self.assertNotEqual(fixture.base_tip, fixture.merge_base)
        self.assertEqual([[
            "pr", "view", "73", "--repo", REPOSITORY, "--json", "baseRefOid,headRefOid",
        ]], [event["args"] for event in fixture.events("gh")])

    def test_pull_request_resolution_uses_event_snapshot_without_api(self) -> None:
        fixture = self.history({}, {})
        result, resolved = self.resolve(fixture, event="pull_request", context={"item_number": 999})
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual({
            "base_sha": fixture.base_tip, "head_sha": fixture.head, "pr_number": "73",
        }, resolved)
        self.assertEqual([], fixture.events("gh"))

    def test_issue_comment_resolution_uses_issue_identity(self) -> None:
        fixture = self.history({}, {})
        result, resolved = self.resolve(
            fixture, event="issue_comment", context={"item_number": 999}, issue_number="84"
        )
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual("84", resolved["pr_number"])
        self.assertEqual(fixture.head, resolved["head_sha"])
        self.assertEqual("84", fixture.events("gh")[0]["args"][2])

    def test_config_only_changes_remain_in_scope(self) -> None:
        fixture = self.history(
            {"Directory.Build.props": "<Project />\n"},
            {"Directory.Build.props": "<Project><!-- enables parallelism --></Project>\n"},
        )
        self.audit(fixture, [], [], ["Directory.Build.props"], [])

    def test_test_only_changes_remain_in_scope(self) -> None:
        fixture = self.history({}, {"test/Only.cs": "// Only changed test\n"})
        self.audit(fixture, ["test/Only.cs"], [], [], ["test/Only.cs\t1-1"])

    def test_empty_changes_produce_valid_empty_scope(self) -> None:
        self.audit(self.history({}, {}), [], [], [], [])

    def test_source_only_changes_do_not_enable_test_audit(self) -> None:
        fixture = self.history(
            {"src/Worker.cs": "class Worker {}\n"},
            {"src/Worker.cs": "class UpdatedWorker {}\n"},
        )
        self.audit(fixture, [], ["src/Worker.cs"], [], [])

    def test_config_rename_and_deletion_keep_both_sides(self) -> None:
        settings = "<RunSettings>\n<!-- unchanged content -->\n</RunSettings>\n"
        fixture = self.history({
            "test/old.runsettings": settings, "test/deleted.props": "<Project />\n",
        }, {
            "test/old.runsettings": None, "test/new.runsettings": settings,
            "test/deleted.props": None,
        })
        self.audit(
            fixture, [], [],
            ["test/deleted.props", "test/new.runsettings", "test/old.runsettings"], [],
        )

    def test_assembly_attribute_candidates_keep_base_and_head_evidence(self) -> None:
        comments = "".join(f"// unchanged {number}\n" for number in range(8))
        fixture = self.history({
            "test/OldAssembly.cs": "[assembly: DoNotParallelize]\n" + comments,
            "test/RemovedAssembly.cs": "[assembly: DoNotParallelize]\n",
            "test/Program.cs": "[assembly: Parallelize(\n    Workers = 0)]\n",
        }, {
            "test/OldAssembly.cs": None, "test/NewAssembly.cs": comments,
            "test/RemovedAssembly.cs": None,
            "test/Program.cs": "[assembly: Parallelize(\n    Workers = 2)]\n",
            "test/AddedAssembly.cs": "using P = ParallelizeAttribute;\n[assembly: P]\n",
        })
        self.audit(
            fixture, ["test/AddedAssembly.cs", "test/NewAssembly.cs", "test/Program.cs"], [],
            ["test/AddedAssembly.cs", "test/OldAssembly.cs", "test/Program.cs", "test/RemovedAssembly.cs"],
            ["test/AddedAssembly.cs\t1-2", "test/NewAssembly.cs\t1-8", "test/Program.cs\t2-2"],
        )

    def test_missing_invalid_and_failed_pr_resolution_are_not_empty_scope(self) -> None:
        for label in ("missing_dispatch_pr", "invalid_issue_pr", "auth_required", "invalid_metadata"):
            with self.subTest(case=label):
                fixture = self.history({}, {})
                if label == "auth_required":
                    fixture.state["api_exit"] = 4
                if label == "invalid_metadata":
                    fixture.state["pr_response"] = {}
                fixture.save_state()
                result, resolved = self.resolve(
                    fixture,
                    event="issue_comment" if label == "invalid_issue_pr" else "workflow_dispatch",
                    context={} if label == "missing_dispatch_pr" else None,
                    issue_number="not-a-pr" if label == "invalid_issue_pr" else "73",
                )
                if result.returncode == 0:
                    result = self.extract(fixture, resolved)
                self.assertNotEqual(0, result.returncode, label)
                if label == "auth_required":
                    self.assertEqual(4, result.returncode)
                self.assertFalse((fixture.inputs / "audit-inputs.json").exists())


class UnskipPublisherContractTests(unittest.TestCase):
    def setUp(self) -> None:
        source, _ = authored("unskip-closed-tests-prepare.md")
        self.script = publisher_step(publisher(source))["run"]

    def package(self, has_changes: bool = True) -> Fixture:
        fixture = Fixture(self)
        fixture.changed_path = "test/Unit/Regression Tests.cs"
        fixture.original = '// Fixture\n[Ignore("closed tracking item")]\nvoid Reenabled() {}\n'
        fixture.verified = "// Fixture\nvoid Reenabled() {}\n"
        fixture.write(fixture.changed_path, fixture.original)
        fixture.write("src/Untouched.cs", "// Must never be changed by publisher\n")
        fixture.source_commit = fixture.commit("Analyzed revision")
        fixture.remote = fixture.root / "origin.git"
        fixture.git("init", "--quiet", "--bare", str(fixture.remote), cwd=fixture.root)
        fixture.git("remote", "add", "origin", fixture.remote.as_uri())
        fixture.git("push", "--quiet", "origin", "HEAD:refs/heads/main")
        digest = "a" * 64
        content_sha = hashlib.sha256(fixture.verified.encode("utf-8")).hexdigest()
        fixture.trusted = {
            "schema_version": "1", "repository": REPOSITORY,
            "source_commit": fixture.source_commit, "manifest_digest": digest,
            "candidates": [{
                "candidate_id": "candidate-1", "path": fixture.changed_path,
                "source_sha256": hashlib.sha256(fixture.original.encode("utf-8")).hexdigest(),
                "decision": {"eligible": True},
                "owner": {"test_fqns": ["Fixture.Reenabled"]},
            }],
        }
        fixture.result = {
            "schema_version": "1", "source_commit": fixture.source_commit,
            "manifest_digest": digest, "has_changes": has_changes,
            "retained_candidates": [{
                "candidate_id": "candidate-1", "path": fixture.changed_path,
                "test_fqns": ["Fixture.Reenabled"],
            }] if has_changes else [],
            "changed_files": [{
                "path": fixture.changed_path, "content_sha256": content_sha,
            }] if has_changes else [],
            "changed_paths": [fixture.changed_path] if has_changes else [],
            "pr_title": "[unskip-closed-tests] Re-enable verified test" if has_changes else "",
            "pr_body": (
                f"<!-- unskip-closed-tests:v1;source={fixture.source_commit};manifest={digest} -->"
                "\n\nRe-enabled Fixture.Reenabled after deterministic verification."
            ) if has_changes else "",
        }
        fixture.package_dir = fixture.root / "package"
        (fixture.package_dir / "files").mkdir(parents=True)
        fixture.blob = fixture.package_dir / "files" / content_sha
        if has_changes:
            fixture.blob.write_bytes(fixture.verified.encode("utf-8"))
        fixture.env.update({
            "EXPECTED_COMMIT": fixture.source_commit,
            "ORIGINAL_MANIFEST": (fixture.root / "manifest.json").as_posix(),
            "PACKAGE_DIRECTORY": fixture.package_dir.as_posix(),
            "RESULT_PATH": (fixture.package_dir / "result.json").as_posix(),
            "GITHUB_WORKSPACE": fixture.repo.as_posix(),
        })
        fixture.state = {
            "heads": [fixture.source_commit], "duplicates": [0],
            "live_base": fixture.source_commit,
        }
        self.save_package(fixture)
        fixture.config_before = (fixture.repo / ".git/config").read_bytes()
        return fixture

    def save_package(self, fixture: Fixture) -> None:
        (fixture.root / "manifest.json").write_text(json.dumps(fixture.trusted), encoding="utf-8")
        (fixture.package_dir / "result.json").write_text(json.dumps(fixture.result), encoding="utf-8")
        fixture.save_state()

    def assert_no_credential_persistence(self, fixture: Fixture) -> None:
        self.assertEqual(fixture.config_before, (fixture.repo / ".git/config").read_bytes())
        self.assertEqual(b"", fixture.global_config.read_bytes())
        self.assertEqual([], list((fixture.root / "gh-config").rglob("*")))
        for path in fixture.root.rglob("*"):
            if path.is_file():
                self.assertNotIn(FIXTURE_TOKEN.encode("utf-8"), path.read_bytes(), str(path))

    def assert_pushes(self, fixture: Fixture, cleanup: bool = False) -> list[str]:
        options = ["-c", "credential.helper=", "-c", "credential.helper=!gh auth git-credential"]
        expected = [options + ["push", "origin", "HEAD:refs/heads/" + BRANCH]]
        if cleanup:
            expected.append(options + ["push", "origin", "--delete", BRANCH])
        self.assertEqual(expected, [event["args"] for event in fixture.events("push")],
                         "Every executed push must carry only process-scoped authentication")
        return options

    def assert_no_publication(self, fixture: Fixture) -> None:
        self.assertEqual([], fixture.events("push"))
        self.assertEqual([], [event for event in fixture.events("gh")
                              if event["args"][:2] == ["pr", "create"]])
        self.assertEqual(fixture.source_commit, fixture.git("rev-parse", "HEAD"))
        self.assertEqual(
            "", fixture.git("for-each-ref", "--format=%(refname)", "refs/heads/" + BRANCH,
                            cwd=fixture.remote),
        )
        self.assert_no_credential_persistence(fixture)

    def publish(self, fixture: Fixture) -> subprocess.CompletedProcess:
        result = fixture.bash(self.script)
        self.assertEqual(0, result.returncode, result.stdout + result.stderr)
        return result

    def assert_cleaned_branch(self, fixture: Fixture) -> None:
        self.assertEqual(
            "", fixture.git("for-each-ref", "--format=%(refname)", "refs/heads/" + BRANCH,
                            cwd=fixture.remote),
        )
        # A real commit and initial push preceded the real local deletion.
        self.assertEqual(fixture.source_commit, fixture.git("rev-parse", "HEAD^"))
        self.assertEqual(fixture.changed_path,
                         fixture.git("diff", "--name-only", fixture.source_commit, "HEAD"))
        self.assert_pushes(fixture, cleanup=True)
        self.assert_no_credential_persistence(fixture)

    def test_verified_package_pushes_exact_commit_and_draft_with_ephemeral_auth(self) -> None:
        fixture = self.package()
        self.publish(fixture)
        pushed = fixture.git("rev-parse", "refs/heads/" + BRANCH, cwd=fixture.remote)
        self.assertEqual(fixture.git("rev-parse", "HEAD"), pushed)
        self.assertEqual(fixture.source_commit, fixture.git("rev-parse", pushed + "^"))
        self.assertEqual(fixture.changed_path,
                         fixture.git("diff", "--name-only", fixture.source_commit, pushed))
        self.assertEqual(
            fixture.verified,
            fixture.run(str(REAL_GIT), "show", pushed + ":" + fixture.changed_path).stdout,
        )
        self.assertEqual(
            fixture.verified.encode("utf-8"),
            (fixture.repo / fixture.changed_path).read_bytes(),
        )
        creates = [event for event in fixture.events("gh") if event["args"][:2] == ["pr", "create"]]
        self.assertEqual(1, len(creates))
        body_path = (fixture.runner / "unskip-closed-tests-pr-body.md").as_posix()
        self.assertEqual([
            "pr", "create", "--repo", REPOSITORY, "--base", "main", "--head", BRANCH,
            "--draft", "--title", fixture.result["pr_title"], "--body-file", body_path,
        ], creates[0]["args"])
        self.assertEqual(body_path, creates[0]["body_file"])
        self.assertEqual(fixture.result["pr_body"] + "\n", creates[0]["body"])
        self.assertEqual(fixture.result["pr_body"] + "\n",
                         pathlib.Path(body_path).read_text(encoding="utf-8"))
        self.assertEqual(1, len([event for event in fixture.events("gh")
                                if event["args"][:3] == ["pr", "view", PR_URL]]))
        options = self.assert_pushes(fixture)

        # Use the exact config observed on the real push, but exercise Git's
        # credential protocol locally: gh resolves GH_TOKEN without an API call.
        command = shlex.join(["git", *options, "credential", "fill"])
        response = fixture.bash(
            "printf '%s\\n' protocol=https host=github.com '' | " + command
        )
        self.assertEqual(0, response.returncode, response.stderr)
        credential = dict(line.split("=", 1) for line in response.stdout.splitlines())
        self.assertEqual("x-access-token", credential["username"])
        self.assertEqual(FIXTURE_TOKEN, credential["password"])
        protocol = (
            "protocol=https\nhost=github.com\nusername=x-access-token\n"
            f"password={FIXTURE_TOKEN}\n\n"
        )
        for operation in ("approve", "reject"):
            response = fixture.run(str(REAL_GIT), *options, "credential", operation, input_text=protocol)
            self.assertEqual(0, response.returncode, response.stderr)
        self.assert_no_credential_persistence(fixture)

    def test_base_movement_after_push_deletes_unpublished_branch(self) -> None:
        fixture = self.package()
        fixture.state["heads"] = [fixture.source_commit, "0" * 40]
        fixture.save_state()
        result = self.publish(fixture)
        self.assertIn("Default branch advanced before PR creation", result.stdout)
        self.assertEqual([], [event for event in fixture.events("gh")
                              if event["args"][:2] == ["pr", "create"]])
        self.assert_cleaned_branch(fixture)

    def test_duplicate_after_push_deletes_unpublished_branch(self) -> None:
        fixture = self.package()
        fixture.state["duplicates"] = [0, 1]
        fixture.save_state()
        result = self.publish(fixture)
        self.assertIn("Another unskip pull request opened", result.stdout)
        self.assertEqual([], [event for event in fixture.events("gh")
                              if event["args"][:2] == ["pr", "create"]])
        self.assert_cleaned_branch(fixture)

    def test_base_movement_during_creation_closes_draft_and_deletes_branch(self) -> None:
        fixture = self.package()
        fixture.state["live_base"] = "0" * 40
        fixture.save_state()
        result = self.publish(fixture)
        self.assertIn("Default branch advanced during PR creation", result.stdout)
        closes = [event["args"] for event in fixture.events("gh")
                  if event["args"][:2] == ["pr", "close"]]
        self.assertEqual([["pr", "close", "91", "--repo", REPOSITORY]], closes)
        state = json.loads((fixture.root / "state.json").read_text(encoding="utf-8"))
        self.assertIs(True, state["closed"])
        self.assert_cleaned_branch(fixture)

    def test_prepublication_base_movement_and_duplicate_do_not_push(self) -> None:
        for label in ("already_advanced", "already_open"):
            with self.subTest(case=label):
                fixture = self.package()
                if label == "already_advanced":
                    fixture.state["heads"] = ["0" * 40]
                else:
                    fixture.state["duplicates"] = [1]
                fixture.save_state()
                result = self.publish(fixture)
                self.assertIn(
                    "Default branch advanced" if label == "already_advanced"
                    else "An unskip pull request is already open", result.stdout,
                )
                self.assert_no_publication(fixture)
                self.assertEqual(fixture.original.encode("utf-8"),
                                 (fixture.repo / fixture.changed_path).read_bytes())

    def test_no_change_package_does_not_query_or_publish(self) -> None:
        fixture = self.package(has_changes=False)
        result = self.publish(fixture)
        self.assertIn("No selected candidate passed verification", result.stdout)
        self.assertEqual([], fixture.events("gh"))
        self.assertEqual("", fixture.git("status", "--porcelain"))
        self.assert_no_publication(fixture)

    def test_mismatched_source_content_is_rejected_before_push(self) -> None:
        fixture = self.package()
        fixture.write(fixture.changed_path, fixture.original + "// Unverified drift\n")
        result = fixture.bash(self.script)
        self.assertEqual(20, result.returncode, result.stdout + result.stderr)
        self.assertIn("Source content changed for " + fixture.changed_path, result.stdout)
        self.assert_no_publication(fixture)

    def test_tampered_verified_blob_is_rejected_before_push(self) -> None:
        fixture = self.package()
        fixture.blob.write_bytes(b"// Unverified package content\n")
        result = fixture.bash(self.script)
        self.assertEqual(20, result.returncode, result.stdout + result.stderr)
        self.assertIn("Verified package content changed for " + fixture.changed_path, result.stdout)
        self.assert_no_publication(fixture)

    def test_invalid_package_identity_and_eligibility_are_rejected_before_push(self) -> None:
        for label in ("source_identity", "manifest_identity", "ineligible_candidate",
                      "extra_blob", "unsafe_path"):
            with self.subTest(case=label):
                fixture = self.package()
                if label == "source_identity":
                    fixture.result["source_commit"] = "0" * 40
                elif label == "manifest_identity":
                    fixture.result["manifest_digest"] = "b" * 64
                elif label == "ineligible_candidate":
                    fixture.trusted["candidates"][0]["decision"]["eligible"] = False
                elif label == "extra_blob":
                    (fixture.package_dir / "files" / ("b" * 64)).write_bytes(b"unexpected")
                else:
                    unsafe = "test/../Unverified.cs"
                    fixture.trusted["candidates"][0]["path"] = unsafe
                    fixture.result["retained_candidates"][0]["path"] = unsafe
                    fixture.result["changed_files"][0]["path"] = unsafe
                    fixture.result["changed_paths"] = [unsafe]
                self.save_package(fixture)
                result = fixture.bash(self.script)
                self.assertEqual(20 if label == "unsafe_path" else 1, result.returncode,
                                 result.stdout + result.stderr)
                if label in ("source_identity", "manifest_identity", "ineligible_candidate"):
                    self.assertEqual([], fixture.events("gh"), "Identity/eligibility fails before API reads")
                elif label == "extra_blob":
                    self.assertIn("blobs.txt", result.stdout + result.stderr)
                self.assert_no_publication(fixture)
                self.assertEqual(fixture.original.encode("utf-8"),
                                 (fixture.repo / fixture.changed_path).read_bytes())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(add_help=False)
    parser.add_argument("--workflow-root", type=pathlib.Path, default=WORKFLOW_ROOT)
    arguments, unittest_arguments = parser.parse_known_args()
    WORKFLOW_ROOT = arguments.workflow_root
    unittest.main(argv=[__file__, *unittest_arguments])
