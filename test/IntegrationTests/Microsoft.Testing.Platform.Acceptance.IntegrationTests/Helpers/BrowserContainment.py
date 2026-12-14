# Copyright (c) Microsoft Corporation. All rights reserved.
# Licensed under the MIT license. See LICENSE file in the project root for full license information.

import _thread
import argparse
from contextlib import contextmanager
import hashlib
import http.server
import json
import os
from pathlib import Path
import select
import signal
import subprocess
import sys
import tempfile
import threading
import time
import urllib.parse
import zipfile

parent_ready = threading.Event()


def process_table():
    table = {}
    for directory in Path("/proc").iterdir():
        if not directory.name.isdecimal():
            continue
        try:
            stat = (directory / "stat").read_text()
            fields = stat[stat.rfind(")") + 2:].split()
            table[int(directory.name)] = {
                "parent": int(fields[1]), "group": int(fields[2]),
                "state": fields[0], "birth": fields[19],
                "exit_status": int(fields[49]),
                "command": (directory / "cmdline").read_bytes().replace(b"\0", b" ").decode(errors="replace"),
            }
        except (FileNotFoundError, ProcessLookupError, PermissionError):
            # A process may disappear or belong to another user during enumeration.
            continue
    return table


def wait_for(predicate, timeout, message):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        result = predicate()
        if result:
            return result
        time.sleep(0.05)
    raise AssertionError(message)


@contextmanager
def child_process(command, **options):
    process = subprocess.Popen(command, **options)
    try:
        yield process
    finally:
        if process.poll() is None:
            process.kill()
        process.wait(timeout=15)
        if process.stdout is not None:
            process.stdout.close()


def watch_parent():
    if sys.stdin.readline().strip() == "start":
        parent_ready.set()
    sys.stdin.read()
    _thread.interrupt_main()


def serve(directory):
    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            if self.path == "/ready":
                (directory / "ready").write_text("Browser JavaScript executed.")
            if self.path == "/release":
                wait_for(lambda: (directory / "release").exists(), 120, "Completion was not released.")
            script = "fetch('/ready')"
            if (directory / "normal").exists():
                script = ("(async () => { await fetch('/ready'); await fetch('/release'); "
                          "await __mtpBrowserComplete({exitCode: 0}); })()")
            body = f"<html><body><script>{script}</script></body></html>".encode()
            self.send_response(200)
            self.send_header("Content-Type", "text/html")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        def log_message(self, *args):
            pass

    server = http.server.HTTPServer(("127.0.0.1", 0), Handler)
    print(f"App url: http://127.0.0.1:{server.server_port}", flush=True)
    server.serve_forever()


def run(args):
    with tempfile.TemporaryDirectory(prefix="bc-", dir=Path.home()) as directory:
        root = Path(directory)
        if args.scenario == "normal-completion":
            (root / "normal").touch()
        layout = root / "pkg"
        with zipfile.ZipFile(args.package) as archive:
            archive.extractall(layout)
        launcher = layout / "tools/net8.0/any/Microsoft.Testing.Platform.Browser.dll"
        bootstrap = root / "bootstrap.rsp"
        bootstrap.write_text(
            "--server dotnettestcli\n--dotnet-test-transport http\n"
            "--dotnet-test-http-endpoint http://127.0.0.1:1/\n"
            "--dotnet-test-http-token containment-fixture\n")
        bootstrap.chmod(0o600)
        command = [args.dotnet, str(launcher)]
        for key, value in (
            ("host-command-uri", sys.executable),
            ("host-arguments-uri", f'"{Path(__file__).resolve()}" --host "{root}"'),
            ("host-working-directory-uri", str(root)),
            ("browser-executable-uri", args.browser),
            ("startup-timeout-seconds", "60"),
            ("completion-timeout-seconds", "120"),
        ):
            command.extend(["--" + key, urllib.parse.quote(value, safe="") if key.endswith("-uri") else value])
        command.extend(["--", "@" + str(bootstrap)])
        environment = os.environ.copy()
        environment["TMPDIR"] = str(root)
        for name in ("DOTNET_ROOT", "DOTNET_ROOT_X64", "MSBuildSDKsPath", "MSBuildExtensionsPath"):
            environment.pop(name, None)

        with (
            child_process(
                [sys.executable, "-u", "-c",
                 "import os,time; os.setsid(); print(os.getpid(), flush=True); time.sleep(300)"],
                stdout=subprocess.PIPE, text=True) as sentinel,
            (root / "stdout.log").open("w") as stdout,
            (root / "stderr.log").open("w") as stderr,
            child_process(command, env=environment, stdout=stdout, stderr=stderr) as supervisor,
        ):
            worker = browser = None
            descriptors = []
            identities = {}
            try:
                wait_for(lambda: select.select([sentinel.stdout], [], [], 0)[0],
                         60, "Unrelated process did not start.")
                assert int(sentinel.stdout.readline()) == sentinel.pid
                wait_for(lambda: (root / "ready").exists() or supervisor.poll() is not None,
                         70, "Browser did not execute the fixture page.")
                assert (root / "ready").exists(), (root / "stderr.log").read_text()
                table = process_table()
                identities = {pid: info["birth"] for pid, info in table.items()}
                owned = {supervisor.pid}
                while True:
                    expanded = owned | {pid for pid, info in table.items() if info["parent"] in owned}
                    if expanded == owned:
                        break
                    owned = expanded
                worker = next(pid for pid in owned if "--internal-browser-worker" in table[pid]["command"])
                driver = next(pid for pid in owned if "run-driver" in table[pid]["command"])
                browser = next(pid for pid in owned if table[pid]["group"] == pid
                               and "--remote-debugging-pipe" in table[pid]["command"] and "--type=" not in table[pid]["command"])
                assert table[worker]["group"] == worker
                assert table[browser]["group"] == browser != worker
                for pid in owned - {supervisor.pid}:
                    try:
                        descriptor = os.pidfd_open(pid)
                        if process_table().get(pid, {}).get("birth") == table[pid]["birth"]:
                            descriptors.append(descriptor)
                        else:
                            os.close(descriptor)
                    except ProcessLookupError:
                        # A descendant can exit between the snapshot and pidfd acquisition.
                        continue
                if args.monitor_parent:
                    wait_for(parent_ready.is_set, 70, "The parent did not authorize the scenario.")
                adopted_parent = None
                if args.scenario == "normal-completion":
                    (root / "release").touch()
                else:
                    os.killpg(browser, signal.SIGSTOP)
                    wait_for(lambda: process_table().get(browser, {}).get("state") == "T",
                             5, "Chromium did not enter stalled cleanup.")
                if args.scenario == "forced-cleanup":
                    os.kill(worker, signal.SIGSTOP)
                    wait_for(lambda: process_table().get(worker, {}).get("state") == "T", 5, "Worker did not stop.")
                elif args.scenario in ("prior-driver-loss", "worker-loss"):
                    # Prevent voluntary cleanup from racing driver loss. Parent loss then
                    # exercises the kernel's orphan-group SIGHUP/SIGCONT path as well.
                    os.kill(worker, signal.SIGSTOP)
                    wait_for(lambda: process_table().get(worker, {}).get("state") == "T",
                             5, "Worker did not enter stalled cleanup.")
                    os.kill(driver, signal.SIGKILL)
                    wait_for(lambda: process_table().get(browser, {}).get("parent") != driver,
                             5, "Browser was not reparented after driver loss.")
                    adopted_parent = process_table()[browser]["parent"]
                if args.scenario == "worker-loss":
                    # The supervisor must retain ownership when worker cleanup cannot execute.
                    os.kill(worker, signal.SIGKILL)
                elif args.scenario != "normal-completion":
                    os.kill(supervisor.pid, signal.SIGTERM if args.scenario == "forced-cleanup" else signal.SIGKILL)
                def worker_exit():
                    info = process_table().get(worker, {"state": "Z", "exit_status": None})
                    return info if info["state"] in ("Z", "X") else None

                worker_status = wait_for(worker_exit, 45, "Worker did not complete shutdown.")
                exit_code = supervisor.wait(timeout=30)
                def survivors():
                    current = process_table()
                    return [pid for pid in owned - {supervisor.pid} if pid in current
                            and current[pid]["birth"] == table[pid]["birth"]
                            and current[pid]["state"] not in ("Z", "X")]

                try:
                    wait_for(lambda: not survivors(), 5, "Owned processes survived worker shutdown.")
                except AssertionError:
                    # Preserve survivor details before the assertions below fail the test.
                    pass
                remaining = survivors()
                result = {
                    "scenario": args.scenario, "command": command, "supervisor_exit": exit_code,
                    "worker": worker, "browser": browser, "browser_parent_after_driver_loss": adopted_parent,
                    "worker_exit_status": worker_status["exit_status"],
                    "browser_survived": browser in remaining, "owned_survivors": remaining,
                    "package_sha256": hashlib.sha256(Path(args.package).read_bytes()).hexdigest(),
                    "unrelated_survived": sentinel.poll() is None,
                    "launcher_stderr": (root / "stderr.log").read_text(),
                }
                print(json.dumps(result), flush=True)
                expected_exit = 0 if args.scenario == "normal-completion" else (
                    137 if args.scenario in ("forced-cleanup", "worker-loss") else -9)
                if args.scenario == "worker-loss":
                    assert exit_code != 0, "Worker loss was incorrectly reported as success."
                assert result["unrelated_survived"], "An unrelated process was terminated."
                assert not result["browser_survived"], "Owned Chromium survived worker shutdown."
                assert not remaining, "Owned descendants survived worker shutdown."
                assert exit_code == expected_exit, result
            finally:
                table = process_table()
                owned = {supervisor.pid} if supervisor.poll() is None else set()
                if worker in table and table[worker]["birth"] == identities.get(worker):
                    owned.add(worker)
                if browser in table and table[browser]["birth"] == identities.get(browser):
                    owned.add(browser)
                while True:
                    expanded = owned | {pid for pid, info in table.items() if info["parent"] in owned}
                    if expanded == owned:
                        break
                    owned = expanded
                for pid in owned - {supervisor.pid}:
                    try:
                        descriptor = os.pidfd_open(pid)
                        if process_table().get(pid, {}).get("birth") == table[pid]["birth"]:
                            descriptors.append(descriptor)
                        else:
                            os.close(descriptor)
                    except ProcessLookupError:
                        # Cleanup can discover a descendant that has already exited.
                        continue
                try:
                    for descriptor in reversed(descriptors):
                        try:
                            signal.pidfd_send_signal(descriptor, signal.SIGKILL)
                        except ProcessLookupError:
                            # An exited process needs no signal; its pidfd still joins cleanup.
                            continue

                    pending = set(descriptors)
                    poller = select.poll()
                    for descriptor in pending:
                        poller.register(descriptor, select.POLLIN)

                    def cleanup_completed():
                        for descriptor, _ in poller.poll(0):
                            pending.discard(descriptor)
                        return not pending

                    wait_for(cleanup_completed, 15, "Owned fixture processes did not terminate.")
                finally:
                    for descriptor in descriptors:
                        os.close(descriptor)


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--host":
        serve(Path(sys.argv[2]))
    else:
        parser = argparse.ArgumentParser()
        parser.add_argument("--package", required=True)
        parser.add_argument("--dotnet", required=True)
        parser.add_argument("--browser", required=True)
        parser.add_argument("--scenario", choices=(
            "forced-cleanup", "parent-loss", "prior-driver-loss", "normal-completion", "worker-loss"), required=True)
        parser.add_argument("--monitor-parent", action="store_true")
        args = parser.parse_args()
        if args.monitor_parent:
            threading.Thread(target=watch_parent, daemon=True).start()
        run(args)
